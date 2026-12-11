using NoteManager.Core.Formatting;
using NoteManager.Core.Models;

namespace NoteManager.Tests;

public class FormatTests
{
    private static NoteFields Sample() => new()
    {
        User = "petar.petrovic",
        Inc = "INC000012345692",
        Category = "NET",
        Status = "Resen",
        Called = "",
        Problem = "Zali se da ne radi internet",
        KayakoNote = "TEREN ZAVRŠEN [TEREN]: Zamenjen kabli",
        PortalNote = "",
    };

    [Fact]
    public void Crm_default_matches_spec()
    {
        var f = new CopyFormats();
        Assert.Equal("INC000012345692 petar.petrovic TEREN ZAVRŠEN [TEREN]: Zamenjen kabli", f.Render(CopyKind.Crm, Sample()));
    }

    [Fact]
    public void Kayako_default_has_blank_lines()
    {
        var f = new CopyFormats();
        var expected = "petar.petrovic\n\nZali se da ne radi internet\n\nTEREN ZAVRŠEN [TEREN]: Zamenjen kabli";
        Assert.Equal(expected, f.Render(CopyKind.Kayako, Sample()));
        Assert.Equal(expected.Replace("\n", "\r\n"), FormatEngine.ToClipboardText(f.Render(CopyKind.Kayako, Sample())));
    }

    [Fact]
    public void Excel_has_exactly_seven_columns_with_empty_C_and_G()
    {
        var f = new CopyFormats();
        var row = f.Render(CopyKind.Excel, Sample());
        var cols = row.Split('\t');
        Assert.Equal(7, cols.Length);
        Assert.Equal(new[] { "NET", "Resen", "", "INC000012345692", "petar.petrovic", "TEREN ZAVRŠEN [TEREN]: Zamenjen kabli", "" }, cols);
        Assert.DoesNotContain("\n", row);
        Assert.DoesNotContain("/", row.Replace("[TEREN]", ""));
    }

    [Fact]
    public void Excel_empty_entry_still_has_seven_columns()
    {
        var row = new CopyFormats().Render(CopyKind.Excel, new NoteFields());
        Assert.Equal(6, row.Count(c => c == '\t'));
    }

    [Fact]
    public void Excel_multiline_and_tabs_become_spaces_original_untouched()
    {
        var s = Sample();
        s.KayakoNote = "red1\r\nred2\tkraj";
        s.PortalNote = "a\nb";
        var cols = new CopyFormats().Render(CopyKind.Excel, s).Split('\t');
        Assert.Equal(7, cols.Length);
        Assert.Equal("red1 red2 kraj", cols[5]);
        Assert.Equal("a b", cols[6]);
        Assert.Equal("red1\r\nred2\tkraj", s.KayakoNote);
    }

    [Theory]
    [InlineData("=1+1", " =1+1")]
    [InlineData("+381", " +381")]
    [InlineData("-zamenjen", " -zamenjen")]
    [InlineData("@SUM(A1)", " @SUM(A1)")]
    [InlineData("=HYPERLINK(\"x\")", " =HYPERLINK(\"x\")")]
    [InlineData("\"citat", " \"citat")]
    [InlineData("obican tekst", "obican tekst")]
    public void Excel_formula_injection_is_neutralized(string input, string expected)
    {
        Assert.Equal(expected, FormatEngine.SanitizeTsvCell(input));
    }

    [Fact]
    public void Excel_html_marks_risky_cells_as_text_and_encodes()
    {
        var s = Sample();
        s.KayakoNote = "=1+1 <b>";
        var html = new CopyFormats().ExcelHtml(s);
        Assert.Equal(7, System.Text.RegularExpressions.Regex.Matches(html, "<td").Count);
        Assert.Contains("<td style=\"mso-number-format:\\@\">=1+1 &lt;b&gt;</td>", html);
        Assert.Contains("<td>NET</td>", html);
    }

    /// <summary>Pravi uzorke za tools/excel-paste-test.ps1 (stvarno lepljenje u Excel).</summary>
    [Fact]
    public void Write_excel_paste_samples()
    {
        var f = new CopyFormats();
        var samples = new List<NoteFields>
        {
            Sample(),
            new() { Category = "TP", Status = "Pozvati", Called = "Da", Inc = "INC000000000001", User = "pera.peric", KayakoNote = "=1+1", PortalNote = "-zamenjen kabl" },
            new() { Category = "HD", KayakoNote = "+381 64 123", PortalNote = "@SUM(A1)" },
            new() { Category = "NET+IPTV", Status = "Izdat teren", Called = "Da", Inc = "INC000000000002", User = "mika.m", KayakoNote = "red1\r\nred2\tkraj", PortalNote = "=HYPERLINK(\"http://x\")" },
            new() { Category = "NET", User = "a.b", KayakoNote = "\"navodnik na početku", PortalNote = "ŠĐČĆŽ šđčćž" },
        };
        var data = samples.Select(s => new
        {
            text = FormatEngine.ToClipboardText(f.Render(CopyKind.Excel, s)),
            html = FormatEngine.BuildCfHtml(f.ExcelHtml(s)),
            expected = new[] { s.Category, s.Status, s.Called, s.Inc, s.User, FormatEngine.CleanCell(s.KayakoNote), FormatEngine.CleanCell(s.PortalNote) },
        });
        var path = Path.Combine(Path.GetTempPath(), "nm-excel-samples.json");
        File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(data), new System.Text.UTF8Encoding(false));
        Assert.True(File.Exists(path));
    }

    [Fact]
    public void No_date_or_time_is_added()
    {
        var f = new CopyFormats();
        foreach (var k in CopyKindNames.All)
        {
            var o = f.Render(k, Sample());
            Assert.DoesNotMatch(@"\d{1,2}\.\d{1,2}\.\d{4}", o);
            Assert.DoesNotMatch(@"\d{1,2}:\d{2}", o);
        }
    }

    [Fact]
    public void Template_does_not_execute_and_keeps_unknown_literal()
    {
        var o = FormatEngine.Render("{user} {{literal}} {unknown} {inc}", Sample().ToVariables());
        Assert.Equal("petar.petrovic {literal} {unknown} INC000012345692", o);
        Assert.Equal(new[] { "unknown" }, FormatEngine.UnknownVariables("{user} {unknown}"));
    }

    [Fact]
    public void Values_containing_braces_are_not_reinterpreted()
    {
        var s = Sample();
        s.User = "{inc}";
        Assert.StartsWith("INC000012345692 {inc} ", new CopyFormats().Render(CopyKind.Crm, s));
    }

    [Fact]
    public void Custom_excel_columns_order()
    {
        var f = new CopyFormats { ExcelColumns = new() { "{user}", "fiksno", "{inc}" } };
        Assert.Equal("petar.petrovic\tfiksno\tINC000012345692", f.Render(CopyKind.Excel, Sample()));
    }
}
