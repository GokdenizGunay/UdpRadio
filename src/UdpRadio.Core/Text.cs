using System.Globalization;
using System.Text;

namespace UdpRadio;

static class Text
{
    static readonly UTF8Encoding Strict = new(false, throwOnInvalidBytes: true);

    /// <summary>
    /// Datagramı ekrana güvenle yazılabilecek metne çevirir. Ağdan gelen kontrol karakterleri
    /// (ör. görünmez yön işaretleri) ekrana ulaşmaz; metin olmayan veri hex gösterilir.
    /// </summary>
    public static string Decode(byte[] data, bool hex)
    {
        if (data.Length == 0) return "(boş mesaj)";
        if (!hex)
        {
            try
            {
                string text = Strict.GetString(data).TrimEnd('\0', '\r', '\n');
                int control = text.Count(c => char.IsControl(c) && c is not ('\r' or '\n' or '\t'));
                if (text.Length > 0 && control * 10 <= text.Length) return Limit(Clean(text), 2000);
            }
            catch (DecoderFallbackException) { }
        }
        const int max = 64;
        string bytes = BitConverter.ToString(data, 0, Math.Min(data.Length, max)).Replace('-', ' ');
        return $"[{data.Length} bayt] {bytes}{(data.Length > max ? " …" : "")}";
    }

    static string Limit(string s, int max) => s.Length <= max ? s : s[..max] + " …";

    static string Clean(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var rune in text.Replace("\r\n", "\n").EnumerateRunes())
        {
            if (rune.Value is '\n' or '\r') sb.Append(" ⏎ ");
            else if (rune.Value == '\t') sb.Append(' ');
            else if (Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control or UnicodeCategory.Format
                or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator) sb.Append('·');
            else sb.Append(rune.ToString());
        }
        return sb.ToString();
    }
}
