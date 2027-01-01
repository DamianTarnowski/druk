using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Druk.Charts;
using Druk.Fonts;
using Druk.Pages;
using static Druk.Units;

namespace Druk.Tests;

/// <summary>
/// The code of the guides for those who come from other libraries. What stands here between "guide:" and "end" is what the guides show, word for word, so they
/// cannot say something that does not compile or does not print.
/// </summary>
public partial class GuideTests
{
    [Theory]
    [InlineData("from-migradoc.md", "migradoc")]
    [InlineData("from-questpdf.md", "questpdf")]
    public void The_guides_show_the_code_that_is_tested_here(string guide, string other)
    {
        var tested = Tested().Matches(Read("GuideTests.cs")).ToDictionary(match => match.Groups["name"].Value, match => Shifted(match.Groups["code"].Value));
        var shown = Shown().Matches(Read(guide));
        Assert.Equal(Regex.Count(Read(guide), "^```csharp$", RegexOptions.Multiline), shown.Count); // each block says whose code it is
        Assert.Contains(shown, block => block.Groups["name"].Value == other);
        foreach (var block in shown.Where(block => block.Groups["name"].Value != other))
        {
            var name = block.Groups["name"].Value;
            Assert.True(name.StartsWith("druk: ", StringComparison.Ordinal) && tested.ContainsKey(name[6..]), $"{guide} has a block '{name}' that is not here.");
            Assert.Equal(tested[name[6..]], block.Groups["code"].Value);
        }
    }

    [GeneratedRegex(@"^ *// guide: (?<name>[a-zA-Z, ]+)\n(?<code>.*?)^ *// end\n", RegexOptions.Multiline | RegexOptions.Singleline)]
    internal static partial Regex Tested();

    [GeneratedRegex(@"^<!-- (?<name>[a-zA-Z:, ]+) -->\n```csharp\n(?<code>.*?)^```$", RegexOptions.Multiline | RegexOptions.Singleline)]
    internal static partial Regex Shown();

    private static string Read(string name) => Encoding.UTF8.GetString(PictureTests.File(name)).ReplaceLineEndings("\n").TrimStart('\uFEFF');

    /// <summary>Code moved to the left edge.</summary>
    internal static string Shifted(string code)
    {
        var lines = code.Split('\n');
        var indent = lines.Where(line => line.Length > 0).Min(line => line.Length - line.TrimStart().Length);
        return string.Join('\n', lines.Select(line => line.Length > 0 ? line[indent..] : line));
    }

    /// <summary>A disk for the examples, on which nothing is really written.</summary>
    private static class File
    {
        [ThreadStatic] private static byte[]? _written;

        public static void WriteAllBytes(string path, byte[] bytes) => _written = bytes;

        public static byte[] Written() => _written!;

        public static byte[] ReadAllBytes(string path) => path == "logo.png" ? PngMaker.Make(2, 8, false, 60, 20, false, new(1)).File : Printing.Document("Terms, page 1", new PageBreak(), "Terms, page 2", new PageBreak(), "Terms, page 3").Print().Bytes;
    }

    private sealed record Item(string Name, int Quantity, decimal Price);

    private static string Money(decimal amount) => amount.ToString("#,##0.00", CultureInfo.InvariantCulture);

    private static List<string> Lines(PrintedFile file, int page) => file.Lines(page).ConvertAll(line => line.Replace('\u00A0', ' '));

    [Fact]
    public void A_first_document()
    {
        // guide: first
        var document = new Document
        {
            Font = Liberation.Sans,
            Title = "Hello",
            Body = [new Heading(1, "Hello"), "A plain string is a paragraph."],
        };

        switch (document.ToPdf())
        {
            case PdfResult.Done done:
                File.WriteAllBytes("hello.pdf", done.Bytes);
                break;
            case PdfResult.Rejected refused:
                Console.Error.WriteLine($"{refused.Reason} at {refused.Where}: {refused.Message}");
                break;
        }
        // end
        Assert.Equal(["Hello", "A plain string is a paragraph."], Lines(new(File.Written()), 1));
    }

