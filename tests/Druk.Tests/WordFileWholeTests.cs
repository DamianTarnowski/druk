using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using Druk;
using Xunit;

namespace Druk.Tests;

/// <summary>What two files say besides their paragraphs: what stands over the pages, behind the words and under which column.</summary>
public partial class WordFileTests
{
    private const string Relations = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    /// <summary>A file with more parts, of which each is a header, a footer or something to which a drawing leads.</summary>
    private static byte[] Whole(string body, string? settings, params (string Id, string Kind, string Inner)[] parts)
    {
        using var made = new MemoryStream();
        made.Write(Made(body, settings: settings, links: string.Concat(parts.Select(part => $"<Relationship Id=\"{part.Id}\" Type=\"{Relations}/{part.Kind}\" Target=\"{part.Id}.xml\"/>"))));
        using (var zip = new ZipArchive(made, ZipArchiveMode.Update, true))
            foreach (var (id, kind, inner) in parts)
            {
                using var stream = zip.CreateEntry($"word/{id}.xml").Open();
                stream.Write(Encoding.UTF8.GetBytes(kind switch { "header" => $"<w:hdr xmlns:w=\"{W}\">{inner}</w:hdr>", "footer" => $"<w:ftr xmlns:w=\"{W}\">{inner}</w:ftr>", _ => inner }));
            }
        return made.ToArray();
    }

    private static string Head(string id, string type = "default", string kind = "header") => $"<w:{kind}Reference w:type=\"{type}\" r:id=\"{id}\" xmlns:r=\"{Relations}\"/>";

    private static string EndsPage(string text, string section) => P(text, $"<w:sectPr>{section}</w:sectPr>");

