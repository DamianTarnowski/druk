using Druk.Codes;
using static Druk.Tests.Printing;

namespace Druk.Tests;

/// <summary>Whether the bars are right is for a reader to say (eng/judge.py). Here is what a reader cannot see.</summary>
public class BarcodeTests
{
    private const int Mark = 256;

    /// <summary>The least number of values for a text, found by going every way at once, one value further each time.</summary>
    private static int Least(int[] text)
    {
        HashSet<(int At, int Set)> before = [], now = [(0, 0), (0, 1), (0, 2)];
        for (var count = 1; ; count++)
        {
            if (now.Any(state => state.At == text.Length)) return count;
            var next = new HashSet<(int, int)>();
            foreach (var (at, set) in before) if (set < 2) next.Add((at + 1, set)); // one character of the other set takes two values
            foreach (var (at, set) in now)
            {
                for (var other = 0; other < 3; other++) next.Add((at, other));
                if (text[at] == Mark || set == 0 && text[at] < 96 || set == 1 && text[at] >= 32) next.Add((at + 1, set));
                if (set == 2 && at + 1 < text.Length && text[at] is >= '0' and <= '9' && text[at + 1] is >= '0' and <= '9') next.Add((at + 2, set));
            }
            (before, now) = (now, next);
        }
    }

    [Fact]
    public void Code_128_says_every_text_in_as_few_values_as_can_be()
    {
        var random = new Random(5);
        for (var i = 0; i < 3000; i++)
        {
            var text = Enumerable.Range(0, random.Next(1, 14)).Select(_ => random.Next(6) switch { 0 => random.Next(0, 32), 1 => random.Next(96, 128), 2 => random.Next(4) == 0 ? Mark : 'A', _ => random.Next('0', '9' + 1) }).ToArray();
            Assert.Equal(Least(text), BarPattern.Values(text).Count);
        }
    }

    [Theory]
    [InlineData("590123412345", "5901234123457")]
    [InlineData("5901234123457", "5901234123457")]
    [InlineData("978020137962", "9780201379624")]
    public void Ean_13_works_out_its_check_digit(string text, string whole) => Assert.Equal(whole, string.Concat(BarPattern.Make(new(text, BarcodeKind.Ean13)).Groups.Select(group => group.Text)));

    [Theory]
    [InlineData(BarcodeKind.Ean13, "5901234123458", "should be 7")]
    [InlineData(BarcodeKind.Ean13, "59012341234", "12 digits")]
    [InlineData(BarcodeKind.Ean13, "59012341234x", "12 digits")]
    [InlineData(BarcodeKind.Ean13, "٥٩٠١٢٣٤١٢٣٤٥", "12 digits")]
    [InlineData(BarcodeKind.Ean8, "96385075", "should be 4")]
    [InlineData(BarcodeKind.Ean8, "", "7 digits")]
    [InlineData(BarcodeKind.Code128, "", "no text")]
    [InlineData(BarcodeKind.Code128, "zażółć", "U+017C")]
    [InlineData(BarcodeKind.Gs1128, "", "no text")]
    [InlineData(BarcodeKind.Gs1128, "0105901234123457", "parentheses")]
    [InlineData(BarcodeKind.Gs1128, "(01)05901234123458", "should be 7")]
    [InlineData(BarcodeKind.Gs1128, "(01)0590", "value of 14")]
    [InlineData(BarcodeKind.Gs1128, "(10)", "no value")]
    [InlineData(BarcodeKind.Gs1128, "(10)a b", "' '")]
    [InlineData(BarcodeKind.Gs1128, "(10", "parentheses")]
    [InlineData(BarcodeKind.Gs1128, "(10)12345678901234567890(21)123456789012345678901234", "48 characters")]
    public void A_text_the_code_cannot_hold_is_refused(BarcodeKind kind, string text, string says)
    {
        var refused = Assert.IsType<PdfResult.Rejected>(Document(new Row("a", new Barcode(text, kind))).ToPdf());
        Assert.Equal((DocumentRejection.WrongBarcode, "Body[0].Items[1]"), (refused.Reason, refused.Where));
        Assert.Contains(says, refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Gs1_has_a_mark_only_where_one_is_needed()
    {
        static int Marks(string text) => Count(BarPattern.Make(new(text, BarcodeKind.Gs1128)));
        static int Count(BarPattern bars)
        {
            var marks = 0;
            for (var i = 0; i + 6 <= bars.Widths.Length; i += 6) if (bars.Widths.AsSpan(i, 6).SequenceEqual((byte[])[4, 1, 1, 1, 3, 1])) marks++;
            return marks;
        }

        Assert.Equal(1, Marks("(01)05901234123457(17)261231(10)AB"));
        Assert.Equal(2, Marks("(10)AB(01)05901234123457"));
        Assert.Equal(3, Marks("(10)AB(21)C(400)D"));
        Assert.Equal(1, Marks("(10)A\\(B\\)"));
        Assert.Equal("(10)A(B)", BarPattern.Make(new("(10)A\\(B\\)", BarcodeKind.Gs1128)).Groups[0].Text);
    }

    [Fact]
    public void A_code_without_room_is_refused_and_says_what_would_fit()
    {
        var refused = Assert.IsType<PdfResult.Rejected>(Document(new Table(60) { Rows = [new(new Barcode("590123412345", BarcodeKind.Ean13))] }).ToPdf());
        Assert.Equal(DocumentRejection.TooLarge, refused.Reason);
        var module = double.Parse(refused.Message.Split("ModuleWidth of ")[1].Split(' ')[0], System.Globalization.CultureInfo.InvariantCulture);
        Document(new Table(60) { Rows = [new(new Barcode("590123412345", BarcodeKind.Ean13) { ModuleWidth = module })] }).Print();
    }

    [Fact]
    public void Numbers_out_of_place_are_refused()
    {
        foreach (var wrong in new[] { double.NaN, double.PositiveInfinity, -1, 0, 1e9 })
            foreach (var code in new[] { new Barcode("a") { ModuleWidth = wrong }, new Barcode("a") { Height = wrong }, new Barcode("590123412345", BarcodeKind.Ean13) { Style = new() { Size = wrong } } })
                Assert.True(Document(code).ToPdf() is PdfResult.Rejected { Reason: DocumentRejection.WrongNumber or DocumentRejection.TooLarge }, $"{wrong}: {code}");
        Assert.Equal(DocumentRejection.WrongNumber, Document(new Barcode("a") { QuietZone = -1 }).Refuse());
        Assert.Equal(DocumentRejection.WrongNumber, Document(new Barcode("a", (BarcodeKind)9)).Refuse());
        Assert.Equal(DocumentRejection.WrongBarcode, Document(new Barcode(null!)).Refuse());
    }

    [Fact]
    public void The_text_is_printed_for_people_unless_told_otherwise()
    {
        static string Text(Barcode code) => string.Concat(Document(code).Read().Text(1).Select(piece => piece.Text)).Replace("\u200B", "", StringComparison.Ordinal);
        Assert.Equal("A-17 x", Text(new("A-17\tx")));
        Assert.Equal("", Text(new("A-17") { ShowText = false }));
        Assert.Equal("5901234123457", Text(new("590123412345", BarcodeKind.Ean13)));
        Assert.Equal("96385074", Text(new("9638507", BarcodeKind.Ean8)));
        Assert.Equal("(01)05901234123457", Text(new("(01)05901234123457", BarcodeKind.Gs1128)));
    }
}
