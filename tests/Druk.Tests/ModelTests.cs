using static Druk.Tests.Printing;

namespace Druk.Tests;

/// <summary>A document is a plain value.</summary>
public class ModelTests
{
    private static Document Make() => Document(new Heading(1, "A"), new Row(new Column("b", new List("c", "d") { Marker = List.Letters }), new RowItem("e", 30)),
        new Table(Width.Auto, 50) { Header = [new("f", "g")], Rows = [new("h", new Cell("i") { Background = Colour.Black })] }, new Paragraph(new Link("#x", "j"), new Text("k", TextStyle.Strong)) { Id = "x" })
        with { Fallback = [Fonts.Liberation.Serif], Headings = [new() { Size = 20 }] };

    [Fact]
    public void Documents_that_say_the_same_are_equal()
    {
        Assert.Equal(Make(), Make());
        Assert.Equal(Make().GetHashCode(), Make().GetHashCode());
        Assert.NotEqual(Make(), Make() with { Body = [.. Make().Body, "more"] });
        Assert.NotEqual<Block>(new Column("a", "b"), new Column("b", "a"));
        Assert.Equal(new Table(50), new Table(50) { Rows = [], Header = Array.Empty<TableRow>() });
    }

    [Fact]
    public void Equal_documents_give_equal_files_whatever_the_offset_of_their_times()
    {
        var noon = new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
        var there = noon.ToOffset(TimeSpan.FromHours(2));
        var archive = new PdfOptions { Standard = PdfStandard.PdfA3b };
        foreach (var at in new Func<DateTimeOffset, Document>[] { time => Make() with { Created = time }, time => Make() with { Attachments = [new("a.txt", "text/plain", "x"u8) { Modified = time }] } })
        {
            Assert.Equal(at(noon), at(new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero)));
            Assert.Equal(at(there).Print(archive).Bytes, at(there).Print(archive).Bytes);
            Assert.NotEqual(at(noon), at(there));
            Assert.NotEqual(at(noon).Print(archive).Bytes, at(there).Print(archive).Bytes);
        }
        Assert.Equal((there, there.Offset), (Make() with { Created = there }).Created is { } kept ? (kept, kept.Offset) : default);
    }

    [Fact]
    public void Lists_are_copied_so_nothing_changes_a_document_later()
    {
        Block[] blocks = ["a", "b"];
        List<Inline> inlines = ["c"];
        var (column, paragraph) = (new Column(blocks), new Paragraph(inlines));
        var document = Document("x") with { Body = blocks };
        blocks[0] = "changed";
        inlines.Add("changed");
        Assert.Equal<Block>(new Column("a", "b"), column);
        Assert.Equal<Block>(new Paragraph("c"), paragraph);
        Assert.Equal("a", document.Body[0]);
        Assert.False(document.Body is IList<Block>);
    }

    [Fact]
    public void A_missing_list_is_said_at_once()
    {
        Assert.Throws<ArgumentNullException>(() => new Column(null!));
        Assert.Throws<ArgumentNullException>(() => new Table(50) { Rows = null! });
        Assert.Throws<ArgumentNullException>(() => Document("a") with { Body = null! });
    }

    [Fact]
    public void Blocks_that_stand_in_one_another_very_many_times_have_a_hash()
    {
        Block twice = "a";
        for (var i = 0; i < 50; i++) twice = new Column(twice, twice);
        Assert.Equal(twice.GetHashCode(), twice.GetHashCode());
        Assert.Equal(twice, twice with { });
    }
}
