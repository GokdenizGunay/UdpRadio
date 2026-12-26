namespace UdpRadio;

/// <summary>Kullanıcının yazdığı kanal ve aralıkları çözümler.</summary>
static class Channels
{
    public static bool TryPort(string s, out int port) =>
        int.TryParse(s.Trim(), out port) && port is >= Radio.MinPort and <= Radio.MaxPort;

    public static bool TryRange(string s, out int from, out int to)
    {
        from = to = 0;
        var parts = s.Split('-');
        return parts.Length == 2 && TryPort(parts[0], out from) && TryPort(parts[1], out to) && from < to;
    }
}
