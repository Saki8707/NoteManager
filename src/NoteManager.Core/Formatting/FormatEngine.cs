using System.Security.Cryptography;
using System.Text;
using NoteManager.Core.Models;

namespace NoteManager.Core.Formatting;

/// <summary>
/// Jednostavna zamena promenljivih u šablonima formata. Ne izvršava kod:
/// prepoznaje samo {ime} iz fiksne liste; {{ i }} daju doslovne vitičaste zagrade.
/// </summary>
public static class FormatEngine
{
    public static readonly string[] Variables =
        { "user", "inc", "category", "status", "called", "problem", "kayako_note", "portal_note" };

    public static readonly IReadOnlyDictionary<string, string> VariableLabels = new Dictionary<string, string>
    {
        ["user"] = "User",
        ["inc"] = "INC broj",
        ["category"] = "Kategorija",
        ["status"] = "Status",
        ["called"] = "Pozvan",
        ["problem"] = "Opis problema",
        ["kayako_note"] = "Napomena za Kayako",
        ["portal_note"] = "Napomena za portal",
    };

    public const string DefaultCrm = "{inc} {user} {kayako_note}";
    public const string DefaultKayako = "{user}\n\n{problem}\n\n{kayako_note}";
    public static readonly string[] DefaultExcelColumns =
        { "{category}", "{status}", "{called}", "{inc}", "{user}", "{kayako_note}", "{portal_note}" };

    /// <summary>Popunjava šablon. Prelomi redova se normalizuju na \n.</summary>
    public static string Render(string template, IReadOnlyDictionary<string, string> vars)
    {
        template = NormalizeNewlines(template ?? "");
        var sb = new StringBuilder(template.Length + 64);
        int i = 0;
        while (i < template.Length)
        {
            char c = template[i];
            if (c == '{')
            {
                if (i + 1 < template.Length && template[i + 1] == '{') { sb.Append('{'); i += 2; continue; }
                int end = template.IndexOf('}', i + 1);
                if (end > i)
                {
                    var name = template.Substring(i + 1, end - i - 1);
                    if (vars.TryGetValue(name, out var val))
                    {
                        sb.Append(NormalizeNewlines(val ?? ""));
                        i = end + 1;
                        continue;
                    }
                }
                sb.Append(c); i++;
                continue;
            }
            if (c == '}' && i + 1 < template.Length && template[i + 1] == '}') { sb.Append('}'); i += 2; continue; }
            sb.Append(c); i++;
        }
        return sb.ToString();
    }

    /// <summary>Vraća nepoznate promenljive iz šablona (za upozorenje u podešavanjima).</summary>
    public static IReadOnlyList<string> UnknownVariables(string template)
    {
        var result = new List<string>();
        template ??= "";
        int i = 0;
        while (i < template.Length)
        {
            if (template[i] == '{')
            {
                if (i + 1 < template.Length && template[i + 1] == '{') { i += 2; continue; }
                int end = template.IndexOf('}', i + 1);
                if (end > i)
                {
                    var name = template.Substring(i + 1, end - i - 1);
                    if (!Variables.Contains(name) && !result.Contains(name)) result.Add(name);
                    i = end + 1; continue;
                }
            }
            i++;
        }
        return result;
    }

    public static string NormalizeNewlines(string s) => s.Replace("\r\n", "\n").Replace('\r', '\n');

    public static string ToClipboardText(string s) => NormalizeNewlines(s).Replace("\n", "\r\n");

    /// <summary>
    /// Jedna TSV ćelija (čist tekst): tabovi/prelomi postaju razmak, zaštita od Excel formula.
    /// Provereno lepljenjem u Excel: apostrof ostaje vidljiv, a vodeći razmak sprečava formulu
    /// (= + - @ i navodnik na početku). Excel pri običnom Ctrl+V koristi HTML verziju (vidi
    /// <see cref="ExcelHtmlFragment"/>), u kojoj vrednost ostaje tačno kao u unosu.
    /// </summary>
    public static string SanitizeTsvCell(string value)
    {
        var s = CleanCell(value);
        return IsFormulaRisk(s) ? " " + s : s;
    }

