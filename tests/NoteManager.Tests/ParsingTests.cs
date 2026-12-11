using NoteManager.Core.Parsing;
using NoteManager.Core.Shortcuts;
using NoteManager.Core.Text;

namespace NoteManager.Tests;

public class ParsingTests
{
    [Fact]
    public void Parses_spec_example()
    {
        var r = PasteParser.Parse("INC000012345692 petar.petrovic 4.12.2026 13:44:57 TEREN ZAVRŠEN [TEREN]: Zamenjen kabli");
        Assert.Equal("INC000012345692", r.Inc);
        Assert.Equal("petar.petrovic", r.User);
    }

    [Fact]
    public void Extracts_kayako_note_without_date_and_time()
    {
        var r = PasteParser.Parse("INC000012345692 petar.petrovic 4.12.2026 13:44:57 TEREN ZAVRŠEN [TEREN]: Zamenjen kabli");
        Assert.Equal("TEREN ZAVRŠEN [TEREN]: Zamenjen kabli", r.Note);
    }

    [Theory]
    [InlineData("INC000012345692\tpetar.petrovic\t4.12.2026\t13:44:57\tTEREN ZAVRŠEN [TEREN]: Zamenjen kabli", "TEREN ZAVRŠEN [TEREN]: Zamenjen kabli")]
    [InlineData("INC000012345692 petar.petrovic - Korisnik pozvan, ne javlja se.", "Korisnik pozvan, ne javlja se.")]
    [InlineData("petar.petrovic INC000012345692 Zamenjen kabl", "Zamenjen kabl")]
    [InlineData("INC000012345692\r\npetar.petrovic\r\n4.12.2026 13:44:57\r\nprvi red\r\ndrugi red", "prvi red\r\ndrugi red")]
    public void Note_formats(string text, string note) => Assert.Equal(note, PasteParser.Parse(text).Note);

    [Theory]
    [InlineData("INC000012345692 petar.petrovic 4.12.2026 13:44:57")]
    [InlineData("Korisnik: petar.petrovic, tiket INC000012345692.")]
    [InlineData("Zali se da ne radi internet")]
    public void No_note_when_missing_or_text_does_not_start_with_header(string text) => Assert.Null(PasteParser.Parse(text).Note);

    [Theory]
    [InlineData("INC000012345692\tpetar.petrovic\t4.12.2026\t13:44:57")]
    [InlineData("INC000012345692\r\npetar.petrovic\r\n4.12.2026 13:44:57\r\nTEREN ZAVRŠEN")]
    [InlineData("   inc000012345692    petar.petrovic   ")]
    [InlineData("Korisnik: petar.petrovic, tiket INC000012345692.")]
    public void Supports_spaces_tabs_newlines(string text)
    {
        var r = PasteParser.Parse(text);
        Assert.Equal("INC000012345692", r.Inc);
        Assert.Equal("petar.petrovic", r.User);
    }

    [Fact]
    public void Date_is_never_user()
    {
        var r = PasteParser.Parse("INC000012345692 4.12.2026 13:44:57 ZAVRŠEN");
        Assert.Null(r.User);
        Assert.DoesNotContain("4.12.2026", r.UserCandidates);
    }

    [Fact]
    public void Multiple_incs_are_offered()
    {
        var r = PasteParser.Parse("INC000000000001 a.b INC000000000002");
        Assert.True(r.IncAmbiguous);
        Assert.Null(r.Inc);
        Assert.Equal(2, r.IncCandidates.Count);
    }

    [Fact]
    public void Same_inc_twice_is_not_ambiguous()
    {
        var r = PasteParser.Parse("INC000000000001 a.b INC000000000001");
        Assert.Equal("INC000000000001", r.Inc);
    }

    [Fact]
    public void Ambiguous_user_left_for_manual()
    {
        var r = PasteParser.Parse("INC000012345692 petar.petrovic pera.peric");
        Assert.True(r.UserAmbiguous);
        Assert.Null(r.User);
    }

    [Fact]
    public void Bare_twelve_digits_offered()
    {
        var r = PasteParser.Parse("000012345692 petar.petrovic");
        Assert.Empty(r.IncCandidates);
        Assert.Equal(new[] { "000012345692" }, r.BareNumberCandidates);
    }

    [Fact]
    public void Lowercase_word_after_inc_is_weak_user_but_capitalized_sentence_is_not()
    {
        Assert.Equal("jelena", PasteParser.Parse("INC000012345692 jelena 4.12.2026").User);
        Assert.Null(PasteParser.Parse("INC000012345692 Zali se da ne radi").User);
    }

    [Fact]
    public void Empty_text()
    {
        Assert.True(PasteParser.Parse("  ").NothingFound);
    }

