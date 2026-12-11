using System.Text.RegularExpressions;

namespace NoteManager.Core.Parsing;

public enum IncStatus { Empty, Valid, MissingPrefix, WrongLength, InvalidChars }

public sealed record IncCheck(string Normalized, IncStatus Status, string Message)
{
    public bool IsWarning => Status is IncStatus.MissingPrefix or IncStatus.WrongLength or IncStatus.InvalidChars;
}

/// <summary>Validacija INC broja: INC + 12 cifara. Upozorenja nikada ne blokiraju kopiranje.</summary>
public static partial class IncValidator
{
    public const int DigitCount = 12;

    [GeneratedRegex(@"^INC\d{12}$")] private static partial Regex ValidRx();
    [GeneratedRegex(@"^\d{12}$")] private static partial Regex BareRx();
    [GeneratedRegex(@"^INC\d+$")] private static partial Regex PrefixDigitsRx();

    /// <summary>Uklanja spoljne razmake i prefiks inc/Inc pretvara u INC. Cifre se ne menjaju.</summary>
    public static string Normalize(string? value)
    {
        var s = (value ?? "").Trim();
        if (s.Length >= 3 && s.StartsWith("inc", StringComparison.OrdinalIgnoreCase))
            s = "INC" + s.Substring(3);
        return s;
    }

    public static IncCheck Check(string? value)
    {
        var n = Normalize(value);
        if (n.Length == 0) return new(n, IncStatus.Empty, "");
        if (ValidRx().IsMatch(n)) return new(n, IncStatus.Valid, "");
        if (BareRx().IsMatch(n))
            return new(n, IncStatus.MissingPrefix, "INC broj nema prefiks INC. Dodati prefiks?");
        if (PrefixDigitsRx().IsMatch(n))
        {
            int digits = n.Length - 3;
            return new(n, IncStatus.WrongLength, $"INC broj ima {digits} cifara umesto {DigitCount}.");
        }
        if (n.All(char.IsDigit))
            return new(n, IncStatus.WrongLength, $"Broj ima {n.Length} cifara; očekuje se INC + {DigitCount} cifara.");
        return new(n, IncStatus.InvalidChars, "INC broj sadrži nedozvoljene znakove (očekuje se INC + 12 cifara).");
    }

    /// <summary>Ključ za proveru duplikata; prazan INC se nikada ne poredi.</summary>
    public static string? DuplicateKey(string? value)
    {
        var n = Normalize(value);
        if (n.Length == 0) return null;
        if (BareRx().IsMatch(n)) n = "INC" + n;
        return n.ToUpperInvariant();
    }
}
