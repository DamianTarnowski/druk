using System.Diagnostics;
using System.Text;
using Druk.Layout;
using Druk.Pdf;
using Druk.Vector;
using static Druk.Tests.Printing;

namespace Druk.Tests;

/// <summary>SVG files that say something wrong, too much, or something Druk does not draw. How the others look is compared in eng/judge.py.</summary>
public class SvgTests
{
    private static string? Problem(string inside, ICollection<string>? leftOut = null, string root = "viewBox='0 0 100 100'") => Problem(Encoding.UTF8.GetBytes($"<svg xmlns='http://www.w3.org/2000/svg' xmlns:xlink='http://www.w3.org/1999/xlink' {root}>{inside}</svg>"), leftOut);

    private static string? Problem(byte[] file, ICollection<string>? leftOut = null)
    {
        if (!Drawing.TryLoadSvg(file, out var drawing, out var problem, leftOut)) return problem;
        Document(drawing).Print();
        return null;
    }

    [Theory]
    [InlineData("<text x='5' y='50'><textPath id='name' href='#a'>a</textPath></text>", "<textPath id=\"name\">")]
    [InlineData("<text x='5' y='50' rotate='10'>a</text>", "<text>: rotate")]
    [InlineData("<text x='5' y='50' fill='none' stroke='red'>a</text>", "<text>: stroke without a fill")]
    [InlineData("<text x='5' y='50' fill-opacity='0' stroke='red'>a</text>", "<text>: stroke without a fill")]
    [InlineData("<text x='5' y='50' stroke='red' stroke-dasharray='1'>a</text>", "<text>: stroke with dashes")]
    [InlineData("<text x='5' y='50'>a<tspan systemLanguage='pl'>b</tspan></text>", "<tspan>: systemLanguage")]
    [InlineData("<text x='5' y='50' text-decoration='underline'>a<tspan fill='red'>b</tspan></text>", "<tspan>: text-decoration of another colour")]
    [InlineData("<text x='5' y='50' text-decoration='underline'>a<tspan fill='red' text-decoration='line-through'>b</tspan></text>", "<tspan>: text-decoration of another colour")]
    [InlineData("<text x='5' y='50' fill='currentColor' text-decoration='underline'>a<tspan color='red'>b</tspan></text>", "<tspan>: text-decoration of another colour")]
    [InlineData("<linearGradient id='g'><stop/></linearGradient><text id='a' x='5' y='50'>b<tspan fill='url(#g)'>a</tspan></text>", "<tspan>: fill g")]
    [InlineData("<g style='writing-mode:tb;word-spacing:3px'><text x='5' y='50' style='word-spacing:0'>a</text></g>", "<text>: writing-mode")]
    [InlineData("<text x='5' y='50' textLength='30'>a<tspan dy='3'>b</tspan></text>", "<text>: textLength")]
    [InlineData("<image href='https://example.com/a.png' width='5' height='5'/>", "<image>")]
    [InlineData("<g filter='url(#f)'><rect width='5' height='5'/></g>", "<g>: filter")]
    [InlineData("<rect width='5' height='5' style='mask:url(#m)'/>", "<rect>: mask")]
    [InlineData("<style>rect{mix-blend-mode:multiply}</style><rect width='5' height='5'/>", "<rect>: mix-blend-mode")]
    [InlineData("<pattern id='p'/><rect width='5' height='5' fill='url(#p)'/>", "<rect> with a <pattern id=\"p\">")]
    [InlineData("<rect width='5' height='5'><animate attributeName='x'/></rect>", "<animate>")]
    [InlineData("<script>alert(1)</script>", "<script>")]
    [InlineData("<rect width='5' height='5' onclick='a()'/>", "<rect>: onclick")]
    [InlineData("<foreignObject/>", "<foreignObject>")]
    [InlineData("<style>g > rect{fill:red}</style><rect width='5' height='5'/>", "the selector \"g > rect\" in a style sheet")]
    [InlineData("<style>@import url(a.css);</style>", "@import url(a.css)")]
    [InlineData("<linearGradient id='g' spreadMethod='reflect'><stop/><stop offset='1'/></linearGradient><rect width='5' height='5' fill='url(#g)'/>", "<linearGradient id=\"g\">: spreadMethod reflect")]
    public void What_is_not_drawn_is_refused_or_told(string inside, string what)
    {
        Assert.Equal($"The SVG file has {what}, which Druk does not draw.", Problem(inside));
        var leftOut = new List<string>();
        Assert.Null(Problem(inside, leftOut));
        Assert.Equal([what], leftOut);
    }