    [Theory]
    [InlineData("INC000012345692", IncStatus.Valid, "INC000012345692")]
    [InlineData("  inc000012345692 ", IncStatus.Valid, "INC000012345692")]
    [InlineData("Inc000012345692", IncStatus.Valid, "INC000012345692")]
    [InlineData("000012345692", IncStatus.MissingPrefix, "000012345692")]
    [InlineData("INC00001234569", IncStatus.WrongLength, "INC00001234569")]
    [InlineData("INC0000123456X2", IncStatus.InvalidChars, "INC0000123456X2")]
    [InlineData("", IncStatus.Empty, "")]
    public void Inc_validation(string input, IncStatus status, string normalized)
    {
        var c = IncValidator.Check(input);
        Assert.Equal(status, c.Status);
        Assert.Equal(normalized, c.Normalized);
    }

    [Fact]
    public void Duplicate_key_ignores_empty_and_normalizes()
    {
        Assert.Null(IncValidator.DuplicateKey("  "));
        Assert.Equal(IncValidator.DuplicateKey(" inc000012345692"), IncValidator.DuplicateKey("INC000012345692"));
        Assert.Equal("INC000012345692", IncValidator.DuplicateKey("000012345692"));
    }

    [Fact]
    public void Whitespace_single_line()
    {
        Assert.Equal("petar.petrovic", WhitespaceCleaner.CleanSingleLine("  petar.petrovic \t "));
        Assert.Equal("a b", WhitespaceCleaner.CleanSingleLine("a  \t b"));
    }

    [Fact]
    public void Whitespace_multiline_keeps_line_breaks()
    {
        Assert.Equal("prvi red\n\ndrugi red", WhitespaceCleaner.CleanMultiLine("  prvi   red  \n\n drugi \t red \n\n"));
        Assert.Equal("a\nb", WhitespaceCleaner.CleanMultiLine("a\r\nb"));
    }

    private static readonly List<TextReplacement> Reps = new()
    {
        new() { Abbreviation = "knd", Text = "Korisnik pozvan, ne javlja se." },
        new() { Abbreviation = "tz", Text = "TEREN ZAVRŠEN [TEREN]:" },
        new() { Abbreviation = "loop", Text = "loop loop" },
        new() { Abbreviation = "off", Text = "X", Enabled = false },
    };

    [Fact]
    public void Expands_after_space_whole_word()
    {
        var r = TextExpander.TryExpand("Status: knd ", 12, Reps);
        Assert.NotNull(r);
        Assert.Equal("Status: Korisnik pozvan, ne javlja se. ", r!.Text);
        Assert.Equal(r.Text.Length, r.CaretIndex);
    }

    [Fact]
    public void Does_not_expand_part_of_word_or_disabled()
    {
        Assert.Null(TextExpander.TryExpand("aknd ", 5, Reps));
        Assert.Null(TextExpander.TryExpand("off ", 4, Reps));
        Assert.Null(TextExpander.TryExpand("knd", 3, Reps));
    }

    [Fact]
    public void Expansion_does_not_loop()
    {
        var r = TextExpander.TryExpand("loop ", 5, Reps)!;
        Assert.Equal("loop loop ", r.Text);
        // posle zamene sledeći poziv za istu poziciju vidi reč "loop" kao rezultat, ali UI poziva
        // expander samo kada korisnik otkuca razmak; zamenjeni tekst se ne obrađuje ponovo.
    }

    [Fact]
    public void Duplicate_abbreviations_detected()
    {
        var list = new List<TextReplacement> { new() { Abbreviation = "ur" }, new() { Abbreviation = "UR" } };
        Assert.Single(TextExpander.DuplicateAbbreviations(list));
    }

    [Fact]
    public void Shortcut_parse_and_conflicts()
    {
        Assert.True(KeyChord.TryParse("ctrl+shift+1", out var c));
        Assert.Equal("Ctrl+Shift+1", c.ToString());
        Assert.NotNull(ShortcutConflicts.CheckReserved(new KeyChord(KeyMods.Alt, "F4"), false));
        Assert.NotNull(ShortcutConflicts.CheckReserved(new KeyChord(KeyMods.Ctrl, "C"), false));
        Assert.NotNull(ShortcutConflicts.CheckReserved(new KeyChord(KeyMods.Win, "D"), true));
        Assert.Null(ShortcutConflicts.CheckReserved(new KeyChord(KeyMods.Ctrl | KeyMods.Shift, "1"), false));
        var dups = ShortcutConflicts.FindDuplicates(new Dictionary<string, string> { ["A"] = "Ctrl+T", ["B"] = "ctrl+t", ["C"] = "" });
        Assert.Single(dups);
    }
}
