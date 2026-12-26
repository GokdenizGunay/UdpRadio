using CommunityToolkit.Mvvm.ComponentModel;

namespace UdpRadio;

/// <summary>Mesaj listesindeki satır.</summary>
sealed class MessageItem(Signal signal, bool hex) : ObservableObject
{
    public Signal Signal { get; private set; } = signal;
    public int Port => Signal.Port;
    public bool Own => Signal.From == null;
    public string Time => Signal.Time.ToString("HH:mm:ss");
    public string Sender => Signal.From?.Address.ToString() ?? "Siz";
    public string Body { get; private set; } = Text.Decode(signal.Data, hex);
    public int Repeat { get; private set; } = 1;
    public string RepeatText => Repeat > 1 ? "×" + Repeat : "";

    /// <summary>Aynı kaynaktan arka arkaya gelen aynı mesaj yeni satır açmaz.</summary>
    public bool TryMerge(Signal next)
    {
        if (Own || next.From == null || next.Port != Port || !next.From.Equals(Signal.From)
            || !next.Data.AsSpan().SequenceEqual(Signal.Data)) return false;
        Signal = next;
        Repeat++;
        OnPropertyChanged(nameof(Time));
        OnPropertyChanged(nameof(RepeatText));
        return true;
    }

    public void SetHex(bool hex)
    {
        Body = Text.Decode(Signal.Data, hex);
        OnPropertyChanged(nameof(Body));
    }

    public override string ToString() => $"{Time}\t{Port}\t{Sender}\t{Body}";
}

/// <summary>Soldaki istasyon listesindeki satır.</summary>
sealed class StationItem(int port) : ObservableObject
{
    int _count;
    bool _muted, _current;

    public int Port { get; } = port;
    public string Detail { get; private set; } = "";
    public string Preview { get; private set; } = "";
    public bool Muted { get => _muted; set { if (SetProperty(ref _muted, value)) OnPropertyChanged(nameof(MuteText)); } }
    public bool Current { get => _current; set => SetProperty(ref _current, value); }
    public string MuteText => Muted ? "Sesi aç" : "Taramada sustur";

    public void Hear(Signal signal)
    {
        _count++;
        Detail = $"{_count} mesaj · {signal.Time:HH:mm:ss}";
        Preview = Text.Decode(signal.Data, hex: false);
        OnPropertyChanged(nameof(Detail));
        OnPropertyChanged(nameof(Preview));
    }

    public override string ToString() => $"Kanal {Port}";
}
