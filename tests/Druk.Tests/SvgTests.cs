using System.Diagnostics;
using System.Text;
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
    [InlineData("<text id='name' x='5' y='5'>a</text>", "<text id=\"name\">")]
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
            // What was read is printed. Only numbers that grow past what a PDF holds may stop it then.
            var result = Document(drawing).ToPdf();
            Assert.True(result is PdfResult.Done or PdfResult.Rejected { Reason: PdfRejection.WrongNumber }, $"seed {seed}: {result}");
            Interlocked.Increment(ref drawn);
        });
        Assert.InRange(drawn, 400, 5900);
        Assert.True(clock.Elapsed < Patience(180), clock.Elapsed.ToString());
    }
}
