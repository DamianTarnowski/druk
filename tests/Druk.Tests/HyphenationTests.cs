using static Druk.Tests.Printing;

namespace Druk.Tests;

/// <summary>Words divided at the ends of lines.</summary>
public class HyphenationTests
{
    /// <summary>The example of Liang's own work, with the patterns that matter for one word.</summary>
    [Fact]
    public void Patterns_work_as_their_author_says() =>
        Assert.Equal("hy-phen-ation", Hyphenation.Load("hy3ph he2n hena4 hen5at 1na n2at 1tio 2io").Divide("hyphenation").Replace('\u00AD', '-'));

    [Theory]
    [InlineData("pl", "konstantynopolitańczykowianeczka", "kon-stan-ty-no-po-li-tań-czy-ko-wia-necz-ka")]
    [InlineData("pl", "Wszystkiego", "Wszyst-kie-go")]
    [InlineData("pl", "ŻÓŁTODZIÓB", "ŻÓŁ-TO-DZIÓB")]
    [InlineData("en-US", "hyphenation", "hy-phen-ation")]
    [InlineData("en-US", "table", "ta-ble")]
    [InlineData("de", "Donaudampfschifffahrtsgesellschaft", "Do-nau-dampf-schiff-fahrts-ge-sell-schaft")]
    [InlineData("uk", "бібліотека", "бі-бліо-те-ка")]
    [InlineData("pl", "jak", "jak")]
    [InlineData("fr", "aujourd’hui", "au-jour-d’hui")]
    [InlineData("uk", "об'єднання", "об'-єд-на-н-ня")]
    public void Words_are_divided_where_their_language_divides_them(string language, string word, string expected) =>
        Assert.Equal(expected, Hyphenations.For(language)!.Divide(word).Replace('\u00AD', '-'));

    [Fact]
    public void Every_language_is_there()
    {
        foreach (var language in new[] { "de", "en", "en-GB", "en-US", "es", "fr", "it", "lt", "nl", "pl", "pt", "sk", "uk" }) Assert.Contains("\u00AD", Hyphenations.For(language)!.Divide("administratoriumadministratorium") + Hyphenations.For(language)!.Divide("адміністративнонезалежний"));
        Assert.Null(Hyphenations.For("xx"));
        Assert.Null(Hyphenations.For(null));
        Assert.Same(Hyphenations.Polish, Hyphenations.For("pl_PL"));
    }

    [Theory]
    [InlineData("12")]
    [InlineData("a1234b")]
    [InlineData("a12b")]
    public void What_is_no_pattern_is_not_read(string pattern) => Assert.Throws<FormatException>(() => Hyphenation.Load(pattern));

    [Fact]
    public void Patterns_and_words_of_any_kind_do_no_harm()
    {
        var random = new Random(3);
        string Any(int most, string from) => string.Concat(Enumerable.Range(0, random.Next(most)).Select(_ => from[random.Next(from.Length)]));
        for (var i = 0; i < 300; i++)
        {
            Hyphenation rules;
            try
            {
                rules = Hyphenation.Load(string.Join(' ', Enumerable.Range(0, 40).Select(_ => Any(9, "ab.12"))), Any(20, "ab- "), random.Next(1, 4), random.Next(1, 4));
            }
            catch (FormatException)
            {
                continue;
            }
            foreach (var word in new[] { "", "a", Any(120, "ab"), Any(90, "ab\u0301\uD800") }) Assert.Equal(word, rules.Divide(word).Replace("\u00AD", ""));
        }
        Assert.Equal("", Hyphenation.Load("").Divide(""));
    }

    [Fact]
    public void Exceptions_keep_as_many_letters_together_as_the_patterns()
    {
        Assert.Equal("ab-cde", Hyphenation.Load("", "a-b-c-de", 2, 3).Divide("abcde").Replace('\u00AD', '-'));
        Assert.Equal("table", Hyphenation.Load("", "ta-ble", 1, int.MaxValue).Divide("table"));
        Assert.Equal("ta-ble", Hyphenation.Load("Ta1b").Divide("table").Replace('\u00AD', '-'));
        Assert.Equal("\U00010437", Hyphenation.Load("\uD8011\uDC37", "", 1, 1).Divide("\U00010437"));
    }