    [Theory]
    [InlineData("<rect width='5x' height='5'/>", "5x")]
    [InlineData("<rect width='5' height='-5'/>", "less than nothing")]
    [InlineData("<path d='M0 0 L5'/>", "cannot be read")]
    [InlineData("<rect width='5' height='5' fill='redd'/>", "redd")]
    [InlineData("<rect width='5' height='5' fill='url(#no)'/>", "not there")]
    [InlineData("<rect width='5' height='5' transform='rotate(5'/>", "rotate(5")]
    [InlineData("<use href='#no'/>", "leads nowhere")]
    [InlineData("<use href='https://example.com/a.svg#b'/>", "leads nowhere")]
    [InlineData("<g id='a'><use href='#a'/></g>", "circle")]
    [InlineData("<g id='a'><use href='#b'/></g><g id='b'><use xlink:href='#a'/></g>", "circle")]
    [InlineData("<clipPath id='c' clip-path='url(#c)'><rect width='5' height='5'/></clipPath><rect width='5' height='5' clip-path='url(#c)'/>", "not there")]
    [InlineData("<linearGradient id='a' href='#b'/><linearGradient id='b' href='#a'/><rect width='5' height='5' fill='url(#a)'/>", "no gradient for it")]
    public void A_mistake_is_refused_or_told(string inside, string what)
    {
        Assert.Contains(what, Problem(inside)!, StringComparison.Ordinal);
        var leftOut = new List<string>();
        Assert.Null(Problem(inside, leftOut));
        Assert.Contains(leftOut, one => one.Contains(what, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("<g style='display: NONE'><rect width='5' height='5'/></g><rect width='10PX' height='10' style='fill-rule:EvenOdd'/>", "<rect width='10' height='10' fill-rule='evenodd'/>")]
    [InlineData("<g opacity='0.5'><g opacity='inherit'><path d='M0 0H9V9z' stroke='red'/></g></g>", "<g opacity='0.5'><g opacity='0.5'><path d='M0 0H9V9z' stroke='red'/></g></g>")]
    [InlineData("<linearGradient id='g'><stop stop-color='red'/><stop offset='50% ' stop-color='blue'/></linearGradient><rect width='9' height='9' fill='url(#g)'/>", "<linearGradient id='g'><stop stop-color='red'/><stop offset='.5' stop-color='blue'/></linearGradient><rect width='9' height='9' fill='url(#g)'/>")]
    [InlineData("<linearGradient id='b' gradientTransform='rotate(45)'><stop/><stop offset='1' stop-color='red'/></linearGradient><linearGradient id='g' href='#b' gradientTransform='none'/><rect width='9' height='9' fill='url(#g)'/>", "<linearGradient id='g' gradientTransform='rotate(45)'><stop/><stop offset='1' stop-color='red'/></linearGradient><rect width='9' height='9' fill='url(#g)'/>")]
    [InlineData("<style>#a#a{fill:red} #a{fill:blue} #a#b{fill:green}</style><rect id='a' width='9' height='9'/>", "<rect width='9' height='9' fill='red'/>")]
    [InlineData("<clipPath id='c' clipPathUnits='objectBoundingBox'><rect width='.5' height='.5'/></clipPath><g clip-path='url(#c)'><g transform='rotate(45)'><g transform='rotate(-45)'><rect width='40' height='40'/></g></g></g>", "<clipPath id='c'><rect width='20' height='20'/></clipPath><g clip-path='url(#c)'><g transform='rotate(45)'><g transform='rotate(-45)'><rect width='40' height='40'/></g></g></g>")]
    [InlineData("<g color='red'><linearGradient id='g'><stop stop-color='currentColor'/><stop offset='1' stop-color='currentColor' color='blue'/></linearGradient></g><rect width='9' height='9' fill='url(#g)'/>", "<linearGradient id='g'><stop stop-color='red'/><stop offset='1' stop-color='blue'/></linearGradient><rect width='9' height='9' fill='url(#g)'/>")]
    public void The_same_picture_can_be_written_in_two_ways(string one, string other)
    {
        Assert.Equal(Drawn(other), Drawn(one));

        static string Drawn(string inside) => Encoding.Latin1.GetString(Document(Drawing.LoadSvg(Encoding.UTF8.GetBytes($"<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 100 100'>{inside}</svg>"))).Print().Bytes);
    }

    [Theory]
    [InlineData("<linearGradient id='g' gradientTransform='translate(9e6) translate(9e6)'><stop/><stop offset='1' stop-color='red'/></linearGradient><rect width='9' height='9' fill='url(#g)'/>")]
    [InlineData("<g transform='scale(.0001)'><g transform='scale(.0001)' opacity='.5'><path d='M0 0H9V9z' stroke='red'/></g></g>")]
    [InlineData("<g transform='scale(1000 .001)'><g transform='scale(1000 .001)'><g transform='scale(1000 .001)'><path d='M0 0H9V9z' stroke='red'/></g></g></g>")]
    public void Transforms_that_go_too_far_are_refused_where_they_stand(string inside)
    {
        var drawing = Drawing.LoadSvg(Encoding.UTF8.GetBytes($"<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 100 100'>{inside}</svg>"));
        var refused = Assert.IsType<PdfResult.Rejected>(Document(drawing).ToPdf());
        Assert.StartsWith("Body[0].Shapes[0]", refused.Where);
    }

    [Fact]
    public void What_cannot_be_an_svg_file_is_refused_whatever_is_left_out()
    {
        foreach (var file in new[] { "", "a", "<svg", "<html/>", "<svg xmlns='http://www.w3.org/2000/svg'/>", "<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 1e9 1'/>", "<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 9 9'><g></svg>", "\x1F\x8B" })
            Assert.NotNull(Problem(Encoding.Latin1.GetBytes(file), []));
        Assert.Throws<InvalidDataException>(() => Drawing.LoadSvg("a"u8));
    }

    [Fact]
    public void Nothing_is_fetched_and_nothing_grows_out_of_a_document_type()
    {
        Assert.Null(Problem("<!DOCTYPE svg PUBLIC \"-//W3C//DTD SVG 1.1//EN\" \"http://localhost:1/svg11.dtd\"><svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 9 9'/>"u8.ToArray()));
        Assert.Contains("not well-formed", Problem("<!DOCTYPE svg [<!ENTITY a \"aaaa\"><!ENTITY b \"&a;&a;&a;\"><!ENTITY f SYSTEM \"file:///etc/passwd\">]><svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 9 9'><title>&b;&f;</title></svg>"u8.ToArray())!, StringComparison.Ordinal);
    }

    [Fact]
    public void Little_files_that_stand_for_very_much_are_refused_quickly()
    {
        var clock = Stopwatch.StartNew();
        var twice = new StringBuilder("<g id='a0'><path d='M0 0L5 5L5 0'/></g>");
        for (var i = 1; i < 60; i++) twice.Append($"<g id='a{i}'><use href='#a{i - 1}'/><use href='#a{i - 1}'/></g>");
        Assert.NotNull(Problem(twice.ToString()));
        Assert.NotNull(Problem(string.Concat(Enumerable.Repeat("<g>", 5000)) + string.Concat(Enumerable.Repeat("</g>", 5000))));
        Assert.NotNull(Problem(string.Concat(Enumerable.Repeat("<g/>", 100_001))));
        Assert.NotNull(Problem($"<path d='M0 0{string.Concat(Enumerable.Repeat("h1", 1_100_000))}'/>"));
        Assert.NotNull(Problem($"<path id='p' d='M0 0{string.Concat(Enumerable.Repeat("h1v1", 100_000))}'/>{string.Concat(Enumerable.Repeat("<use href='#p'/>", 1000))}"));
        // Clips cut to the size of groups in groups, each of which has to be measured.
        var clips = new StringBuilder("<clipPath id='c' clipPathUnits='objectBoundingBox'><rect width='1' height='1'/></clipPath>").Insert(0, string.Concat(Enumerable.Repeat("<g clip-path='url(#c)'>", 50)));
        for (var i = 0; i < 20_000; i++) clips.Append("<path d='M0 0L5 5L5 0'/>");
        Problem(clips.Append(string.Concat(Enumerable.Repeat("</g>", 50))).ToString());
        // Many rules for many elements.
        Assert.NotNull(Problem($"<style>{string.Concat(Enumerable.Repeat(".a{fill:red}", 20_000))}</style>{string.Concat(Enumerable.Repeat("<rect class='a' width='5' height='5'/>", 20_000))}"));
        // Many rules for nothing, and many colours that ask the elements around them.
        Assert.Contains("100,000 rules", Problem($"<style>{string.Concat(Enumerable.Repeat("a,", 3_000_000))}a{{fill:red}}</style>"));
        Assert.Contains("100,000 rules", Problem($"<style>{string.Concat(Enumerable.Repeat("a{}", 3_000_000))}</style>"));
        var deep = string.Concat(Enumerable.Range(0, 80).Select(i => $"<g color='red' fill='red' stroke='red' stroke-width='{i}' fill-opacity='1' stroke-opacity='1' stroke-linecap='round'>"));
        Problem($"{deep}<linearGradient id='g'>{string.Concat(Enumerable.Repeat("<stop stop-color='currentColor'/>", 1000))}</linearGradient>{string.Concat(Enumerable.Repeat("</g>", 80))}{string.Concat(Enumerable.Repeat("<rect width='5' height='5' fill='url(#g)'/>", 1000))}");
        Assert.True(clock.Elapsed < Patience(180), clock.Elapsed.ToString()); // Under two seconds on a free machine. The room is for a crowded one.
    }

    [Fact]
    public void Colours_are_read_in_every_way_they_are_written()
    {
        foreach (var (text, wanted) in new[] { ("red", (255, 0, 0, 1.0)), ("RebeccaPurple", (102, 51, 153, 1)), ("#1a2", (17, 170, 34, 1)), ("#1122ff80", (17, 34, 255, 128 / 255.0)), ("rgb(1,2,3)", (1, 2, 3, 1)), ("rgb(100% 0% 50% / 25%)", (255, 0, 128, 0.25)), ("rgba(300,-5,3,.5)", (255, 0, 3, 0.5)), ("hsl(120, 100%, 25%)", (0, 128, 0, 1)), ("transparent", (0, 0, 0, 0)) })
        {
            Assert.True(SvgColour.TryRead(text, out var colour), text);
            Assert.True((colour.Red, colour.Green, colour.Blue) == (wanted.Item1, wanted.Item2, wanted.Item3) && Math.Abs(colour.Opacity - wanted.Item4) < 0.003, $"{text}: {colour}");
        }
        foreach (var text in new[] { "", "#12", "#12g", "rgb(1,2)", "rgb(1,2,3", "rgb(a,b,c)", "redd", "hsl(1,2)" }) Assert.False(SvgColour.TryRead(text, out _), text);
    }

    private static IEnumerable<Shape> All(IEnumerable<Shape> shapes) => shapes.SelectMany(shape => shape is Shape.Group group ? All(group.Shapes) : [shape]);

    /// <summary>The room that all letters take up, on a canvas of 1 by 1.</summary>
    private static Bounds Room(string inside)
    {
        var drawing = Drawing.LoadSvg(Encoding.UTF8.GetBytes($"<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 100 100'>{inside}</svg>"));
        static Bounds Around(IEnumerable<Layer> layers, Transform to) => layers.Aggregate(Bounds.Nothing, (box, layer) => box.With(layer switch
        {
            Layer.Group group => Around(group.Layers, group.Transform.Then(to)),
            Layer.Ink ink => Outline.Around(ink.Steps, to),
            _ => Bounds.Nothing,
        }));
        var style = new TextStyle { Font = Fonts.Liberation.Sans, Size = 10, Bold = true, Italic = true, Colour = Colour.White, LineHeight = 1, LetterSpacing = 3, Underline = false, Strike = false, Rise = 5, Unbroken = false, Features = FontFeatures.None };
        var tracer = new Tracer(new Shaper(new() { Body = [], Font = Fonts.Liberation.Sans }, new Resources(), new(), new Effort(100, default), tagged: false), new Effort(100, default));
        return Around(tracer.Trace(drawing, style).Layers, Transform.Scale(1 / 75.0));
    }

    private static List<Shape.WordPart> Words(string inside)
    {
        var drawing = Drawing.LoadSvg(Encoding.UTF8.GetBytes($"<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 100 100'>{inside}</svg>"));
        return [.. All(drawing.Shapes).OfType<Shape.Words>().SelectMany(words => words.Parts)];
    }

    [Fact]
    public void Words_are_cut_where_their_look_or_place_changes()
    {
        Assert.Equal(["One two ", "three", " four"], Words("<text x='5' y='9'>\n  One \t two <tspan font-weight='700'>three</tspan>\n four <!-- a --></text>").Select(part => part.Text));
        Assert.Equal(["One two three"], Words("<text x='5' y='9'>One <tspan>two</tspan><!-- a --> <a href='#b'>three</a></text>").Select(part => part.Text));
        Assert.Equal([" a  b "], Words("<text xml:space='preserve'> a\n b </text>").Select(part => part.Text));
        Assert.Equal([" a  b "], Words("<text style='white-space:pre'> a\n b </text>").Select(part => part.Text));
        Assert.Equal([("a", 1.0, null), ("b", 2, null), ("c", 7, 8), ("de", null, 9.0)], Words("<text x='1 2,3'>ab<tspan x='7' y='8 9'>cde</tspan></text>").Select(part => (part.Text, part.X, part.Y)));
        Assert.Equal([("ab", 0.0, 0.0), ("c", 0, 12), ("d", 5, 0)], Words("<text font-size='10'>ab<tspan dy='1.2em' dx='0 .5em'>cd</tspan></text>").Select(part => (part.Text, part.Right, part.Down)));
        Assert.Empty(Words("<text x='5' y='9'> <title>Not seen</title> </text><text fill='none'>a</text><text font-size='0'>b</text><g display='none'><text>c</text></g>"));
        Assert.Equal([("a", false), ("b", true), ("c", false)], Words("<text>a<tspan visibility='hidden'>b</tspan>c</text>").Select(part => (part.Text, part.Hidden)));
    }

    [Fact]
    public void Words_have_the_look_of_the_file_and_the_font_of_the_document()
    {
        TextStyle Style(string attributes, string outside = "") => Words($"<g {outside}><text {attributes}>a</text></g>")[0].Style;
        Assert.Equal((16.0, false, false, Colour.Black, null), Style("") is var usual ? (usual.Size, usual.Bold, usual.Italic, usual.Colour, usual.Font) : default);
        Assert.Equal((20.0, true, true), Style("style='font: italic 600 20px/1.5 Georgia, serif'") is var all ? (all.Size, all.Bold, all.Italic) : default);
        Assert.Equal((12.0, 1.2, true, true), Style("font-size='1.2em' letter-spacing='.1em' text-decoration='underline'", "font-size='10' text-decoration='line-through'") is var some ? (Math.Round(some.Size!.Value, 9), Math.Round(some.LetterSpacing!.Value, 9), some.Underline, some.Strike) : default);
        Assert.Equal(new Colour(255, 0, 0) with { Opacity = 0.5 }, Style("fill='red' fill-opacity='.5'").Colour);
        Assert.Equal([Shape.WordLine.Middle, Shape.WordLine.Centre, Shape.WordLine.Foot], new[] { "dominant-baseline='middle'", "style='dominant-baseline:central'", "" }.Select(one => Words($"<text {one}>a</text>")[0].Line));
    }

    [Theory]
    [InlineData("<text x='50' y='50' text-anchor='middle'>Middle</text>", "Middle", 0.5)]
    [InlineData("<text x='99' y='50' text-anchor='end'>The end <tspan font-weight='bold'>of it</tspan></text>", "The end of it", 1)]
    [InlineData("<text x='1' y='50' textLength='98'>Spread</text>", "Spread", 0.5)]
    [InlineData("<text x='2' y='50'>Far too long for this one</text>", "Far too long for this one", 0.5)] // set smaller
    [InlineData("<text x='.2' y='.5' transform='scale(100)' font-size='.1'>Small</text>", "Small", 0.4)]
    [InlineData("<text x='50' y='50' text-anchor='middle' textLength='80'>AB</text>", "AB", 0.5)] // the room after the last letter does not count
    [InlineData("<text x='1' y='50'><tspan textLength='40'>AB</tspan><tspan font-weight='bold'>CD</tspan></text>", "ABCD", 0.32)]
    [InlineData("<text x='30' y='50' font-size='0'>.<tspan font-size='16'>After it</tspan></text>", "After it", 0.6)]
    [InlineData("<text x='30' y='90'><tspan font-size='0'>.</tspan><tspan y='50'>After it</tspan></text>", "After it", 0.6)]
    [InlineData("<text x='20' y='50' font-size='1000'><tspan font-size='.9'>.</tspan><tspan font-size='16'>Sizes</tspan></text>", ".Sizes", 0.4)]
    public void Words_stand_where_they_should(string inside, string said, double middle)
    {
        var all = Room(inside);
        Assert.True(all.Left >= 0 && all.Right <= 1.001, $"{all}");
        if (middle == 1) Assert.InRange(all.Right, 0.97, 1);
        else Assert.InRange((all.Left + all.Right) / 2, middle - 0.1, middle + 0.1);
        Assert.InRange(all.Bottom, 0.49, 0.56);
        Assert.Null(Problem(inside));
        Assert.Equal(said, string.Concat(Words(inside).Select(part => part.Text)));
    }

    [Theory]
    [InlineData("A<tspan fill='red'>V</tspan>A", "AVA")] // a colour does not part letters
    [InlineData("A<tspan dx='5' dy='0'>V</tspan>", "AV", 0.05)]
    [InlineData("AV\u200EA\u2068V", "AVAV")]
    public void Letters_of_one_font_stand_as_in_one_word(string inside, string whole, double more = 0)
    {
        var (one, other) = (Room($"<text x='5' y='50'>{inside}</text>"), Room($"<text x='5' y='50'>{whole}</text>"));
        Assert.Equal(other.Left, one.Left, 0.0001);
        Assert.Equal(other.Right + more, one.Right, 0.0001);
        Assert.NotEqual(Room($"<text x='5' y='50'>{whole[0]}<tspan font-weight='bold' visibility='hidden'>i</tspan>{whole[1..]}</text>").Right, one.Right, 0.0001);
    }

    [Theory]
    [InlineData("<g font-weight='800'><text y='9' font-weight='lighter'>a</text></g>", true)]
    [InlineData("<g font-weight='bold'><text y='9' font-weight='lighter'>a</text></g>", false)]
    [InlineData("<text y='9' font-weight='bolder'>a</text>", true)]
    [InlineData("<text y='9' font-weight='500'>a</text>", false)]
    public void Weights_are_counted_from_those_around(string inside, bool bold) => Assert.Equal(bold, Assert.Single(Words(inside)).Style.Bold);

    [Fact]
    public void Words_past_the_edge_are_left_out_or_refused()
    {
        Drawing One(string text) => Drawing.LoadSvg(Encoding.UTF8.GetBytes($"<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 100 100'><rect width='5' height='5'/>{text}</svg>"));
        Assert.IsType<PdfResult.Done>(Document(One("<text x='200' y='50'>Nobody sees this</text>")).ToPdf());
        var refused = Assert.IsType<PdfResult.Rejected>(Document(One("<text x='-20' y='50'>Half of it</text>")).ToPdf());
        Assert.Equal(DocumentRejection.TooLarge, refused.Reason);
        Assert.Contains("'Half of it'", refused.Message, StringComparison.Ordinal);
        Assert.IsType<PdfResult.Rejected>(Document(One("<text x='10' y='-10' font-size='30' dominant-baseline='text-before-edge'>From above</text>")).ToPdf());
        Assert.Contains("2000 times", Problem("<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 9 9'><text font-size='3000'>a<tspan font-size='1'>b</tspan></text></svg>"u8.ToArray()), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(40_000, "<tspan>a</tspan>")] // joined into one, over and over
    [InlineData(20_000, "<a><tspan/></a><!-- -->a")]
    public void Many_words_take_no_time(int times, string one)
    {
        var inside = new string('m', 800_000) + string.Concat(Enumerable.Repeat(one, times));
        var watch = Stopwatch.StartNew();
        Assert.Single(Words($"<text>{inside}</text>"));
        Assert.True(watch.Elapsed < Patience(4), $"{watch.Elapsed}");
    }

    /// <summary>What an element says is read once or counted, however many times it is drawn.</summary>
    [Fact]
    public void Long_values_used_many_times_take_no_time()
    {
        var spaces = new string(' ', 1_000_000);
        static byte[] Used(string element, int times) => Encoding.UTF8.GetBytes($"<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 9 9'><defs>{element}</defs>{string.Concat(Enumerable.Repeat("<use href='#a'/>", times))}</svg>");
        var watch = Stopwatch.StartNew();
        Assert.Equal(10_000, All(Drawing.LoadSvg(Used($"<polyline id='a' points='0 0{spaces}1 1'/>", 10_000)).Shapes).Count());
        foreach (var element in (string[])[$"<path id='a' d='M0 0h9v9' stroke='red' stroke-dasharray='1{spaces}2'/>", $"<line id='a' x2='{spaces}5' stroke='red'/>", $"<g id='a' transform='{spaces}scale(2)'><rect width='9' height='9'/></g>",
            $"<path id='a' d='M0 0h9v9' stroke='red' stroke-dasharray='{string.Concat(Enumerable.Repeat("1 ", 999))}'/>", $"<path id='a' d='M0 0h9v9' paint-order='stroke{spaces}fill'/>", $"<svg id='a' width='9' height='9' viewBox='0 0 9 9' preserveAspectRatio='xMidYMid{spaces}meet'><rect width='9' height='9'/></svg>"])
            Assert.Contains("too much work", Problem(Used(element, 10_000)), StringComparison.Ordinal);
        // An element with twenty thousand classes, and as many rules for those that have one more.
        var classes = $"<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 9 9'><style>{string.Concat(Enumerable.Repeat(".a.b{}", 50_000))}.a.c7{{fill:red}}</style><rect width='9' height='9' class='a {string.Join(' ', Enumerable.Range(0, 50_000).Select(i => $"c{i}"))}'/></svg>";
        Assert.Equal(new Paint.Solid(new(255, 0, 0)), Assert.IsType<Shape.Rectangle>(Assert.Single(All(Drawing.LoadSvg(Encoding.UTF8.GetBytes(classes)).Shapes))).Fill);
        Assert.True(watch.Elapsed < Patience(15), $"{watch.Elapsed}");
    }

    [Fact]
    public void Letters_may_have_a_line_around_them()
    {
        var parts = Words("<g stroke='white' stroke-width='4' paint-order='stroke'><text x='5' y='50'>a<tspan paint-order='normal' stroke-width='1'>b</tspan><tspan stroke='none'>c</tspan></text></g>");
        Assert.Equal([(4, true), (1, false), (null, false)], parts.Select(part => (part.Edge?.Width, part.EdgeUnder)));
    }

    [Fact]
    public void Lines_may_lie_under_the_inside()
    {
        static Shape.Figure[] Read(string order) => [.. All(Drawing.LoadSvg(Encoding.UTF8.GetBytes($"<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 9 9'><rect width='5' height='5' stroke='red' paint-order='{order}'/></svg>")).Shapes).Cast<Shape.Figure>()];
        foreach (var order in (string[])["stroke", "stroke fill", "markers stroke"]) Assert.Collection(Read(order), one => Assert.Null(one.Fill), one => Assert.Null(one.Stroke));
        foreach (var order in (string[])["normal", "fill", "fill stroke", "markers", "markers fill stroke"]) Assert.Single(Read(order));
    }

    [Fact]
    public void Spaces_are_counted_as_well()
    {
        var spaces = new string(' ', 600_000);
        foreach (var text in (string[])[$"<text id='t' x='{spaces}'>a</text>", $"<text id='t'>{spaces}</text>"])
            Assert.Contains("million", Problem(Encoding.UTF8.GetBytes($"<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 9 9'>{text}<use href='#t'/><use href='#t'/></svg>")), StringComparison.Ordinal);
    }

    [Fact]
    public void Damaged_files_are_drawn_or_refused()
    {
        const string File = """
            <?xml version="1.0"?><!-- a --><svg xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink" width="120" height="80" viewBox="-5 0 110 80" preserveAspectRatio="xMinYMax slice">
            <style>.a,#b{fill:url(#g);stroke:#123 !important}rect.c{opacity:.5;stroke-dasharray:3 2}</style>
            <defs><linearGradient id="g" gradientTransform="rotate(10)" x2="80%"><stop offset="10%" stop-color="red" stop-opacity=".5"/><stop offset="1" style="stop-color:hsl(20,50%,50%)"/></linearGradient>
            <radialGradient id="h" xlink:href="#g" gradientUnits="userSpaceOnUse" cx="50" cy="40" r="30" fx="60"/><clipPath id="k" clipPathUnits="objectBoundingBox"><circle cx=".5" cy=".5" r=".4"/></clipPath>
            <symbol id="s" viewBox="0 0 10 10"><path d="M0 0h10v10q-5-5-10 0zA3 4 20 1 0 5 5"/></symbol></defs>
            <g transform="translate(3,4) skewX(5) scale(1.1 0.9)" opacity=".7" clip-path="url(#k)"><rect class="a c" x="1mm" y="2" width="50%" height="30" rx="4"/><ellipse id="b" cx="60" cy="40" rx="20" ry="10"/></g>
            <use xlink:href="#s" x="5" y="6" width="20" height="30" fill="currentColor" color="teal"/><polyline points="1,2 3,4 50,60" fill="none" stroke="url(#h)" stroke-width="3" stroke-linejoin="round"/><polygon points="5 5 9 9 5 9" fill-rule="evenodd"/>
            <text x="40 50" y="20%" dy=".3em" font-size="9" text-anchor="middle" xml:space="preserve">One <tspan id="t" dx="2" style="font:bold 5px a;letter-spacing:1px" textLength="20">two</tspan> &amp; three</text>
            </svg>
            """;
        Assert.Null(Problem(Encoding.UTF8.GetBytes(File)));
        string[] parts = ["", "0", "-", "1e9", "1e-9", "1e308", "nan", "%", "url(#g)", "url(#k)", "#s", "#b", "\"", "<", ">", "/>", "}", "{", "none", "inherit", "matrix(0 0 0 0 0 0)", "M", "z", ",", " ", ";", "&amp;", "99999999999999999999", "\u0000", "\uD83D\uDE00"];
        var (drawn, clock) = (0, Stopwatch.StartNew());
        Parallel.For(0, 6000, seed =>
        {
            var random = new Random(seed);
            var text = new StringBuilder(File);
            for (var changes = random.Next(1, 4); changes > 0; changes--)
            {
                var at = random.Next(text.Length);
                var length = Math.Min(random.Next(4) == 0 ? random.Next(60) : random.Next(4), text.Length - at);
                var moved = random.Next(5) == 0 ? text.ToString(random.Next(text.Length - 40), 40) : parts[random.Next(parts.Length)];
                text.Remove(at, length).Insert(at, moved);
            }
            if (!Drawing.TryLoadSvg(Encoding.UTF8.GetBytes(text.ToString()), out var drawing, out var problem, seed % 2 == 0 ? [] : null))
            {
                Assert.False(string.IsNullOrEmpty(problem));
                return;
            }
            // What was read is printed. Only numbers that grow past what a PDF holds and words far past the edge may stop it then.
            var result = Document(drawing).ToPdf();
            Assert.True(result is PdfResult.Done or PdfResult.Rejected { Reason: DocumentRejection.WrongNumber or DocumentRejection.TooLarge }, $"seed {seed}: {result}");
            Interlocked.Increment(ref drawn);
        });
        Assert.InRange(drawn, 400, 5900);
        Assert.True(clock.Elapsed < Patience(180), clock.Elapsed.ToString());
    }
}