    public static bool IsFormulaRisk(string s) =>
        s.Length > 0 && (s[0] == '=' || s[0] == '+' || s[0] == '-' || s[0] == '@' || s[0] == '"');

    /// <summary>Tabovi i prelomi redova postaju razmak; ostali kontrolni znakovi se uklanjaju.</summary>
    public static string CleanCell(string value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        var sb = new StringBuilder(value.Length);
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            if (c == '\r')
            {
                if (i + 1 < value.Length && value[i + 1] == '\n') i++;
                sb.Append(' ');
            }
            else if (c == '\n' || c == '\t' || c == '\v' || c == '\f') sb.Append(' ');
            else if (char.IsControl(c)) { /* izbaci ostale kontrolne znakove */ }
            else sb.Append(c);
        }
        return sb.ToString();
    }

    public static string RenderExcel(IReadOnlyList<string> columns, IReadOnlyDictionary<string, string> vars)
        => string.Join("\t", columns.Select(col => SanitizeTsvCell(Render(col, vars))));

    /// <summary>
    /// HTML tabela (jedan red) za clipboard. Ćelije koje bi Excel protumačio kao formulu dobijaju
    /// tekstualni format (mso-number-format:\@), pa se prikazuju tačno kako su unete.
    /// </summary>
    public static string ExcelHtmlFragment(IReadOnlyList<string> columns, IReadOnlyDictionary<string, string> vars)
    {
        var sb = new StringBuilder("<table><tr>");
        foreach (var col in columns)
        {
            var v = CleanCell(Render(col, vars));
            sb.Append(IsFormulaRisk(v) ? "<td style=\"mso-number-format:\\@\">" : "<td>");
            sb.Append(System.Net.WebUtility.HtmlEncode(v));
            sb.Append("</td>");
        }
        sb.Append("</tr></table>");
        return sb.ToString();
    }

    /// <summary>
    /// Pravi Windows "HTML Format" (CF_HTML) sadržaj sa UTF-8 deklaracijom, da bi Excel ispravno
    /// prikazao š, đ, č, ć, ž. Pomeraji u zaglavlju su u UTF-8 bajtovima.
    /// </summary>
    public static string BuildCfHtml(string fragment)
    {
        const string pre = "<html><head><meta http-equiv=\"Content-Type\" content=\"text/html; charset=utf-8\"></head><body><!--StartFragment-->";
        const string post = "<!--EndFragment--></body></html>";
        const string hdr = "Version:0.9\r\nStartHTML:{0:D10}\r\nEndHTML:{1:D10}\r\nStartFragment:{2:D10}\r\nEndFragment:{3:D10}\r\n";
        var enc = Encoding.UTF8;
        int hlen = string.Format(hdr, 0, 0, 0, 0).Length;
        int sh = hlen, sf = sh + enc.GetByteCount(pre), ef = sf + enc.GetByteCount(fragment), eh = ef + enc.GetByteCount(post);
        return string.Format(hdr, sh, eh, sf, ef) + pre + fragment + post;
    }

    public static string Hash(string output)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(output));
        return Convert.ToHexString(bytes, 0, 12);
    }
}

/// <summary>Konfiguracija tri Copy formata.</summary>
public sealed class CopyFormats
{
    public string Crm { get; set; } = FormatEngine.DefaultCrm;
    public string Kayako { get; set; } = FormatEngine.DefaultKayako;
    public List<string> ExcelColumns { get; set; } = FormatEngine.DefaultExcelColumns.ToList();

    public string Render(CopyKind kind, NoteFields f)
    {
        var vars = f.ToVariables();
        return kind switch
        {
            CopyKind.Crm => FormatEngine.Render(Crm, vars),
            CopyKind.Kayako => FormatEngine.Render(Kayako, vars),
            CopyKind.Excel => FormatEngine.RenderExcel(ExcelColumns, vars),
            _ => ""
        };
    }

    public string ExcelHtml(NoteFields f) => FormatEngine.ExcelHtmlFragment(ExcelColumns, f.ToVariables());

    public static string Key(CopyKind k) => k switch { CopyKind.Crm => "crm", CopyKind.Kayako => "kayako", _ => "excel" };

    public CopyFormats Clone() => new() { Crm = Crm, Kayako = Kayako, ExcelColumns = ExcelColumns.ToList() };
}