    private static readonly TextStyle Polish = new() { Hyphenation = Hyphenations.Polish };

    [Fact]
    public void Lines_end_inside_words_only_where_that_helps()
    {
        const string text = "Przedsiębiorstwo zobowiązuje się do niezwłocznego powiadomienia zamawiającego o wszystkich okolicznościach uniemożliwiających dotrzymanie uzgodnionego harmonogramu.";
        List<string> Lines(TextStyle? style, double width, Align align = Align.Left) => (Document(new Paragraph(text) { Align = align, Style = style }) with { Page = Small(60) with { Width = width } }).Read().Lines(1);
        foreach (var align in new[] { Align.Left, Align.Justify })
        {
            var (without, with) = (Lines(null, 150, align), Lines(Polish, 150, align));
            Assert.True(with.Count < without.Count);
            Assert.Contains(with, line => line.EndsWith('-'));
            Assert.Equal(text.Replace(" ", ""), string.Concat(with.Select(line => line.EndsWith('-') ? line[..^1] : line)).Replace(" ", ""));
            if (align == Align.Left) for (var i = 2; i < with.Count; i++) Assert.False(with[i].EndsWith('-') && with[i - 1].EndsWith('-') && with[i - 2].EndsWith('-'));
        }
        // With room for all there is no reason to.
        Assert.DoesNotContain(Lines(Polish, 560), line => line.EndsWith('-'));
    }

    [Fact]
    public void Some_words_stay_whole()
    {
        foreach (var whole in new Inline[] { new Text("Konstantynopolitańczykowianeczka", new() { Unbroken = true }), "https://przyklad.example/konstantynopolitańczyk", "konstantynopolitańczyk1", "konstantynopo\u00ADlitańczyk" })
        {
            var lines = (Document(new Paragraph("Oto ona i on: ", whole) { Style = Polish }) with { Page = Small(20) with { Width = 190 } }).Read().Lines(1);
            Assert.DoesNotContain(lines, line => line.EndsWith('-') && !line.EndsWith("konstantynopo-", StringComparison.Ordinal));
        }
        // A word of two colours is one word.
        var file = (Document(new Paragraph("Konstantyno", new Text("politańczyk", TextStyle.Strong)) { Style = Polish }) with { Page = Small(20) with { Width = 90 } }).Read();
        Assert.Equal(["Konstantyno-", "politańczyk"], file.Lines(1));
    }

    [Fact]
    public void Words_divided_by_rules_are_read_and_found_whole()
    {
        var document = Document(new Paragraph("Konstantynopolitańczyk") { Style = Polish }) with { Page = Small(20) with { Width = 90 }, Title = "T", Language = "pl" };
        Assert.Equal("Document(P'Konstantynopolitańczyk')", new PrintedFile(document.Print(new() { Accessible = true }).Bytes).Structure().ToString().Replace("\u00AD", ""));
    }

    [Fact]
    public void Words_of_another_language_say_so()
    {
        var document = Document(new Paragraph("To jest ", new Text("just in time, all of it", new() { Language = "en-GB" }), " i koniec."), new Paragraph(new Link("https://example.com", new Text("Here", new() { Language = "en" }))), new Paragraph(new Text("tu", new() { Language = "PL" })))
            with { Title = "T", Language = "pl", Page = Small(20) with { Width = 100 } };
        var tree = new PrintedFile(document.Print(new() { Accessible = true }).Bytes).Structure();
        Assert.Equal("Document(P('To jest ' Span'just in time, all of it ' 'i koniec.') P(Link(Span'Here')) P'tu')", tree.ToString());
        Assert.Contains("/Lang (en-GB)", tree.All.First(element => element.Kind == "Span").Dictionary);
        Assert.Equal((document with { Body = [.. document.Body] }).Print().Bytes, document.Print().Bytes);
        Assert.Equal("Body[0]", Assert.IsType<PdfResult.Rejected>((document with { Body = [new Paragraph(new Text("a", new() { Language = "?" }))] }).ToPdf(new() { Accessible = true })).Where);
    }
}
