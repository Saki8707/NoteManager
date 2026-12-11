using System.Text;
using System.Text.RegularExpressions;

namespace NoteManager.Core.Text;

/// <summary>Uklanjanje viška razmaka bez uništavanja namernih preloma redova.</summary>
public static partial class WhitespaceCleaner
{
    [GeneratedRegex(@"[ \t ]{2,}")] private static partial Regex MultiSpace();
    [GeneratedRegex(@"[\t ]")] private static partial Regex TabRx();

    /// <summary>Jednoredno polje (User, INC): spoljni razmaci, višestruki razmaci i tabovi.</summary>
    public static string CleanSingleLine(string? s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        s = s.Replace("\r", " ").Replace("\n", " ");
        s = TabRx().Replace(s, " ");
        s = MultiSpace().Replace(s, " ");
        return s.Trim();
    }

    /// <summary>
    /// Višeredno polje: u svakom redu sabija višestruke razmake/tabove i skida razmake na kraju reda;
    /// prazni redovi i prelomi ostaju. Skida prazne redove samo na samom početku i kraju teksta.
    /// Uvlačenje na početku reda se čuva (može biti namerni raspored).
    /// </summary>
    public static string CleanMultiLine(string? s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var lines = s.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var sb = new StringBuilder(s.Length);
        for (int i = 0; i < lines.Length; i++)
        {
            var body = TabRx().Replace(lines[i], " ");
            body = MultiSpace().Replace(body, " ").Trim(' ');
            if (i > 0) sb.Append('\n');
            sb.Append(body);
        }
        // skini prazne redove samo na početku i kraju teksta
        return sb.ToString().Trim('\n');
    }
}

public sealed class TextReplacement
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Abbreviation { get; set; } = "";
    public string Text { get; set; } = "";
    public bool Enabled { get; set; } = true;
}

public sealed record ExpansionResult(string Text, int CaretIndex);

/// <summary>
/// Automatske zamene: aktiviraju se kada se posle skraćenice otkuca razmak, samo za celu reč.
/// Zamenjeni tekst se ne obrađuje ponovo (nema petlji).
/// </summary>
public static class TextExpander
{
    public static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c == '_';

    /// <summary>
    /// Proverava tekst posle unosa razmaka na poziciji caret-1. Ako reč pre razmaka odgovara
    /// uključenoj skraćenici (tačno, bez obzira na mala/velika slova), vraća novi tekst i poziciju kursora.
    /// </summary>
    public static ExpansionResult? TryExpand(string text, int caret, IEnumerable<TextReplacement> replacements)
    {
        if (caret <= 0 || caret > text.Length) return null;
        char typed = text[caret - 1];
        if (typed != ' ') return null;
        int end = caret - 1;
        int start = end;
        while (start > 0 && IsWordChar(text[start - 1])) start--;
        if (start == end) return null;
        // cela reč: pre nje mora biti početak ili znak koji nije deo reči
        if (start > 0 && !char.IsWhiteSpace(text[start - 1]) && !char.IsPunctuation(text[start - 1])) return null;
        var word = text.Substring(start, end - start);
        var rep = replacements.FirstOrDefault(r => r.Enabled && !string.IsNullOrWhiteSpace(r.Abbreviation) &&
                                                   string.Equals(r.Abbreviation.Trim(), word, StringComparison.OrdinalIgnoreCase));
        if (rep == null) return null;
        var expansion = rep.Text ?? "";
        // Ako zamena već završava razmakom/dvotačkom-razmakom, ne dupliraj razmak.
        var suffix = expansion.EndsWith(' ') ? "" : " ";
        var newText = text[..start] + expansion + suffix + text[caret..];
        return new ExpansionResult(newText, start + expansion.Length + suffix.Length);
    }

    /// <summary>Provera duplikata skraćenica (bez obzira na velika/mala slova).</summary>
    public static IReadOnlyList<string> DuplicateAbbreviations(IEnumerable<TextReplacement> reps) =>
        reps.Where(r => !string.IsNullOrWhiteSpace(r.Abbreviation))
            .GroupBy(r => r.Abbreviation.Trim().ToLowerInvariant())
            .Where(g => g.Count() > 1).Select(g => g.Key).ToList();

    public static bool IsValidAbbreviation(string? a) =>
        !string.IsNullOrWhiteSpace(a) && a.Trim().All(IsWordChar);
}