    [Fact]
    public void A_table_with_sums()
    {
        Item[] items = [.. Enumerable.Range(1, 60).Select(i => new Item($"Item {i}", i % 7 + 1, 10.25m * i))];
        // guide: table
        var table = new Table(Width.Share(), new(Width.Auto, Align.Right), new(Width.Auto) { LineUpAt = '.' })
        {
            Header = [new("Item", "Quantity", new("Price") { Align = Align.Right })],
            HeaderLine = new(1, Colour.Black),
            RowLine = new(0.5, Colour.Grey(200)),
            Rows = [.. items.Select(item => new TableRow(item.Name, $"{item.Quantity}", Money(item.Price)))],
            Footer = part => [new(part.IsLast ? "Total" : "Carried forward", "", Money(items.Take(part.SoFar).Sum(item => item.Price)))],
        };
        // end
        var file = Printing.Document(table).Read();
        Assert.Equal(2, file.Pages.Count);
        Assert.All([1, 2], page => Assert.Equal("ItemQuantityPrice", Lines(file, page)[0]));
        Assert.StartsWith("Carried forward", Lines(file, 1)[^1]);
        Assert.Equal("Total18,757.50", Lines(file, 2)[^1]);
    }

    [Fact]
    public void A_header_and_a_footer()
    {
        // guide: page
        var page = new PageSetup
        {
            Margins = new(Mm(25), Mm(20)),
            Header = new Paragraph("Annual report", new Leader(' '), new RunningTitle()),
            FirstHeader = new Column(), // nothing on the first page
            Footer = new Paragraph("Page ", new PageNumber(), " of ", new PageCount()) { Align = Align.Centre },
        };
        // end
        var file = (Printing.Document(new Heading(1, "Sales"), new PageBreak(), "More") with { Page = page }).Read();
        Assert.Equal(["Sales", "Page 1 of 2"], Lines(file, 1));
        Assert.Equal(["Annual report", "Sales", "More", "Page 2 of 2"], Lines(file, 2).SelectMany(line => Regex.Split(line, " {2,}|(?<=report) *(?=Sales)")));
    }

    [Fact]
    public void Styles()
    {
        // guide: styles
        var warning = new TextStyle { Bold = true, Colour = Colour.Hex("#B3261E") };
        var document = new Document
        {
            Font = Liberation.Serif,
            Style = new() { Size = 11, LineHeight = 1.2 / 1.15 }, // a line of this font is 1.15 times as high as its letters
            Headings = [new() { Size = 20, Bold = true }, new() { Size = 14, Italic = true }],
            Body =
            [
                new Heading(1, "The saw"),
                new Paragraph("Never ", new Text("reach over", warning), " a blade that turns, and see ", new Link("https://example.com/saw", "the film"), "."),
                new Paragraph("Ask before you start.") { Style = warning with { Size = 13 }, SpaceBefore = 6 },
            ],
        };
        // end
        Assert.Equal(["The saw", "Never reach over a blade that turns, and see the film.", "Ask before you start."], Lines(document.Read(), 1));
    }

    [Fact]
    public void A_picture()
    {
        // guide: image
        var logo = Picture.Load(File.ReadAllBytes("logo.png"));
        var letterhead = new Row(
            new Image(logo) { Width = Mm(40), Description = "Signpost Ltd" },
            new Paragraph("12 Mill Lane\nYork") { Align = Align.Right });
        // end
        Assert.Equal(["12 Mill Lane", "York"], Lines(Printing.Document(letterhead).Read(), 1));
        Assert.Equal(Mm(40), Assert.IsType<Image>(letterhead.Items[0].Content).Width);
    }

    [Fact]
    public void A_chart()
    {
        // guide: chart
        var chart = new Chart(
            ["Q1", "Q2", "Q3", "Q4"],
            new Bars("Sales", [310, 298, 342, 356]),
            new Trend("Plan", [300, 310, 320, 330]) { Dashed = true })
        {
            Height = 140,
        };
        // end
        Assert.Equal(140, Printing.Document(chart with { Id = "chart" }).Print().Areas["chart"][0].Height);
    }

    [Fact]
    public void A_list()
    {
        // guide: list
        var steps = new List(
            "Switch the machine off.",
            new Column("Open the lid:", new List("two screws on the left", "one clip on the right") { Marker = List.Letters }),
            "Take the old belt out.")
        {
            Marker = List.Numbers,
        };
        // end
        Assert.Equal(["1.Switch the machine off.", "2.Open the lid:", "a)two screws on the left", "b)one clip on the right", "3.Take the old belt out."], Lines(Printing.Document(steps).Read(), 1));
    }

