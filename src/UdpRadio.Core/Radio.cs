using System.Collections.Concurrent;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace UdpRadio;

enum RadioMode { Scan, Seek, Tuned, Stopped }

/// <summary>Yakalanan ya da gönderilen tek bir datagram. Kendi yayınımızda From null olur.</summary>
sealed record Signal(DateTime Time, int Port, IPEndPoint? From, byte[] Data);

/// <summary>Arayüzün çizim için okuduğu anlık durum.</summary>
sealed record RadioState(
    RadioMode Mode, int Channel, int From, int To, int BlockFrom, int BlockTo,
    int Listening, IReadOnlyList<int> Stations, IReadOnlyList<int> Muted);

/// <summary>
/// UDP alıcısı. Kanal = port. Bütün soketler tek bir iş parçacığına aittir;
/// dışarıdan gelen istekler kuyruğa alınıp orada çalıştırılır.
/// </summary>
sealed class Radio : IDisposable
{
    public const int MinPort = 1, MaxPort = 65535;

    // Bütün portları aynı anda tutmak diğer programların port açmasını engeller; bant bu yüzden parça parça taranır.
    const int BlockSize = 2048;
    const int MaxStations = 256;
    static readonly TimeSpan Dwell = TimeSpan.FromMilliseconds(700);
    static readonly TimeSpan RetryBusy = TimeSpan.FromSeconds(5);

    // Bilinen çok noktaya yayın (multicast) kanalları: gruba katılmadan bu portlarda çoğu mesaj duyulmaz.
    static readonly Dictionary<int, string> KnownGroups = new()
    {
        [1900] = "239.255.255.250", // SSDP / UPnP
        [3702] = "239.255.255.250", // WS-Discovery
        [5353] = "224.0.0.251",     // mDNS
        [5355] = "224.0.0.252",     // LLMNR
    };

    readonly ConcurrentQueue<Action> _requests = new();
    readonly Dictionary<int, Socket> _open = new();
    readonly SortedSet<int> _stations = new();
    readonly HashSet<int> _muted = new();
    readonly List<Echo> _echoes = new();
    readonly byte[] _buffer = new byte[65536];
    readonly Thread _thread;
    volatile bool _stop;

    RadioMode _mode = RadioMode.Scan;
    int _from = MinPort, _to = MaxPort, _blockFrom = MinPort, _blockTo = MinPort;
    int _channel, _seekSkip;
    DateTime _nextHop = DateTime.MaxValue;
    HashSet<IPAddress> _localAddresses = new();
    (int Port, IPAddress From, byte[] Data, DateTime Time)? _lastLocal;

    sealed class Echo { public required int Port; public required byte[] Data; public int Left; public DateTime Expires; }

    public event Action<Signal>? Received;
    public event Action<string>? Info;

    public volatile RadioState State = new(RadioMode.Scan, 0, MinPort, MaxPort, MinPort, MinPort, 0, [], []);

    public Radio() => _thread = new Thread(Run) { IsBackground = true, Name = "Radio" };

    public void Start() => _thread.Start();

    public void Dispose()
    {
        _stop = true;
        if (_thread.IsAlive) _thread.Join(2000);
    }

    // ---- İstekler (her iş parçacığından çağrılabilir) ----

    public void Scan(int from, int to) => _requests.Enqueue(() => StartScan(RadioMode.Scan, from, to, from));

    /// <summary>Bulunduğu yerden ileri doğru arar, ilk sinyalde o kanalda kalır.</summary>
    public void Seek() => _requests.Enqueue(() =>
    {
        int start = _mode == RadioMode.Tuned && _channel >= _from && _channel < _to ? _channel + 1 : _from;
        _seekSkip = _mode == RadioMode.Tuned ? _channel : 0;
        StartScan(RadioMode.Seek, _from, _to, start);
    });

    /// <summary>Son taranan aralığa döner; durdurulduysa kaldığı yerden sürer.</summary>
    public void Resume() => _requests.Enqueue(() =>
        StartScan(RadioMode.Scan, _from, _to, _mode == RadioMode.Stopped ? _blockFrom : _from));

    /// <summary>Dinlemeyi tümüyle bırakır ve bütün portları kapatır.</summary>
    public void Stop() => _requests.Enqueue(() =>
    {
        CloseAll();
        _mode = RadioMode.Stopped;
        _channel = 0;
    });

    public void Tune(int port) => _requests.Enqueue(() => TuneTo(port));

    public void Send(byte[] data) => _requests.Enqueue(() => Broadcast(data));

