using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Net.NetworkInformation;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Wpf.Ui.Controls;

namespace UdpRadio;

public partial class MainWindow : FluentWindow
{
    const int MaxMessages = 2000, MaxPending = 5000, PerTick = 300;

    readonly Radio _radio = new();
    readonly ConcurrentQueue<Signal> _signals = new();
    readonly ConcurrentQueue<string> _infos = new();
    readonly ObservableCollection<MessageItem> _messages = new();
    readonly ObservableCollection<StationItem> _stations = new();
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(50) };
    ScrollViewer? _scroller;
    RadioState? _shown;

    public MainWindow()
    {
        InitializeComponent();
        MessageList.ItemsSource = _messages;
        StationList.ItemsSource = _stations;
        BandDial.PortChosen += _radio.Tune;
        // Radyo kendi iş parçacığından bildirir; ekran bunları zamanlayıcıyla toplu işler.
        _radio.Received += s => { if (_signals.Count < MaxPending) _signals.Enqueue(s); };
        _radio.Info += _infos.Enqueue;
        _timer.Tick += (_, _) => Tick();
        PreviewKeyDown += OnWindowKey;
        Loaded += (_, _) =>
        {
            ShowAddress();
            NetworkChange.NetworkAddressChanged += OnNetworkChanged;
            _radio.Scan(Radio.MinPort, Radio.MaxPort);
            _radio.Start();
            _timer.Start();
        };
        Closed += (_, _) => { NetworkChange.NetworkAddressChanged -= OnNetworkChanged; _timer.Stop(); _radio.Dispose(); };
    }

    // ---- Bu cihazın adresi ----

    void OnNetworkChanged(object? sender, EventArgs e) => Dispatcher.BeginInvoke(ShowAddress);

    void ShowAddress()
    {
        try
        {
            var addresses = Radio.DeviceAddresses();
            AddressText.Text = addresses.Count > 0 ? "Bu cihaz: " + addresses[0].Address : "Ağ bağlantısı yok";
            AddressText.ToolTip = addresses.Count > 0 ? string.Join("\n", addresses.Select(a => $"{a.Address}  ({a.Adapter})")) : null;
        }
        catch (NetworkInformationException) { AddressText.Text = "IP adresi okunamadı"; }
    }

    // ---- Radyodan ekrana ----

    void Tick()
    {
        ShowState(_radio.State);
        while (_infos.TryDequeue(out var info)) InfoText.Text = info;

        _scroller ??= FindScroller(MessageList);
        bool atEnd = _scroller == null || _scroller.VerticalOffset >= _scroller.ScrollableHeight - 4;
        bool added = false;
        for (int i = 0; i < PerTick && _signals.TryDequeue(out var signal); i++)
        {
            Station(signal.Port).Hear(signal);
            if (_messages.Count > 0 && _messages[^1].TryMerge(signal)) continue;
            _messages.Add(new MessageItem(signal, HexBox.IsChecked == true));
            if (_messages.Count > MaxMessages) _messages.RemoveAt(0);
            added = true;
        }
        // Kullanıcı yukarıyı okurken liste kaymasın.
        if (added && atEnd) MessageList.ScrollIntoView(_messages[^1]);
    }

    void ShowState(RadioState state)
    {
        if (ReferenceEquals(state, _shown)) return;
        var before = _shown;
        _shown = state;
        BandDial.Show(state);

        bool tuned = state.Mode == RadioMode.Tuned, open = tuned && state.Listening > 0;
        string status = state.Mode switch
        {
            RadioMode.Tuned => open ? "Kanalda" : "Kanal açılamadı",
            RadioMode.Seek => "Yayın aranıyor",
            RadioMode.Stopped => "Durduruldu, dinlenmiyor",
            _ => "Taranıyor",
        };
        bool stopped = state.Mode == RadioMode.Stopped;
        var color = (Brush)FindResource(stopped ? "TextFillColorSecondaryBrush" : tuned ? "Live" : "Scan");
        StatusText.Text = status;
        StatusText.Foreground = Lamp.Fill = color;
        ChannelText.Text = stopped ? "—" : tuned ? state.Channel.ToString() : $"{state.BlockFrom}–{state.BlockTo}";

        if (before != null && before.Mode == state.Mode && before.Channel == state.Channel && before.Listening > 0 == state.Listening > 0
            && before.Muted.SequenceEqual(state.Muted)) return;

        PreviousButton.IsEnabled = NextButton.IsEnabled = tuned;
        MessageBox.IsEnabled = SendButton.IsEnabled = open;
        MessageBox.PlaceholderText = open ? $"{state.Channel} kanalında ağdaki herkese yayınla" : "Yayın yapmak için bir kanala geçin";
        ScanButton.IsEnabled = state.Mode != RadioMode.Scan;
        StopButton.IsEnabled = !stopped;
        if (!tuned && before?.Mode == RadioMode.Tuned) InfoText.Text = "";
        foreach (var station in _stations)
        {
            station.Current = tuned && station.Port == state.Channel;
            station.Muted = state.Muted.Contains(station.Port);
        }
        StationList.SelectedItem = _stations.FirstOrDefault(s => s.Current);
    }

    StationItem Station(int port)
    {
        int at = 0;
        while (at < _stations.Count && _stations[at].Port < port) at++;
        if (at < _stations.Count && _stations[at].Port == port) return _stations[at];
        var station = new StationItem(port) { Current = _shown is { Mode: RadioMode.Tuned } s && s.Channel == port };
        _stations.Insert(at, station);
        if (station.Current) StationList.SelectedItem = station;
        NoStations.Visibility = Visibility.Collapsed;
        return station;
    }

    static ScrollViewer? FindScroller(DependencyObject parent)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if ((child as ScrollViewer ?? FindScroller(child)) is { } found) return found;
        }
        return null;
    }

    // ---- Kanal ve tarama ----

    void OnWindowKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F2 || e.Key == Key.Escape && MessageBox.Text == "" && _radio.State.Mode is RadioMode.Tuned or RadioMode.Seek) _radio.Resume();
        else if (e.Key == Key.F3) _radio.Seek();
        else if (e.Key == Key.F4 && Keyboard.Modifiers == ModifierKeys.None) _radio.Stop();
        else return;
        e.Handled = true;
    }

    void OnScan(object sender, RoutedEventArgs e) => _radio.Resume();
    void OnStop(object sender, RoutedEventArgs e) => _radio.Stop();
    void OnSeek(object sender, RoutedEventArgs e) => _radio.Seek();
    void OnPrevious(object sender, RoutedEventArgs e) => Step(-1);
    void OnNext(object sender, RoutedEventArgs e) => Step(+1);

    void Step(int by)
    {
        int port = _radio.State.Channel + by;
        _radio.Tune(port < Radio.MinPort ? Radio.MaxPort : port > Radio.MaxPort ? Radio.MinPort : port);
    }

    void OnChannelKey(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) OnGo(sender, e); }

    void OnGo(object sender, RoutedEventArgs e)
    {
        if (Channels.TryPort(ChannelBox.Text, out int port)) { _radio.Tune(port); ChannelBox.Clear(); }
        else InfoText.Text = $"Kanal {Radio.MinPort}-{Radio.MaxPort} arasında bir sayı olmalı.";
    }

    void OnRangeKey(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) OnRange(sender, e); }

    void OnRange(object sender, RoutedEventArgs e)
    {
        if (Channels.TryRange($"{FromBox.Text}-{ToBox.Text}", out int from, out int to)) _radio.Scan(from, to);
        else InfoText.Text = $"Aralık {Radio.MinPort}-{Radio.MaxPort} içinde olmalı ve başı sonundan küçük olmalı.";
    }

    void OnFullBand(object sender, RoutedEventArgs e)
    {
        FromBox.Text = Radio.MinPort.ToString();
        ToBox.Text = Radio.MaxPort.ToString();
        _radio.Scan(Radio.MinPort, Radio.MaxPort);
    }

    // ---- İstasyonlar ----

    void OnStationClick(object sender, MouseButtonEventArgs e)
    {
        // Çift tıklamanın ikinci vuruşu az önce geçilen kanaldan çıkarmasın.
        if (e.ClickCount == 1) e.Handled = ToggleStation(sender);
    }

    void OnStationKey(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) ToggleStation(sender); }

    /// <summary>Kanala geçer; zaten o kanaldaysa seçimi kaldırıp taramaya döner ve true verir.</summary>
    bool ToggleStation(object row)
    {
        if (row is not FrameworkElement { DataContext: StationItem s }) return false;
        bool leave = _radio.State is { Mode: RadioMode.Tuned } state && state.Channel == s.Port;
        if (leave) _radio.Resume();
        else _radio.Tune(s.Port);
        return leave;
    }

    void OnMute(object sender, RoutedEventArgs e) { if (sender is FrameworkElement { DataContext: StationItem s }) _radio.ToggleMute(s.Port); }

    // ---- Mesajlar ----

    void OnMessageKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) OnSend(sender, e);
        else if (e.Key == Key.Escape) { MessageBox.Clear(); e.Handled = true; }
    }

    void OnSend(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(MessageBox.Text)) return;
        _radio.Send(Encoding.UTF8.GetBytes(MessageBox.Text));
        MessageBox.Clear();
        MessageBox.Focus();
    }

    void OnHex(object sender, RoutedEventArgs e)
    {
        foreach (var message in _messages) message.SetHex(HexBox.IsChecked == true);
    }

    void OnClear(object sender, RoutedEventArgs e) => _messages.Clear();

    void OnListKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.C && Keyboard.Modifiers == ModifierKeys.Control) { OnCopy(sender, e); e.Handled = true; }
    }

    void OnCopy(object sender, RoutedEventArgs e)
    {
        var selected = _messages.Where(MessageList.SelectedItems.Contains).ToList();
        if (selected.Count == 0) return;
        try { Clipboard.SetText(string.Join(Environment.NewLine, selected)); }
        catch (System.Runtime.InteropServices.COMException) { InfoText.Text = "Kopyalanamadı: panoyu başka bir program kullanıyor."; }
    }

    void OnTuneSelected(object sender, RoutedEventArgs e) { if (MessageList.SelectedItem is MessageItem m) _radio.Tune(m.Port); }
    void OnMessageClick(object sender, MouseButtonEventArgs e)
    {
        // Ctrl ve Shift ile çoklu seçim listenin kendi davranışında kalır.
        if (e.ClickCount != 1 || Keyboard.Modifiers != ModifierKeys.None || sender is not ListBoxItem { IsSelected: true } row) return;
        row.IsSelected = false;
        e.Handled = true;
    }

    void OnMessageDoubleClick(object sender, MouseButtonEventArgs e) { if (sender is FrameworkElement { DataContext: MessageItem m }) _radio.Tune(m.Port); }
}