    [Fact]
    public void A_header_is_compared_with_the_one_over_the_same_text()
    {
        static byte[] Pages(string body, string? settings = null) => Whole(body, settings, ("a", "header", P("Approved")), ("b", "header", P("Draft")));
        static string Last(string inner) => $"<w:sectPr>{inner}</w:sectPr>";
        const string Other = "another header or footer";
        // The same two headers, and the page ends one paragraph later.
        var older = Pages(EndsPage("One.", Head("a")) + P("Two.") + P("Three.") + Last(Head("b")));
        Assert.Contains(Other, Assert.Single(Compared(older, Pages(P("One.") + EndsPage("Two.", Head("a")) + P("Three.") + Last(Head("b")))).Notices), StringComparison.Ordinal);
        Assert.Empty(Compared(older, older).Notices);
        // A section that says nothing has the header of the one before it.
        Assert.Empty(Compared(Pages(EndsPage("One.", Head("a")) + P("Two.") + Last("")), Pages(EndsPage("One.", Head("a")) + P("Two.") + Last(Head("a")))).Notices);
        // The one of the first page counts only where the first page has one, and that of every second page only where they have.
        var plain = Pages(P("One.") + Last(Head("a")));
        Assert.DoesNotContain(Compared(plain, Pages(P("One.") + Last(Head("a") + Head("b", "first") + Head("b", "even")))).Notices, one => one.Contains(Other, StringComparison.Ordinal));
        Assert.Contains(Compared(plain, Pages(P("One.") + Last(Head("a") + Head("b", "first") + "<w:titlePg/>"))).Notices, one => one.Contains(Other, StringComparison.Ordinal));
        Assert.Contains(Compared(plain, Pages(P("One.") + Last(Head("a") + Head("b", "even")), "<w:evenAndOddHeaders/>")).Notices, one => one.Contains(Other, StringComparison.Ordinal));
        // Where a section ends, and not what is over it: both headers stay as they are, whoever has more text under it.
        older = Pages(EndsPage("One.", Head("a")) + P("Two.") + P("Three.") + P("Four.") + Last(Head("b")));
        var moved = Compared(older, Pages(P("One.") + P("Two.") + EndsPage("Three.", Head("a")) + P("Four.") + Last(Head("b"))));
        Assert.Empty(moved.Edits);
        Assert.Contains(Other, Assert.Single(moved.Notices), StringComparison.Ordinal);
        // Every page has its own text in both files, so the header over it is the one that has changed, also when another page said the same before.
        foreach (var kind in new[] { "header", "footer" })
        {
            byte[] Two(string first, string second) => Whole(EndsPage("One.", Head("a", kind: kind)) + P("Two.") + Last(Head("b", kind: kind)), null, ("a", kind, P(first)), ("b", kind, P(second)));
            var (draft, approved) = (Two("Draft", "Approved"), Two("Approved", "Rejected"));
            var pages = Compared(draft, approved);
            Assert.Empty(pages.Notices);
            Assert.Equal(["Approved", "Rejected"], pages.Edits.OfType<WordEdit.Replace>().OrderBy(one => one.Paragraph).Select(one => one.Text));
        }
        // A section ends behind the only paragraph with words, and not before it. Nobody has touched the headers, whatever stands behind.
        foreach (var rest in new[] { "", EndsPage("Three.", Head("c")) })
        {
            static byte[] Around(string body) => Whole(body + Last(Head("b")), null, ("a", "header", P("Approved")), ("b", "header", P("Rejected")), ("c", "header", P("Draft")));
            var only = Compared(Around(EndsPage("", Head("a")) + P("One.") + EndsPage("", Head("b")) + rest), Around(P("") + EndsPage("One.", Head("a")) + EndsPage("", Head("b")) + rest));
            Assert.Empty(only.Edits);
            Assert.Contains(Other, Assert.Single(only.Notices), StringComparison.Ordinal);
        }
        // Another text over each, and the end of the section moves far: each header is still changed for itself.
        static byte[] Long(int end, string first, string second) => Whole(string.Concat(Enumerable.Range(1, 9).Select(i => i == end ? EndsPage($"Clause {i}.", Head("a")) : P($"Clause {i}."))) + Last(Head("b")), null, ("a", "header", P(first)), ("b", "header", P(second)));
        Assert.Equal(["Lease 2", "Annex 2"], Compared(Long(1, "Lease 1", "Annex 1"), Long(8, "Lease 2", "Annex 2")).Edits.OfType<WordEdit.Replace>().OrderBy(one => one.Paragraph).Select(one => one.Text));
        // Every section ends one paragraph later, and one of them is empty.
        static byte[] Four(params int[] ends) => Whole(string.Concat(new[] { "One.", "Two.", "", "Three.", "Four." }.Select((text, i) => Array.IndexOf(ends, i) is >= 0 and var at ? EndsPage(text, Head("abc"[at].ToString())) : P(text))) + Last(Head("d")), null, ("a", "header", P("Approved")), ("b", "header", P("Pending")), ("c", "header", P("Rejected")), ("d", "header", P("Cancelled")));
        foreach (var (first, second) in new[] { (Four(0, 1, 2), Four(1, 2, 3)), (Four(1, 2, 3), Four(0, 1, 2)) })
        {
            var later = Compared(first, second);
            Assert.Empty(later.Edits);
            Assert.Contains(Other, Assert.Single(later.Notices), StringComparison.Ordinal);
        }
        // Two headers have changed, and elsewhere the end of a section has moved: neither hides the other.
        static byte[] Mixed(string first, string second, int end) => Whole(EndsPage("One.", Head("a")) + EndsPage("Two.", Head("b")) + string.Concat(Enumerable.Range(3, 4).Select(i => i == end ? EndsPage($"Clause {i}.", Head("c")) : P($"Clause {i}."))) + Last(Head("d")), null, ("a", "header", P(first)), ("b", "header", P(second)), ("c", "header", P("Schedule")), ("d", "header", P("Annex")));
        var mixed = Compared(Mixed("Draft", "Approved", 3), Mixed("Approved", "Rejected", 5));
        Assert.Equal(["Approved", "Rejected"], mixed.Edits.OfType<WordEdit.Replace>().OrderBy(one => one.Paragraph).Select(one => one.Text));
        Assert.Contains(Other, Assert.Single(mixed.Notices), StringComparison.Ordinal);
        // One section has gone or come, and its header says what the other one says. Every page has the right one, and nobody hears of a header that is new.
        static byte[] Parted(params int[] ends) => Whole(string.Concat(new[] { "One.", "Two.", "Three." }.Select((text, i) => Array.IndexOf(ends, i) is >= 0 and var at ? EndsPage(text, Head("ab"[at].ToString())) : P(text))) + Last(Head("c")), null, ("a", "header", P("Lease")), ("b", "header", P("Lease")), ("c", "header", P("Lease")));
        foreach (var (first, second) in new[] { (Parted(0, 1), Parted(0)), (Parted(0, 1), Parted()), (Parted(0), Parted(0, 1)), (Parted(), Parted(0, 1)) })
        {
            var parted = Compared(first, second);
            Assert.Empty(parted.Edits);
            Assert.Empty(parted.Notices);
        }
        // A section whose header says something else has gone. Its page stays, with the header it had, and somebody hears of it.
        static byte[] Gone(bool isOld) => Whole(EndsPage("One.", Head("a")) + (isOld ? EndsPage("", Head("b")) : "") + P("Two.") + Last(Head("c")), null, ("a", "header", P("Lease")), ("b", "header", P("Annex")), ("c", "header", P("Schedule")));
        var gone = Compared(Gone(true), Gone(false));
        Assert.DoesNotContain(gone.Edits, edit => edit is WordEdit.Replace or WordEdit.Insert);
        Assert.Contains(Other, Assert.Single(gone.Notices), StringComparison.Ordinal);
        // The headers of two sections have changed places. They begin with the same line, and the last section shares one of them, so it cannot be put in.
        static byte[] Towns(string town, string order) => Whole(EndsPage("One.", Head(order[..1])) + EndsPage("Two.", Head(order[1..2])) + P("Three.") + Last(Head(order[2..])), null, [.. new[] { ("a", "header", P("Lease") + town), ("b", "header", P("Lease")), ("c", "header", P("Lease")) }.Where(head => order.Contains(head.Item1, StringComparison.Ordinal))]);
        foreach (var town in new[] { P("Paris"), P("") + P("Paris") })
        {
            foreach (var (first, second) in new[] { (Towns(town, "abb"), Towns(town, "bab")), (Towns(town, "bab"), Towns(town, "abb")) })
                Assert.Contains(Other, Assert.Single(Compared(first, second).Notices), StringComparison.Ordinal);
            // Where each section has its own, it can.
            var apart = Compared(Towns(town, "abc"), Towns(town, "bac"));
            Assert.NotEmpty(apart.Edits);
            Assert.Empty(apart.Notices);
        }
        // A cross under one of two words in a header says which of them is meant. The second payment goes to the section of the first one.
        static string Crossed(bool isFirst) => $"<w:tbl><w:tblPr/><w:tblGrid><w:gridCol w:w=\"2000\"/><w:gridCol w:w=\"2000\"/></w:tblGrid><w:tr><w:tc>{P("Approved")}</w:tc><w:tc>{P("Rejected")}</w:tc></w:tr><w:tr><w:tc>{P(isFirst ? "X" : "")}</w:tc><w:tc>{P(isFirst ? "" : "X")}</w:tc></w:tr></w:tbl>{P("")}";
        static byte[] Status(bool isLate) => Whole((isLate ? P("Payment 101") + EndsPage("Payment 102", Head("a")) : EndsPage("Payment 101", Head("a")) + P("Payment 102")) + P("Payment 103") + Last(Head("b")), null, ("a", "header", Crossed(true)), ("b", "header", Crossed(false)));
        foreach (var isLate in new[] { true, false }) Assert.Contains(Other, Assert.Single(Compared(Status(isLate), Status(!isLate)).Notices), StringComparison.Ordinal);
        Assert.Empty(Compared(Status(true), Status(true)).Notices);
        // A form without a word in it goes to the next section. The words say which header is which, and that the form has another one now is told.
        static byte[] Slip(bool isNew)
        {
            var form = $"<w:tbl><w:tblPr/><w:tblGrid><w:gridCol w:w=\"2000\"/></w:tblGrid><w:tr><w:tc>{P("")}</w:tc></w:tr></w:tbl>";
            return Whole(P("Payment 101") + (isNew ? "" : form) + EndsPage("", Head("a")) + (isNew ? form : "") + P("Payment 102") + Last(Head("b")), null, ("a", "header", P(isNew ? "Approved" : "Pending")), ("b", "header", P(isNew ? "Settled" : "Approved")));
        }
        var slip = Compared(Slip(false), Slip(true));
        Assert.Equal(["Approved", "Settled"], slip.Edits.OfType<WordEdit.Replace>().OrderBy(one => one.Paragraph).Select(one => one.Text));
        Assert.Contains(Other, Assert.Single(slip.Notices), StringComparison.Ordinal);
        // Three pages to be filled in by hand. A page that began with a break begins with a section now, and the month is another one. Where no word tells, the empty tables do.
        static byte[] Register(bool isNew, bool isSigned)
        {
            static string Form(int columns) => $"<w:tbl><w:tblPr/><w:tblGrid>{string.Concat(Enumerable.Repeat("<w:gridCol w:w=\"1500\"/>", columns))}</w:tblGrid><w:tr>{string.Concat(Enumerable.Repeat($"<w:tc>{P("")}</w:tc>", columns))}</w:tr></w:tbl>";
            var month = isNew ? "February" : "January";
            var (front, end) = (isNew ? EndsPage("", Head("a")) : P(""), isNew ? "" : EndsPage("", Head("c")));
            return Whole(P("Summary") + front + Form(3) + EndsPage("", isNew ? "" : Head("a")) + Form(4) + EndsPage("", Head("b")) + Form(5) + (isSigned ? end + P("Signature") + Last(isNew ? Head("c") : "") : Last(Head("c"))), null, ("a", "header", P($"Credit, {month}")), ("b", "header", P($"Debit, {month}")), ("c", "header", P($"Summary, {month}")));
        }
        foreach (var isSigned in new[] { false, true })
        {
            var register = Compared(Register(false, isSigned), Register(true, isSigned));
            Assert.Equal(["Credit, February", "Debit, February", "Summary, February"], register.Edits.OfType<WordEdit.Replace>().OrderBy(one => one.Paragraph).Select(one => one.Text));
            Assert.Empty(register.Notices);
        }
        // The same sections with the same forms, the month is another one, and another section than before takes over the header of the one before it.
        static byte[] Linked(bool isNew)
        {
            static string Form(int columns) => $"<w:tbl><w:tblPr/><w:tblGrid>{string.Concat(Enumerable.Repeat("<w:gridCol w:w=\"1500\"/>", columns))}</w:tblGrid><w:tr>{string.Concat(Enumerable.Repeat($"<w:tc>{P("")}</w:tc>", columns))}</w:tr></w:tbl>";
            var month = isNew ? "February" : "January";
            return Whole(EndsPage("Register", Head("a")) + Form(3) + EndsPage("", isNew ? Head("b") : "") + Form(4) + EndsPage("", Head("c")) + P("Signature") + Last(isNew ? "" : Head("d")), null,
                [.. new[] { ("a", "header", P($"Credit, {month}")), ("b", "header", P($"Credit, {month}")), ("c", "header", P($"Debit, {month}")), ("d", "header", P($"Debit, {month}")) }.Where(head => head.Item1 != (isNew ? "d" : "b"))]);
        }
        var linked = Compared(Linked(false), Linked(true));
        Assert.Equal(["Credit, February", "Debit, February", "Debit, February"], linked.Edits.OfType<WordEdit.Replace>().OrderBy(one => one.Paragraph).Select(one => one.Text));
        Assert.Empty(linked.Notices);
        // The first of two forms goes to the section behind it. There are as many sections as before, so the first title stands over the payment.
        static byte[] Forms(bool isNew)
        {
            static string Form(int columns) => $"<w:tbl><w:tblPr/><w:tblGrid>{string.Concat(Enumerable.Repeat("<w:gridCol w:w=\"1500\"/>", columns))}</w:tblGrid><w:tr>{string.Concat(Enumerable.Repeat($"<w:tc>{P("")}</w:tc>", columns))}</w:tr></w:tbl>";
            return Whole(P("Transfer 101") + (isNew ? EndsPage("", Head("a")) + Form(4) + P("") : Form(4) + EndsPage("", Head("a"))) + Form(3) + EndsPage("", Head("b")) + P("Receipt") + Last(Head("c")), null, ("a", "header", P(isNew ? "Approved" : "Pending")), ("b", "header", P(isNew ? "Settled" : "Approved")), ("c", "header", P("Receipts")));
        }
        Assert.Equal(["Approved", "Settled"], Compared(Forms(false), Forms(true)).Edits.OfType<WordEdit.Replace>().OrderBy(one => one.Paragraph).Select(one => one.Text));
        // A cross in one of two boxes, and the words for them stand over the table.
        static string Boxes(bool isFirst) => $"{P("Approved Rejected")}<w:tbl><w:tblPr/><w:tblGrid><w:gridCol w:w=\"2000\"/><w:gridCol w:w=\"2000\"/></w:tblGrid><w:tr><w:tc>{P(isFirst ? "X" : "")}</w:tc><w:tc>{P(isFirst ? "" : "X")}</w:tc></w:tr></w:tbl>{P("")}";
        static byte[] Boxed(bool isLate) => Whole((isLate ? P("Payment 101") + EndsPage("Payment 102", Head("a")) : EndsPage("Payment 101", Head("a")) + P("Payment 102")) + P("Payment 103") + Last(Head("b")), null, ("a", "header", Boxes(true)), ("b", "header", Boxes(false)));
        foreach (var isLate in new[] { true, false }) Assert.Contains(Other, Assert.Single(Compared(Boxed(isLate), Boxed(!isLate)).Notices), StringComparison.Ordinal);
        // A new section has the same header. Only a cell of it in which nothing stands is divided.
        static string Billed(bool isDivided, bool isFull) => $"<w:tbl><w:tblPr/><w:tblGrid>{(isDivided ? "<w:gridCol w:w=\"2000\"/><w:gridCol w:w=\"2000\"/>" : "<w:gridCol w:w=\"4000\"/>")}<w:gridCol w:w=\"2000\"/></w:tblGrid><w:tr>{(isDivided ? $"<w:tc>{P("")}</w:tc>" : "")}<w:tc>{P("")}</w:tc><w:tc>{P("Invoice 105")}</w:tc></w:tr><w:tr><w:tc><w:tcPr><w:gridSpan w:val=\"{(isDivided ? 2 : 1)}\"/></w:tcPr>{P(isFull ? "Statement" : "")}</w:tc><w:tc>{P("12 January")}</w:tc></w:tr></w:tbl>{P("")}";
        static byte[] Bill(bool isApart, bool isFull) => Whole(EndsPage("One.", Head("a")) + P("Two.") + Last(isApart ? Head("b") : ""), null, ("a", "header", Billed(false, isFull)), ("b", "header", Billed(true, isFull)));
        foreach (var isFull in new[] { true, false }) Assert.Empty(Compared(Bill(false, isFull), Bill(true, isFull)).Notices);
        // All that stands there is on the right, and ends where it did. The empty cell beside it is only narrower.
        static string Narrowed(int first) => $"<w:tbl><w:tblPr/><w:tblGrid><w:gridCol w:w=\"{first}\"/><w:gridCol w:w=\"{8400 - first}\"/></w:tblGrid><w:tr><w:tc>{P("")}</w:tc><w:tc>{P("Invoice 105", "<w:jc w:val=\"right\"/>")}</w:tc></w:tr></w:tbl>";
        static byte[] Beside(bool isApart) => Whole(EndsPage("One.", Head("a")) + P("Two.") + Last(isApart ? Head("b") : ""), null, ("a", "header", Narrowed(5400)), ("b", "header", Narrowed(4500)));
        Assert.Empty(Compared(Beside(false), Beside(true)).Notices);
        // Two headers with the same letters, and in one of them Word hides a word. Where that section goes, its page says something else.
        static byte[] Veil(bool isApart) => Whole(EndsPage("One.", Head("a")) + P("Two.") + (isApart ? Last(Head("b")) : Last("")), null, ("a", "header", P("Payment not approved")), ("b", "header", $"<w:p>{R("Payment ")}{R("not ", "<w:vanish/>")}{R("approved")}</w:p>"));
        foreach (var isApart in new[] { true, false }) Assert.Contains(Other, Assert.Single(Compared(Veil(isApart), Veil(!isApart)).Notices), StringComparison.Ordinal);
        // A new section begins with the same header, in which Word hides a word and there is a sign that is no letter.
        static byte[] Signed(bool isApart) => Whole((isApart ? EndsPage("One.", Head("a")) : P("One.")) + P("Two.") + Last(Head("b")), null, [.. new[] { "a", "b" }.Where(id => isApart || id == "b").Select(id => (id, "header", $"<w:p>{R("Payment ")}{R("not ", "<w:vanish/>")}{R("approved")}{Symbol}</w:p>"))]);
        foreach (var isApart in new[] { true, false }) Assert.Empty(Compared(Signed(isApart), Signed(!isApart)).Notices);
        // Every office has a footer of its own, and then all have one that lists them: no more is written than the files hold themselves.
        static byte[] Offices(int count, bool isShared) => Whole(string.Concat(Enumerable.Range(0, count - 1).Select(i => EndsPage($"Office {i}.", Head($"f{(isShared ? 0 : i)}", kind: "footer")))) + P("End.") + Last(Head($"f{(isShared ? 0 : count - 1)}", kind: "footer")), null,
            isShared ? [("f0", "footer", string.Concat(Enumerable.Range(0, count).Select(i => P($"Street {i}"))))] : [.. Enumerable.Range(0, count).Select(i => ($"f{i}", "footer", P($"Street {i}")))]);
        Assert.Empty(Compared(Offices(4, false), Offices(4, true)).Notices);
        var offices = Compared(Offices(64, false), Offices(64, true));
        Assert.InRange(offices.Edits.Count, 0, 1000);
        Assert.Contains(Other, Assert.Single(offices.Notices), StringComparison.Ordinal);
        // A table that waits for its words goes to the next section.
        static byte[] Form(bool isLater) => Whole((isLater ? EndsPage("One.", Head("a")) : P("One.")) + $"<w:tbl><w:tblPr/><w:tblGrid><w:gridCol w:w=\"2000\"/></w:tblGrid><w:tr><w:tc>{P("")}</w:tc></w:tr></w:tbl>" + (isLater ? P("") : EndsPage("", Head("a"))) + P("Two.") + Last(Head("b")), null, ("a", "header", P("Lease")), ("b", "header", P("Schedule")));
        Assert.Contains(Other, Assert.Single(Compared(Form(false), Form(true)).Notices), StringComparison.Ordinal);
        // The header of a first page lies in the file, but no section has such a page. It goes when the newer file has none.
        static byte[] Unseen(bool has) => Whole(P("One.") + Last(Head("a") + (has ? Head("b", "first") : "")), null, has ? [("a", "header", P("Lease")), ("b", "header", P("Title"))] : [("a", "header", P("Lease"))]);
        Assert.IsType<WordEdit.Delete>(Assert.Single(Compared(Unseen(true), Unseen(false)).Edits));
        // A page comes before all others, with a header of its own.
        static byte[] Covered(bool isCovered, string first) => Whole((isCovered ? EndsPage("Cover.", Head("c")) : "") + EndsPage("One.", Head("a")) + P("Two.") + Last(Head("b")), null, ("a", "header", P(first)), ("b", "header", P("Annex")), ("c", "header", P("Title")));
        Assert.Equal("Lease 2", Assert.Single(Compared(Covered(false, "Lease 1"), Covered(true, "Lease 2")).Edits.OfType<WordEdit.Replace>()).Text);
        // A page without a word between two others.
        older = Pages(P("One.") + P("") + EndsPage("Two.", Head("a")) + P("Three.") + Last(Head("b")));
        Assert.Contains(Other, Assert.Single(Compared(older, Pages(EndsPage("One.", Head("a")) + EndsPage("", Head("b")) + EndsPage("Two.", Head("a")) + P("Three.") + Last(Head("b")))).Notices), StringComparison.Ordinal);
        Assert.Empty(Compared(older, Pages(EndsPage("One.", Head("a")) + EndsPage("", Head("a")) + EndsPage("Two.", Head("a")) + P("Three.") + Last(Head("b")))).Notices);
        // Something that cannot be put in says nothing about the headers.
        older = Pages(EndsPage("One.", Head("a")) + P("Two.") + P("Three.") + Last(Head("b")));
        var table = Cells(P("Fee"), P("40"));
        Assert.Contains(Compared(older, Pages(P("One.") + table + EndsPage("Two.", Head("a")) + P("Three.") + Last(Head("b")))).Notices, one => one.Contains(Other, StringComparison.Ordinal));
        // Empty pages have headers as well.
        Assert.Empty(Compared(Pages(EndsPage("", Head("a")) + Last(Head("b"))), Pages(EndsPage("", Head("a")) + Last(Head("b")))).Notices);
        var empty = Compared(Pages(EndsPage("", Head("a")) + Last(Head("b"))), Pages(EndsPage("", Head("b")) + Last(Head("a"))));
        Assert.True(empty.Edits.Count > 0 || empty.Notices.Count > 0);
        // Another program gives the files of the headers in another order.
        static string Sign(string code) => $"<w:p>{Symbol.Replace("F0FE", code, StringComparison.Ordinal)}</w:p>";
        static byte[] Signs(string first, string second) => Whole(EndsPage("One.", Head(first)) + P("Two.") + Last(Head(second)), null, ("a", "header", Sign(first == "a" ? "F0FE" : "F0A8")), ("b", "header", Sign(first == "a" ? "F0A8" : "F0FE")));
        Assert.Empty(Compared(Signs("a", "b"), Signs("b", "a")).Notices);
    }

    [Fact]
    public void Many_sections_are_compared_in_little_memory()
    {
        long Used(int count)
        {
            var file = Open(Whole(string.Concat(Enumerable.Repeat(EndsPage("One.", Head("a")), count)) + P("End."), null, ("a", "header", P(new string('x', 16 * count)))));
            file.ChangesTo(file);
            var before = GC.GetAllocatedBytesForCurrentThread();
            Assert.Empty(file.ChangesTo(file).Notices);
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }
        Assert.True(Used(800) < 8 * Used(200));
    }

    [Fact]
    public void One_part_that_is_header_and_footer_is_read_once()
    {
        static byte[] Both(string text)
        {
            using var made = new MemoryStream();
            made.Write(Whole(P("Agreement") + $"<w:sectPr>{Head("a")}{Head("b", kind: "footer")}</w:sectPr>", null, ("a", "header", P(text))));
            using (var zip = new ZipArchive(made, ZipArchiveMode.Update, true))
            {
                var entry = zip.GetEntry("word/_rels/document.xml.rels")!;
                string old;
                using (var reader = new StreamReader(entry.Open())) old = reader.ReadToEnd();
                entry.Delete();
                using var stream = zip.CreateEntry("word/_rels/document.xml.rels").Open();
                stream.Write(Encoding.UTF8.GetBytes(old.Replace("</Relationships>", $"<Relationship Id=\"b\" Type=\"{Relations}/footer\" Target=\"a.xml\"/></Relationships>", StringComparison.Ordinal)));
            }
            return made.ToArray();
        }
        Assert.Equal(["Agreement", "Pay 10"], Open(Both("Pay 10")).Paragraphs.Select(one => one.Text));
        var comparison = Compared(Both("Pay 10"), Both("Pay 20"));
        Assert.Empty(comparison.Notices);
        Assert.IsType<WordReviseResult.Done>(Open(Both("Pay 10")).Revise(comparison.Edits, By));
        // What is the text of the file is not at the same time its list of comments.
        Assert.Equal(WordRejection.Damaged, Assert.IsType<WordOpenResult.Rejected>(WordFile.Open(Made(P("One."), links: $"<Relationship Id=\"c\" Type=\"{Relations}/comments\" Target=\"document.xml\"/>"))).Reason);
    }

    [Fact]
    public void Words_in_a_drawing_are_told_of()
    {
        static byte[] Stamped(string mark) => Assert.IsType<DocxResult.Done>(new Document { Font = Fonts.Liberation.Sans, Page = new() { Watermark = new(mark) }, Body = ["Invoice"] }.ToDocx()).Bytes;
        Assert.Contains("no text differs", Assert.Single(Compared(Stamped("VOID"), Stamped("PAID")).Notices), StringComparison.Ordinal);
        Assert.Empty(Compared(Stamped("VOID"), Stamped("VOID")).Notices);
        // The numbers of a chart are in a file of their own, and programs write one number in more than one way.
        static byte[] Chart(string value) => Whole($"<w:p>{R("Sales")}<w:r><w:drawing><c:chart r:id=\"c\" xmlns:c=\"c\" xmlns:r=\"{Relations}\"/></w:drawing></w:r></w:p>", null, ("c", "chart", $"<c:chart xmlns:c=\"c\"><c:v>{value}</c:v></c:chart>"));
        Assert.Contains("no text differs", Assert.Single(Compared(Chart("0.3"), Chart("0.4")).Notices), StringComparison.Ordinal);
        Assert.Empty(Compared(Chart("0.3"), Chart("0.30000000000000004")).Notices);
    }

    [Fact]
    public void A_column_begins_where_any_cell_begins()
    {
        static string Cell(string inner, int span = 1) => $"<w:tc><w:tcPr><w:gridSpan w:val=\"{span}\"/></w:tcPr>{inner}</w:tc>";
        static byte[] Grid(string rows) => Made($"<w:tbl><w:tblPr/><w:tblGrid>{string.Concat(Enumerable.Repeat("<w:gridCol w:w=\"2000\"/>", 4))}</w:tblGrid>{rows}</w:tbl>" + P("End."));
        // Three cells in the first row and three in the second, which begin elsewhere.
        static byte[] Statement(int first, string amount) => Grid($"<w:tr>{Cell(P("Item"))}{Cell(P("Balances"), 2)}{Cell(P("Other"))}</w:tr><w:tr>{Cell(P("Item"))}{Cell(P("Credit"))}{Cell(P("Debit"), 2)}</w:tr><w:tr>{Cell(P("Rent"), first)}{Cell(amount)}{Cell(P(""), 3 - first)}</w:tr>");
        Assert.Contains("such as the one that says '200'", Assert.Single(Compared(Statement(1, P("100")), Statement(2, P("200"))).Notices), StringComparison.Ordinal);
        Assert.Empty(Compared(Statement(1, P("100")), Statement(1, P("200"))).Notices);
        // A picture, a code or a ticked box may stand under another one as well.
        Assert.Contains("with something in it that is no text", Assert.Single(Compared(Statement(1, $"<w:p>{Symbol}</w:p>"), Statement(2, $"<w:p>{Symbol}</w:p>")).Notices), StringComparison.Ordinal);
        // A column may be as thin as the hair by which rows differ.
        static byte[] Thin(int first, string amount) => Made($"<w:tbl><w:tblPr/><w:tblGrid><w:gridCol w:w=\"2400\"/><w:gridCol w:w=\"150\"/><w:gridCol w:w=\"400\"/><w:gridCol w:w=\"4000\"/></w:tblGrid><w:tr>{Cell(P("Item"))}{Cell(P("+"))}{Cell(P("-"))}{Cell(P("Notes"))}</w:tr><w:tr>{Cell(P("Fee"), first)}{Cell(P(amount))}{Cell(P(""), 3 - first)}</w:tr></w:tbl>" + P("End."));
        Assert.Contains("such as the one that says '2'", Assert.Single(Compared(Thin(1, "1"), Thin(2, "2")).Notices), StringComparison.Ordinal);
        Assert.Empty(Compared(Thin(1, "1"), Thin(1, "2")).Notices);
        // Amounts that do not begin where the words over them do. That the last column is a little wider changes nothing.
        static byte[] Ledger(bool isDebit, int last) => Made($"<w:tbl><w:tblPr/><w:tblGrid>{string.Concat(new[] { 2400, 300, 2100, 300, 1800, last }.Select(wide => $"<w:gridCol w:w=\"{wide}\"/>"))}</w:tblGrid><w:tr>{Cell(P("Item"))}{Cell(P("Credit"), 2)}{Cell(P("Debit"), 3)}</w:tr><w:tr>{Cell(P("Transfer"), isDebit ? 4 : 2)}{Cell(P("2,500"))}{Cell(P(""), isDebit ? 1 : 3)}</w:tr></w:tbl>" + P("End."));
        foreach (var last in new[] { 300, 301, 900 }) Assert.Contains("such as the one that says '2,500'", Assert.Single(Compared(Ledger(false, 300), Ledger(true, last)).Notices), StringComparison.Ordinal);
        Assert.Empty(Compared(Ledger(false, 300), Ledger(false, 301)).Notices);
        // The same row, divided into other cells: its words stay where they are, and nothing is taken out and put in again.
        static byte[] Divided(string row) => Grid($"<w:tr>{Cell(P("Item"), 2)}{Cell(P("Amount"), 2)}</w:tr><w:tr>{row}</w:tr><w:tr>{Cell(P("Fee"), 2)}{Cell(P("400"), 2)}</w:tr>");
        var (whole, parts) = (Divided(Cell(P("Rent"), 2) + Cell(P("200"), 2)), Divided(Cell(P("Rent")) + Cell(P("")) + Cell(P("200")) + Cell(P(""))));
        foreach (var (first, second) in new[] { (whole, parts), (parts, whole) })
        {
            var divided = Compared(first, second);
            Assert.Empty(divided.Edits);
            Assert.Empty(divided.Notices);
        }
        // In the same grid, and in the same order among the cells, an amount comes to stand under another word.
        static byte[] Under(int first) => Grid($"<w:tr>{Cell(P("Credit"), 2)}{Cell(P(""))}{Cell(P("Debit"))}</w:tr><w:tr>{Cell(P("Rent"), first)}{Cell(P("200"), 4 - first)}</w:tr>");
        Assert.Contains("such as the one that says '200'", Assert.Single(Compared(Under(2), Under(1)).Notices), StringComparison.Ordinal);
        // An amount at the right side of its cell goes to the next column when the cell is joined with the one behind it. One at the left side stays.
        foreach (var side in new[] { "right", "center", "left" })
        {
            byte[] Joined(int span) => Grid($"<w:tr>{Cell(P("Item"), 2)}{Cell(P("Credit"))}{Cell(P("Debit"))}</w:tr><w:tr>{Cell(P("Rent"), 2)}{Cell(P("200", $"<w:jc w:val=\"{side}\"/>"), span)}{(span == 1 ? Cell(P("")) : "")}</w:tr>");
            foreach (var (first, second) in new[] { (1, 2), (2, 1) })
            {
                var joined = Compared(Joined(first), Joined(second));
                Assert.Empty(joined.Edits);
                if (side == "left") Assert.Empty(joined.Notices);
                else Assert.Contains("such as the one that says '200'", Assert.Single(joined.Notices), StringComparison.Ordinal);
            }
        }
        // The same in a table whose first column has become wider as well.
        static byte[] Wider(int first, int span) => Made($"<w:tbl><w:tblPr/><w:tblGrid>{string.Concat(new[] { first, 2000, 2000 }.Select(wide => $"<w:gridCol w:w=\"{wide}\"/>"))}</w:tblGrid><w:tr>{Cell(P("Item"))}{Cell(P("Credit"))}{Cell(P("Debit"))}</w:tr><w:tr>{Cell(P("Rent"))}{Cell(P("200", "<w:jc w:val=\"right\"/>"), span)}{(span == 1 ? Cell(P("")) : "")}</w:tr></w:tbl>" + P("End."));
        Assert.Contains("such as the one that says '200'", Assert.Single(Compared(Wider(2000, 1), Wider(2600, 2)).Notices), StringComparison.Ordinal);
        Assert.Empty(Compared(Wider(2000, 1), Wider(2600, 1)).Notices);
        // An amount in the middle of a cell over several columns stands under another one of them. A title there only goes along.
        static byte[] Centred(int first, int second, string text, string side = "center", int transfers = 0)
        {
            const string middle = "<w:jc w:val=\"center\"/>";
            return Made($"<w:tbl><w:tblPr/><w:tblGrid>{string.Concat(new[] { first, second, 1200, 1200, 1500 }.Select(wide => $"<w:gridCol w:w=\"{wide}\"/>"))}</w:tblGrid>{string.Concat(Enumerable.Range(0, transfers).Select(i => $"<w:tr>{Cell(P($"Transfer {i}"))}{Cell(P(""))}{Cell(P("Paid"), 2)}{Cell(P($"R{i}"))}</w:tr>"))}<w:tr>{Cell(P("Item"))}{Cell(P(""))}{Cell(P("Credit", $"<w:jc w:val=\"{side}\"/>"))}{Cell(P("Debit", $"<w:jc w:val=\"{side}\"/>"))}{Cell(P("Reference"))}</w:tr><w:tr>{Cell(P("Rent"))}{Cell(P(text, middle), 4)}</w:tr></w:tbl>" + P("End."));
        }
        foreach (var (side, text, transfers) in new[] { ("center", "200", 0), ("right", "200", 0), ("left", "200", 0), ("center", "X", 0), ("right", "X", 0), ("center", "200", 200), ("center", "X", 200) })
            Assert.Contains($"such as the one that says '{text}'", Assert.Single(Compared(Centred(1800, 2700, text, side, transfers), Centred(4200, 300, text, side, transfers)).Notices), StringComparison.Ordinal);
        // The year over two columns only goes along with them, and the month over all of them.
        static byte[] Years(int first, int second) => Made($"<w:tbl><w:tblPr/><w:tblGrid>{string.Concat(new[] { first, second, 1200, 1200, 1200 }.Select(wide => $"<w:gridCol w:w=\"{wide}\"/>"))}</w:tblGrid><w:tr>{Cell(P("January 2027", "<w:jc w:val=\"center\"/>"), 5)}</w:tr><w:tr>{Cell(P(""))}{Cell(P("2026", "<w:jc w:val=\"center\"/>"), 2)}{Cell(P("2027", "<w:jc w:val=\"center\"/>"), 2)}</w:tr><w:tr>{Cell(P("Item"))}{Cell(P("Credit"))}{Cell(P("Debit"))}{Cell(P("Credit"))}{Cell(P("Debit"))}</w:tr></w:tbl>" + P("End."));
        foreach (var (first, second) in new[] { (2000, 1500), (3600, 1200), (1200, 2400) })
        {
            Assert.Empty(Compared(Years(2000, 1200), Years(first, second)).Notices);
            Assert.Empty(Compared(Years(first, second), Years(2000, 1200)).Notices);
        }
        // There the line with the date reaches over one more cell, in which nothing stands. Every word begins or ends where it did.
        static byte[] Dated(int first, int span)
        {
            const string right = "<w:jc w:val=\"right\"/>";
            return Made($"<w:tbl><w:tblPr/><w:tblGrid>{string.Concat(new[] { first, 2000, 2000 }.Select(wide => $"<w:gridCol w:w=\"{wide}\"/>"))}</w:tblGrid><w:tr>{Cell(P("Item"))}{Cell(P("Credit", right))}{Cell(P("Debit", right))}</w:tr><w:tr>{Cell(P("15 January"), span)}{(span == 1 ? Cell(P("")) : "")}{Cell(P(""))}</w:tr><w:tr>{Cell(P("Rent"))}{Cell(P(""))}{Cell(P("200", right))}</w:tr></w:tbl>" + P("End."));
        }
        foreach (var (wide, span) in new[] { (2600, 2), (2600, 1), (2000, 2) })
        {
            Assert.Empty(Compared(Dated(2000, 1), Dated(wide, span)).Notices);
            Assert.Empty(Compared(Dated(wide, span), Dated(2000, 1)).Notices);
        }
        // An amount at the right side comes into a cell that was empty and has its words at the left, over two columns.
        static byte[] Filled(string side, string amount) => Grid($"<w:tr>{Cell(P("Item"), 2)}{Cell(P("Credit"))}{Cell(P("Debit"))}</w:tr><w:tr>{Cell(P("Rent"), 2)}{Cell(P(amount, side), 2)}</w:tr>");
        Assert.Contains("such as the one that says '200'", Assert.Single(Compared(Filled("", ""), Filled("<w:jc w:val=\"right\"/>", "200")).Notices), StringComparison.Ordinal);
        Assert.Empty(Compared(Filled("", ""), Filled("", "200")).Notices);
        // A cell without words begins a hair before the word over the amounts, and only in the older file.
        static byte[] Compact(bool isDebit, int gap) => Made($"<w:tbl><w:tblPr/><w:tblGrid>{string.Concat(new[] { 2320, gap, 1700, 1700, 1300 }.Select(wide => $"<w:gridCol w:w=\"{wide}\"/>"))}</w:tblGrid><w:tr>{Cell(P("Item"), 2)}{Cell(P("Credit"))}{Cell(P("Debit"))}{Cell(P("Note"))}</w:tr><w:tr>{Cell(P("Transfer"))}{Cell(P(""), isDebit ? 2 : 1)}{Cell(P("2,500"))}{Cell(P(""), isDebit ? 1 : 2)}</w:tr></w:tbl>" + P("End."));
        foreach (var gap in new[] { 140, 160 })
            foreach (var (first, second) in new[] { (false, true), (true, false) })
                Assert.Contains("such as the one that says '2,500'", Assert.Single(Compared(Compact(first, gap), Compact(second, gap)).Notices), StringComparison.Ordinal);
        // The same grid, and the first column is wider in every row: nothing stands under another word.
        static byte[] Two(int first) => Grid(string.Concat(new[] { "Item|Amount", "Rent|200", "Deposit|400" }.Select(row => $"<w:tr>{Cell(P(row.Split('|')[0]), first)}{Cell(P(row.Split('|')[1]), 4 - first)}</w:tr>")));
        Assert.Empty(Compared(Two(1), Two(3)).Notices);
        // A row without a word moves nothing that somebody reads, also where it divides a column.
        static byte[] Spaced(params int[] spans) => Made($"<w:tbl><w:tblPr/><w:tblGrid><w:gridCol w:w=\"2000\"/><w:gridCol w:w=\"100\"/><w:gridCol w:w=\"2000\"/><w:gridCol w:w=\"100\"/></w:tblGrid><w:tr>{Cell(P("Item"), 2)}{Cell(P("Amount"), 2)}</w:tr><w:tr>{Cell(P("Fee"), 2)}{Cell(P("200"), 2)}</w:tr><w:tr>{string.Concat(spans.Select(span => Cell(P(""), span)))}</w:tr></w:tbl>" + P("End."));
        Assert.Empty(Compared(Spaced(1, 1, 2), Spaced(2, 1, 1)).Notices);
        // A row that is gone divides nothing.
        var live = $"<w:tr>{Cell(P("Item"), 3)}{Cell(P("Charge"))}</w:tr><w:tr>{Cell(P("Rent"), 3)}{Cell(P("200"))}</w:tr>";
        var gone = "<w:tr><w:trPr><w:del w:id=\"1\" w:author=\"Other\"/></w:trPr>" + string.Concat(Enumerable.Repeat(Cell("<w:p/>"), 4)) + "</w:tr>";
        Assert.Empty(Compared(Grid(gone + live), Grid(live)).Notices);
    }

    [Fact]
    public void A_formula_is_what_Word_shows()
    {
        static string Said(string text) => $"<m:r><m:t>{text}</m:t></m:r>";
        static byte[] With(string inner) => Made($"<w:p><m:oMath xmlns:m=\"http://schemas.openxmlformats.org/officeDocument/2006/math\">{inner}</m:oMath></w:p>");
        static string Root(string says) => $"<m:rad><m:radPr>{says}</m:radPr><m:deg>{Said("3")}</m:deg><m:e>{Said("8")}</m:e></m:rad>";
        static string Half(string says = "") => $"<m:f>{says}<m:num>{Said("1")}</m:num><m:den>{Said("2")}</m:den></m:f>";
        static string Lines(string says) => $"<m:d><m:dPr>{says}</m:dPr><m:e>{Said("x")}</m:e></m:d>";
        (string, string)[] others = [(Root("<m:degHide m:val=\"0\"/>"), Root("<m:degHide m:val=\"1\"/>")), (Half(), Said("f(num(1)den(2))")), (Half(), Half("<m:fPr><m:type m:val=\"noBar\"/></m:fPr>")), (Lines(""), Lines("<m:begChr m:val=\"|\"/><m:endChr m:val=\"|\"/>"))];
        foreach (var (one, other) in others) Assert.Contains("no text differs", Assert.Single(Compared(With(one), With(other)).Notices), StringComparison.Ordinal);
        (string, string)[] same =
        [
            (Root("<m:degHide m:val=\"1\"/>"), Root("<m:degHide m:val=\"on\"/>")), (Root("<m:degHide/>"), $"<m:rad><m:deg/><m:e>{Said("8")}</m:e></m:rad>"), (Half(), Half("<m:fPr><m:type m:val=\"bar\"/></m:fPr>")),
            (Lines(""), Lines("<m:begChr m:val=\"(\"/>")), (Said("12"), Said("1") + "<w:del w:id=\"5\" w:author=\"Other\">" + Said("7") + "</w:del>" + Said("2")),
        ];
        foreach (var (one, other) in same) Assert.Empty(Compared(With(one), With(other)).Notices);
    }

    [Fact]
    public void A_link_is_its_goal_and_the_words_one_clicks_on()
    {
        const string There = "https://example.org/pay";
        static byte[] With(string inner, string target = There) => Made($"<w:p>{inner}</w:p>" + Named("Rent", 1) + Named("Deposit", 2), links: $"<Relationship Id=\"x\" Type=\"{Relations}/hyperlink\" Target=\"{target}\" TargetMode=\"External\"/>");
        static string Named(string name, int id, string text = "") => $"<w:p><w:bookmarkStart w:id=\"{id}\" w:name=\"{name}\"/>{R(text.Length > 0 ? text : name)}<w:bookmarkEnd w:id=\"{id}\"/></w:p>";
        static string Out(string inner) => $"<w:hyperlink r:id=\"x\" xmlns:r=\"{Relations}\">{inner}</w:hyperlink>";
        static string Within(string place) => $"<w:hyperlink w:anchor=\"{place}\">{R("the schedule")}</w:hyperlink>";
        static string Field(string code) => $"<w:fldSimple w:instr=\" HYPERLINK {code.Replace("\"", "&quot;", StringComparison.Ordinal)} \">{R("the schedule")}</w:fldSimple>";
        static string Only(byte[] older, byte[] newer) => Assert.Single(Compared(older, newer).Notices);
        // Another word is the link, with the same address.
        Assert.Contains("something else in paragraph 1 is the link", Only(With(Out(R("Rent")) + R(" or Deposit")), With(R("Rent or ") + Out(R("Deposit")))), StringComparison.Ordinal);
        Assert.Empty(Compared(With(Out(R("Rent")) + R(" or Deposit")), With(Out(R("Re")) + Out(R("nt")) + R(" or Deposit"))).Notices);
        Assert.Contains("something else in paragraph 1 is the link", Only(With(Out(R("Rent or Deposit"))), With(R("Rent or ") + Out(R("Deposit")))), StringComparison.Ordinal);
        Assert.Empty(Compared(With(Out(R("Rent ")) + R("or Deposit")), With(Out(R("Rent")) + R(" or Deposit"))).Notices); // a space more or less
        // A place in the file whose words are an address is still a place.
        static byte[] Terms(string link) => Made($"<w:p>{link}</w:p>" + Named("Terms", 1, There), links: $"<Relationship Id=\"x\" Type=\"{Relations}/hyperlink\" Target=\"{There}\" TargetMode=\"External\"/>");
        Assert.Contains($"leads to '{There}', and in the other file to the place '{There}'", Only(Terms(Out(R("the schedule"))), Terms(Within("Terms"))), StringComparison.Ordinal);
        // An address says something else with a stroke at its end, unless it is that of a server alone.
        Assert.Contains("leads to", Only(With(Out(R("Pay")), There + "?account=A"), With(Out(R("Pay")), There + "?account=A/")), StringComparison.Ordinal);
        Assert.Contains("leads to", Only(With(Out(R("Pay")), "https://example.org?account=A"), With(Out(R("Pay")), "https://example.org?account=A/")), StringComparison.Ordinal);
        Assert.Empty(Compared(With(Out(R("Pay")), "https://example.org"), With(Out(R("Pay")), "https://example.org/")).Notices);
        // An address that is too long for a notice is compared as a whole, and the notice shows where it differs.
        const string Long = There + "?ref=xxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx&amp;account=";
        var account = Only(With(Out(R("Pay")), Long + "111"), With(Out(R("Pay")), Long + "222"));
        Assert.Contains("account=111'", account, StringComparison.Ordinal);
        Assert.Contains("account=222'", account, StringComparison.Ordinal);
        // A sign may be a link, and a place in the file the goal of one.
        Assert.Contains("leads to", Only(With(Out(Symbol)), With(Out(Symbol), There + "2")), StringComparison.Ordinal);
        Assert.Contains("leads to the place 'Rent', and in the other file to the place 'Deposit'", Only(With(Within("Rent")), With(Within("Deposit"))), StringComparison.Ordinal);
        Assert.Contains("leads to", Only(With(Field($"\"{There}\" \\l \"rent\"")), With(Field($"\"{There}\" \\l \"deposit\""))), StringComparison.Ordinal);
        Assert.Empty(Compared(With(Within("Rent")), With(Field("\\l \"Rent\""))).Notices);
        // Word names such places anew whenever it makes a list of contents.
        static byte[] Contents(string name) => Made($"<w:p>{Within(name)}</w:p>" + Named(name, 3, "Delivery"));
        Assert.Empty(Compared(Contents("_Toc111"), Contents("_Toc222")).Notices);
        Assert.Empty(Compared(Contents("_Toc111"), Made(P("the schedule") + P("Delivery"))).Notices);
        Assert.Contains("the other file has none there", Only(Contents("Here"), Made(P("the schedule") + P("Delivery"))), StringComparison.Ordinal);
        // Where both files say where such a place is, the words that lead there have to be the same.
        static string Jump(string words) => $"<w:hyperlink w:anchor=\"_Ref123\">{R(words)}</w:hyperlink>";
        static byte[] Meant(string inner) => Made($"<w:p>{inner}</w:p>" + Named("_Ref123", 1, "Terms"));
        Assert.Contains("something else in paragraph 1 is the link to the place 'Terms'", Only(Meant(Jump("Rent") + R(" or Deposit")), Meant(R("Rent or ") + Jump("Deposit"))), StringComparison.Ordinal);
        // Two places say the same, and the link leads to the other one.
        static byte[] Accounts(string place, string other = "_Ref222") => Made($"<w:p><w:hyperlink w:anchor=\"{place}\">{R("Pay here")}</w:hyperlink></w:p>" + P("Schedule A") + Named("First", 1, "Payment details") + P("Account 111") + P("Schedule B") + Named(other, 2, "Payment details") + P("Account 222"));
        foreach (var other in new[] { "Second", "_Ref222" }) Assert.Contains("leads to another place in the other file, which says the same: 'Payment details'", Only(Accounts("First"), Accounts(other, other)), StringComparison.Ordinal);
        Assert.Empty(Compared(Accounts("_Ref222"), Accounts("_Ref333", "_Ref333")).Notices);
        // Two words that lead to two places, and then both to a third one: what stood there as two links is one now.
        static byte[] Choice(string first, string second, string between) => Made($"<w:p><w:hyperlink w:anchor=\"{first}\">{R("Rent")}</w:hyperlink>{R(between)}<w:hyperlink w:anchor=\"{second}\">{R("Deposit")}</w:hyperlink></w:p>" + Named("_Ref1", 1, "Payment details") + P("Account 111") + Named("_Ref2", 2, "Payment details") + P("Account 222") + Named("_Ref3", 3, "Escrow account") + P("Account 333"));
        foreach (var between in new[] { "    ", " or " })
        {
            Assert.Contains("leads to the place 'Payment details', and in the other file to the place 'Escrow account'", Only(Choice("_Ref1", "_Ref2", between), Choice("_Ref3", "_Ref3", between)), StringComparison.Ordinal);
            Assert.Contains("leads to the place 'Escrow account', and in the other file to the place 'Payment details'", Only(Choice("_Ref3", "_Ref3", between), Choice("_Ref1", "_Ref2", between)), StringComparison.Ordinal);
            Assert.Empty(Compared(Choice("_Ref1", "_Ref2", between), Choice("_Ref1", "_Ref2", between)).Notices);
            Assert.Contains("leads to the place '_Ref8'", Compared(Choice("_Ref8", "_Ref9", between), Choice("_Ref1", "_Ref2", between)).Notices[0], StringComparison.Ordinal); // there is no such place in the older file
        }
        // A cross-reference that somebody has made is part of the text. Those in a list of contents come and go with it.
        static byte[] Refers(string name, bool isLink) => Made($"<w:p>{R("See ")}{(isLink ? $"<w:hyperlink w:anchor=\"{name}\">{R("clause 5")}</w:hyperlink>" : R("clause 5"))}</w:p>" + Named(name, 1, "Termination"));
        foreach (var isOld in new[] { true, false })
        {
            Assert.Contains("the place 'Termination'", Only(Refers("_Ref5", isOld), Refers("_Ref5", !isOld)), StringComparison.Ordinal);
            Assert.Empty(Compared(Refers("_Toc5", isOld), Refers("_Toc5", !isOld)).Notices);
        }
        // A sign that is a link stands beside an address with the same goal.
        Assert.Equal(WordProblemKind.Link, Assert.Single(Notices(With(Out(Symbol) + Out(R("example.org/pay"))), new WordEdit.Replace(1, "elsewhere.org/pay"))).Kind);
        // Words beside an address are no words of the link.
        foreach (var (before, after) in new[] { ("", " by Friday"), ("Here: ", "") })
            Assert.Empty(Notices(With(Out(R(There))), new WordEdit.Replace(1, before + There + after)));
        Assert.Equal(WordProblemKind.Link, Assert.Single(Notices(With(Out(R(There))), new WordEdit.Replace(1, There + "2"))).Kind);
        // Of two links with one goal, each is asked for itself: the first one says another address now.
        var two = With(Out(R(There)) + R(" and ") + Out(R("Details")));
        Assert.Equal(0, Assert.Single(Notices(two, new WordEdit.Replace(1, There + "2") { Old = There }, new WordEdit.Replace(1, There) { Old = "Details" })).Edit);
        Assert.Empty(Notices(two, new WordEdit.Replace(1, "More") { Old = "Details" }));
    }

    [Fact]
    public void Many_links_in_one_paragraph_take_little_time()
    {
        static byte[] With(int count, string last) => Made($"<w:p>{string.Concat(Enumerable.Range(0, count).Select(i => $"<w:hyperlink r:id=\"x\" xmlns:r=\"{Relations}\">{R("https://example.org")}</w:hyperlink>{R(", ")}"))}{R(last)}</w:p>", links: $"<Relationship Id=\"x\" Type=\"{Relations}/hyperlink\" Target=\"https://example.org\" TargetMode=\"External\"/>");
        var (older, newer) = (With(6_000, "One."), With(6_000, "Two."));
        var watch = Stopwatch.StartNew();
        var comparison = Compared(older, newer);
        Assert.Empty(comparison.Notices);
        Assert.Empty(Assert.IsType<WordReviseResult.Done>(Open(older).Revise(comparison.Edits, By)).Notices);
        Assert.Empty(Compared(older, older).Notices);
        // One of them that has other words now is told of once.
        Assert.Single(Notices(older, new WordEdit.Replace(1, "https://example.com") { Old = "https://example.org", At = 6_300 }));
        Assert.True(watch.Elapsed < Printing.Patience(10), $"It took {watch.Elapsed}.");
    }

    [Fact]
    public void A_heading_that_became_a_paragraph_is_changed_where_it_differs()
    {
        static byte[] With(string amount, bool isHeading) => Made(P($"Pay {amount} within fourteen days.", isHeading ? "<w:outlineLvl w:val=\"0\"/>" : "") + P("End."));
        var comparison = Compared(With("100", false), With("200", true));
        Assert.Equal("Pay 200 within fourteen days.", Assert.IsType<WordEdit.Replace>(Assert.Single(comparison.Edits)).Text);
        Assert.Equal(["100", "200"], Revised(With("100", false), [.. comparison.Edits]).Changes.Select(one => one.Text).Order());
        // What has little in common is another paragraph.
        Assert.Equal(2, Compared(Made(P("Delivery of goods", "<w:outlineLvl w:val=\"0\"/>") + P("End.")), Made(P("The price is fixed.") + P("End."))).Edits.Count);
    }
}