    public void ToggleMute(int port) => _requests.Enqueue(() =>
    {
        if (_muted.Remove(port))
        {
            // Sıradaki tura kadar beklemeden hemen dinle.
            if (Scanning && port >= _blockFrom && port <= _blockTo && !_open.ContainsKey(port)
                && TryOpen(port, share: false) is { } socket) _open[port] = socket;
            Info?.Invoke($"{port} kanalının sesi açıldı.");
            return;
        }
        _muted.Add(port);
        _stations.Remove(port);
        if (_mode != RadioMode.Tuned) Close(port);
        Info?.Invoke($"{port} kanalı taramada susturuldu.");
    });

    // ---- Radyo iş parçacığı ----

    bool Scanning => _mode is RadioMode.Scan or RadioMode.Seek;

    void Run()
    {
        while (!_stop)
        {
            try
            {
                while (_requests.TryDequeue(out var request)) request();
                if (Scanning && DateTime.UtcNow >= _nextHop) Hop();
                State = new(_mode, _channel, _from, _to, _blockFrom, _blockTo, _open.Count, [.. _stations], [.. _muted]);
                Poll(50_000);
            }
            catch (Exception e) when (e is SocketException or ObjectDisposedException or NetworkInformationException)
            {
                Info?.Invoke("Hata: " + e.Message);
                Thread.Sleep(200);
            }
        }
        foreach (var socket in _open.Values) socket.Dispose();
    }

    void StartScan(RadioMode mode, int from, int to, int start)
    {
        CloseAll();
        _localAddresses = LocalAddresses();
        (_mode, _from, _to, _channel) = (mode, from, to, 0);
        OpenBlock(start);
    }

    void Hop()
    {
        Poll(0); // kapanacak portlarda bekleyen mesaj kalmasın
        if (!Scanning) return; // arama az önce bir kanala kilitlendi
        OpenBlock(_blockTo >= _to ? _from : _blockTo + 1);
    }

    void OpenBlock(int start)
    {
        _blockFrom = start;
        _blockTo = Math.Min(start + BlockSize - 1, _to);

        // Bulunan istasyonlar tarama başka yerdeyken de açık kalır, sonraki mesajları kaçmaz.
        foreach (int port in _open.Keys.Where(p => (p < _blockFrom || p > _blockTo) && !_stations.Contains(p)).ToArray())
            Close(port);

        for (int port = _blockFrom; port <= _blockTo; port++)
        {
            if (_open.ContainsKey(port) || _muted.Contains(port)) continue;
            // Başka programın kullandığı port paylaşılmaz: paylaşmak o programın mesajlarını çalabilir.
            if (TryOpen(port, share: false) is { } socket) _open[port] = socket;
        }
        bool whole = _blockFrom == _from && _blockTo == _to;
        _nextHop = DateTime.UtcNow + (whole ? RetryBusy : Dwell);
    }

    void TuneTo(int port)
    {
        CloseAll();
        _localAddresses = LocalAddresses();
        _mode = RadioMode.Tuned;
        _channel = port;
        bool busy = IPGlobalProperties.GetIPGlobalProperties().GetActiveUdpListeners()
            .Any(e => e.Port == port && e.AddressFamily == AddressFamily.InterNetwork);
        if (TryOpen(port, share: true) is { } socket)
        {
            _open[port] = socket;
            Info?.Invoke($"{port} kanalındasınız. Yazıp Enter'a basınca yayın yapılır.");
            if (busy) Info?.Invoke($"{port} portunu başka bir program da kullanıyor; doğrudan gelen mesajlar yalnızca birinize ulaşabilir.");
        }
        else Info?.Invoke($"{port} portu açılamadı: başka bir program tek başına kullanıyor.");
    }

