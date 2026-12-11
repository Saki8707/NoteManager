using System.Text.RegularExpressions;

namespace NoteManager.Core.Parsing;

public sealed class ParseResult
{
    /// <summary>Pronađeni INC brojevi (normalizovani, bez ponavljanja, redom pojavljivanja).</summary>
    public List<string> IncCandidates { get; } = new();
    /// <summary>Brojevi od 12 cifara bez prefiksa (ponuditi dodavanje INC).</summary>
    public List<string> BareNumberCandidates { get; } = new();
    public List<string> UserCandidates { get; } = new();

    public string? Inc => IncCandidates.Count == 1 ? IncCandidates[0] : null;
    public bool IncAmbiguous => IncCandidates.Count > 1;
    public string? User => UserCandidates.Count == 1 ? UserCandidates[0] : null;
    public bool UserAmbiguous => UserCandidates.Count > 1;
    /// <summary>
    /// Tekst napomene posle zaglavlja (INC, user, datum, vreme), npr. "TEREN ZAVRŠEN [TEREN]: Zamenjen kabli".
    /// Null ako tekst ne počinje zaglavljem ili posle njega nema teksta.
    /// </summary>
    public string? Note { get; set; }
    public bool NothingFound => IncCandidates.Count == 0 && BareNumberCandidates.Count == 0 && UserCandidates.Count == 0 && Note == null;
}

/// <summary>
/// Izdvaja INC, user i napomenu za Kayako iz nalepljenog teksta, npr.
/// "INC000012345692 petar.petrovic 4.12.2026 13:44:57 TEREN ZAVRŠEN [TEREN]: Zamenjen kabli"
/// → INC000012345692 · petar.petrovic · "TEREN ZAVRŠEN [TEREN]: Zamenjen kabli".
/// Datum i vreme se nikada ne upisuju.
/// </summary>
public static partial class PasteParser
{
    public static ParseResult Parse(string? text)
    {
        var r = ParseIds(text);
        if (!string.IsNullOrWhiteSpace(text)) r.Note = ExtractNote(text, r);
        return r;
    }

    /// <summary>
    /// Preskače zaglavlje na početku teksta (INC brojevi, user kandidati, datum, vreme, separatori)
    /// i vraća ostatak teksta, sa sačuvanim prelomima redova. Zaglavlje mora sadržati INC ili user.
    /// </summary>
    private static string? ExtractNote(string text, ParseResult r)
    {
        text = text.Replace(' ', ' ');
        int pos = 0;
        bool sawId = false;
        foreach (Match m in Regex.Matches(text, @"\S+"))
        {
            var raw = m.Value;
            var t = CleanToken(raw);
            bool isInc = IncRx().Match(raw) is { Success: true } im && im.Length == raw.TrimEnd('.', ',', ';').Length
                         || r.BareNumberCandidates.Contains(t);
            bool isUser = r.UserCandidates.Contains(t);
            bool isDateTime = DateRx().IsMatch(t) || TimeRx().IsMatch(t);
            bool isSeparator = raw is "-" or "–" or "|" or "/" or "," or ";";
            if (isInc || isUser) sawId = true;
            else if (!isDateTime && !isSeparator) break;
            pos = m.Index + m.Length;
            if (pos >= text.Length) { pos = text.Length; break; }
        }
        if (!sawId) return null;
        var note = text[pos..].Trim().TrimStart('-', '–', '|', ',', ';').Trim();
        return note.Length == 0 ? null : note;
    }