    [Fact]
    public void Contents_and_numbers()
    {
        // guide: contents
        var handbook = new Document
        {
            Font = Liberation.Sans,
            HeadingNumbers = ["{1}.", "{1}.{2}"],
            Body =
            [
                new Heading(1, "Contents") { Numbered = false, Bookmark = false },
                new Contents { Levels = 2 },
                new PageBreak(),
                new Heading(1, "Machines"),
                new Heading(2, "Spare parts") { Id = "parts" },
                "Prices change every spring.",
                new Heading(1, "Signatures"),
                new Paragraph("I have read section ", new NumberOf("parts"), " on page ", new PageOf("parts"), "."),
            ],
        };
        // end
        var file = handbook.Read();
        Assert.Equal(["Contents", "1. Machines", "1.1 Spare parts", "2. Signatures"], Lines(file, 1).Select(line => line.TrimEnd('2').TrimEnd('.', ' ')));
        Assert.Equal("I have read section 1.1 on page 2.", Lines(file, 2)[^1]);
    }

    [Fact]
    public void A_watermark()
    {
        var document = Printing.Document("Text");
        // guide: watermark
        var draft = document with
        {
            Page = document.Page with { Watermark = new("DRAFT") { Style = new() { Colour = Colour.Grey(225) } } },
        };
        // end
        Assert.Contains("DRAFT", string.Join(' ', Lines(draft.Read(), 1)));
    }

    [Fact]
    public void Marks_to_fold_a_letter_at()
    {
        var document = Printing.Document("Text", new PageBreak(), "More");
        // guide: background
        var fold = new Rule(new(0.5, Colour.Grey(150))) { Width = Mm(6) }; // where to fold the letter for its envelope
        var letter = document with
        {
            Page = document.Page with { FirstBackground = new Column(new Spacer(Mm(105)), fold, new Spacer(Mm(105)), fold), Background = new Column() },
        };
        // end
        var file = letter.Read();
        int Marks(int page) => Regex.Count(Encoding.Latin1.GetString(file.Stream(PrintedFile.Reference(file.Object(file.Pages[page - 1]), "Contents"))), @"(^| )0 [\d.]+ 17\.\d+ 0?\.5 re", RegexOptions.Multiline);
        Assert.Equal((2, 0), (Marks(1), Marks(2)));
    }

    [Fact]
    public void Files_put_together()
    {
        var document = Printing.Document("Invoice");
        // guide: join
        if (document.ToPdf() is PdfResult.Done made &&
            PdfPages.Open(made.Bytes) is OpenResult.Opened { Pages: var invoice } &&
            PdfPages.Open(File.ReadAllBytes("terms.pdf")) is OpenResult.Opened { Pages: var terms })
        {
            PdfPages all = [.. invoice, .. terms[..2]];
            if (all.ToPdf() is PagesResult.Done done) File.WriteAllBytes("all.pdf", done.Bytes);
        }
        // end
        Assert.Equal(3, Assert.IsType<OpenResult.Opened>(PdfPages.Open(File.Written())).Pages.Count);
    }

    [Fact]
    public void A_part_of_ones_own()
    {
        // guide: part
        static Block Party(string role, string name, string address) => new Column(
            new Paragraph(role) { Style = new() { Size = 8, Colour = Colour.Grey(110) } },
            new Paragraph(new Text(name, TextStyle.Strong)),
            address) { Gap = 2 };

        var parties = new Row(Party("Seller", "Signpost Ltd", "12 Mill Lane, York"), Party("Buyer", "Upper Springs Council", "1 Church Square")) { Gap = 20 };
        // end
        Assert.Equal(3, Lines(Printing.Document(parties).Read(), 1).Count);
    }

    [Fact]
    public void Notes_at_the_foot()
    {
        // guide: notes
        var paragraph = new Paragraph("The first cut is never deeper than half a millimetre.", new Footnote("On hard steel a quarter is enough."));
        // end
        Assert.Contains("On hard steel a quarter is enough.", Lines(Printing.Document(paragraph).Read(), 1)[^1]);
    }
}