    static Socket? TryOpen(int port, bool share)
    {
        var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        try
        {
            if (share) socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            socket.EnableBroadcast = true;
            socket.Blocking = false;
            socket.Bind(new IPEndPoint(IPAddress.Any, port));
        }
        catch (SocketException)
        {
            socket.Dispose();
            return null;
        }
        if (KnownGroups.TryGetValue(port, out var group))
            foreach (var (address, _) in Interfaces())
                try
                {
                    socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.AddMembership,
                        new MulticastOption(IPAddress.Parse(group), address));
                }
                catch (SocketException) { /* bu ağ kartı multicast desteklemiyor */ }
        return socket;
    }

    void Close(int port)
    {
        if (_open.Remove(port, out var socket)) socket.Dispose();
    }

    void CloseAll()
    {
        foreach (var socket in _open.Values) socket.Dispose();
        _open.Clear();
    }

    void Poll(int microseconds)
    {
        if (_open.Count == 0)
        {
            Thread.Sleep(microseconds / 1000);
            return;
        }
        var ready = _open.Values.ToList();
        Socket.Select(ready, null, null, microseconds);
        foreach (var socket in ready)
        {
            int limit = 64; // tek bir gürültülü kanal diğerlerini bekletmesin
            do
            {
                // Arama kilitlenince soketler kapanır; kalanlar atlanır.
                if (socket.SafeHandle.IsClosed || !ReceiveOne(socket)) break;
            }
            while (--limit > 0 && !socket.SafeHandle.IsClosed && socket.Available > 0);
        }
    }

    bool ReceiveOne(Socket socket)
    {
        int port = ((IPEndPoint)socket.LocalEndPoint!).Port;
        EndPoint from = new IPEndPoint(IPAddress.Any, 0);
        int length;
        try { length = socket.ReceiveFrom(_buffer, ref from); }
        catch (SocketException) { return false; } // ör. ICMP "port kapalı" yanıtı
        Handle(new Signal(DateTime.Now, port, (IPEndPoint)from, _buffer[..length]));
        return true;
    }

    void Handle(Signal signal)
    {
        if (_localAddresses.Contains(signal.From!.Address) && (IsEcho(signal) || IsLocalDuplicate(signal))) return;
        if (_mode == RadioMode.Seek && signal.Port == _seekSkip) return;

        if (_stations.Count < MaxStations) _stations.Add(signal.Port);
        Received?.Invoke(signal);
        if (_mode == RadioMode.Seek) TuneTo(signal.Port);
    }

    /// <summary>Kendi yayınımızın bize geri dönen kopyası mı?</summary>
    bool IsEcho(Signal signal)
    {
        _echoes.RemoveAll(e => e.Expires < DateTime.UtcNow);
        var echo = _echoes.Find(e => e.Port == signal.Port && signal.From!.Port == e.Port && e.Data.AsSpan().SequenceEqual(signal.Data));
        if (echo == null) return false;
        if (--echo.Left <= 0) _echoes.Remove(echo);
        return true;
    }

    /// <summary>Bu bilgisayardaki başka bir programın aynı yayını, her ağ kartından bir kopya olarak gelir.</summary>
    bool IsLocalDuplicate(Signal signal)
    {
        bool duplicate = _lastLocal is { } last && last.Port == signal.Port && !last.From.Equals(signal.From!.Address)
            && signal.Time - last.Time < TimeSpan.FromMilliseconds(300) && last.Data.AsSpan().SequenceEqual(signal.Data);
        if (!duplicate) _lastLocal = (signal.Port, signal.From!.Address, signal.Data, signal.Time);
        return duplicate;
    }

    void Broadcast(byte[] data)
    {
        if (_mode != RadioMode.Tuned || !_open.TryGetValue(_channel, out var socket))
        {
            Info?.Invoke("Yayın yapılamadı: açık bir kanalda değilsiniz.");
            return;
        }
        int sent = 0;
        string? error = null;
        foreach (var (address, mask) in Interfaces())
        {
            try
            {
                socket.SendTo(data, new IPEndPoint(BroadcastOf(address, mask), _channel));
                sent++;
            }
            catch (SocketException e) { error = e.Message; }
        }
        if (sent == 0)
        {
            Info?.Invoke("Yayın yapılamadı: " + (error ?? "bağlı ağ yok."));
            return;
        }
        _echoes.Add(new Echo { Port = _channel, Data = data, Left = sent, Expires = DateTime.UtcNow.AddSeconds(2) });
        Received?.Invoke(new Signal(DateTime.Now, _channel, null, data));
    }

    // ---- Ağ kartları ----

    static IPAddress BroadcastOf(IPAddress address, IPAddress mask)
    {
        byte[] a = address.GetAddressBytes(), m = mask.GetAddressBytes();
        for (int i = 0; i < 4; i++) a[i] |= (byte)~m[i];
        return new IPAddress(a);
    }

    static List<(IPAddress Address, IPAddress Mask)> Interfaces() =>
        NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .SelectMany(n => n.GetIPProperties().UnicastAddresses)
            .Where(u => u.Address.AddressFamily == AddressFamily.InterNetwork && u.PrefixLength < 31)
            .Select(u => (u.Address, u.IPv4Mask))
            .ToList();

    /// <summary>Bu cihazın IPv4 adresleri; ağ geçidi olan (asıl ağa bağlı) kart başta gelir.</summary>
    public static List<(string Address, string Adapter)> DeviceAddresses() =>
        NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .OrderByDescending(n => n.GetIPProperties().GatewayAddresses.Any(g =>
                g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any)))
            .SelectMany(n => n.GetIPProperties().UnicastAddresses
                .Where(u => u.Address.AddressFamily == AddressFamily.InterNetwork)
                .Select(u => (u.Address.ToString(), n.Name)))
            .ToList();

    static HashSet<IPAddress> LocalAddresses() => [IPAddress.Loopback, .. Interfaces().Select(i => i.Address)];
}