    [GeneratedRegex(@"(?i)(?<![A-Za-z0-9])INC[ \t]?(\d+)(?!\d)")] private static partial Regex IncRx();
    [GeneratedRegex(@"(?<![\d.])\d{12}(?![\d.])")] private static partial Regex BareRx();
    [GeneratedRegex(@"^\d{1,4}[./-]\d{1,2}[./-]\d{1,4}\.?$")] private static partial Regex DateRx();
    [GeneratedRegex(@"^\d{1,2}:\d{2}(:\d{2})?([.,]\d+)?$")] private static partial Regex TimeRx();
    // korisničko ime sa tačkom (ime.prezime, petar.petrovic, j.doe2)
    [GeneratedRegex(@"^[\p{L}][\p{L}\d_\-]*(\.[\p{L}\d_\-]+)+$")] private static partial Regex DottedUserRx();
    [GeneratedRegex(@"^[\p{L}][\p{L}\d._\-]{1,63}$")] private static partial Regex LooseUserRx();

    private static readonly char[] TrimChars = { ',', ';', '(', ')', '[', ']', '"', '\'', '<', '>', '{', '}', '«', '»', '„', '“', '”' };

    private static ParseResult ParseIds(string? text)
    {
        var r = new ParseResult();
        if (string.IsNullOrWhiteSpace(text)) return r;
        text = text.Replace(' ', ' ');

        foreach (Match m in IncRx().Matches(text))
        {
            var inc = "INC" + m.Groups[1].Value;
            if (!r.IncCandidates.Contains(inc)) r.IncCandidates.Add(inc);
        }
        if (r.IncCandidates.Count == 0)
        {
            foreach (Match m in BareRx().Matches(text))
                if (!r.BareNumberCandidates.Contains(m.Value)) r.BareNumberCandidates.Add(m.Value);
        }

        var rawTokens = Regex.Split(text, @"\s+").Where(t => t.Length > 0).ToList();
        var tokens = rawTokens.Select(CleanToken).ToList();

        var strong = new List<string>();
        for (int i = 0; i < tokens.Count; i++)
        {
            var t = tokens[i];
            if (rawTokens[i].EndsWith(':')) continue; // "[TEREN]:" i slično su oznake, ne user
            if (!IsUserLike(t)) continue;
            if (DottedUserRx().IsMatch(t) && !strong.Contains(t)) strong.Add(t);
        }

        if (strong.Count > 0)
        {
            r.UserCandidates.AddRange(strong);
            return r;
        }

        // Slabiji pokušaj: reč odmah posle INC broja, ako liči na korisničko ime (mala slova/cifre/_).
        for (int i = 0; i < tokens.Count - 1; i++)
        {
            if (!IncRx().IsMatch(tokens[i]) || IncRx().Match(tokens[i]).Length != tokens[i].Length) continue;
            var next = tokens[i + 1];
            if (rawTokens[i + 1].EndsWith(':')) continue;
            if (IsUserLike(next) && LooseUserRx().IsMatch(next) &&
                (next.Any(char.IsDigit) || next.Contains('_') || next.All(c => !char.IsLetter(c) || char.IsLower(c))))
            {
                if (!r.UserCandidates.Contains(next)) r.UserCandidates.Add(next);
            }
        }
        return r;
    }

    private static string CleanToken(string t)
    {
        t = t.Trim(TrimChars);
        while (t.EndsWith('.') || t.EndsWith(',') || t.EndsWith(';')) t = t[..^1];
        return t;
    }

    private static bool IsUserLike(string t)
    {
        if (t.Length < 2 || t.Length > 64) return false;
        if (t.Contains('@') || t.Contains('/') || t.Contains('\\') || t.Contains(':')) return false;
        if (DateRx().IsMatch(t) || TimeRx().IsMatch(t)) return false;
        if (t.All(c => char.IsDigit(c) || c == '.' || c == '-' || c == '/')) return false;
        if (t.StartsWith("INC", StringComparison.OrdinalIgnoreCase) && t.Skip(3).All(char.IsDigit)) return false;
        if (!t.Any(char.IsLetter)) return false;
        // Reči pisane velikim slovima (TEREN, ZAVRŠEN) nisu korisnička imena.
        if (t.Where(char.IsLetter).All(char.IsUpper)) return false;
        return true;
    }
}
