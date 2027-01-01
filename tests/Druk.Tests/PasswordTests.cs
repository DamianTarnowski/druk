using System.Text;
using System.Text.RegularExpressions;
using static Druk.Tests.Printing;

namespace Druk.Tests;

/// <summary>Files that open with a password. Whether other programs open them is for the judges to say.</summary>
public class PasswordTests
{
    private static byte[] Locked(Document document, string password) => document.Print(new() { Password = password }).Bytes;

    [Fact]
    public void Nothing_that_a_file_says_can_be_read_without_the_password()
    {
        var document = Document("Tajemnica przedsiębiorstwa") with { Title = "Tytul", Author = "Autorka", Attachments = [new("lista.txt", "text/plain", "sekret"u8.ToArray()) { Modified = new(2026, 5, 6, 7, 8, 9, TimeSpan.Zero) }] };
        var open = Encoding.Latin1.GetString(document.Print().Bytes);
        var locked = Encoding.Latin1.GetString(Locked(document, "hasło"));
        Assert.Contains("D:2026", open);
        foreach (var secret in new[] { "Tytul", "Autorka", "D:2026", "sekret", "xpacket", "hasło" }) Assert.DoesNotContain(secret, locked);
        Assert.Contains("/Encrypt ", locked);
        Assert.DoesNotContain("/Encrypt ", open);
    }

    [Fact]
    public void The_same_password_gives_the_same_file_and_another_one_shares_nothing_with_it()
    {
        byte[] first = Locked(Document("a"), "jedno"), again = Locked(Document("a"), "jedno"), other = Locked(Document("a"), "drugie"), text = Locked(Document("b"), "jedno");
        Assert.Equal(first, again);
        foreach (var file in new[] { other, text })
            foreach (var key in new[] { "U", "O", "UE", "OE", "Perms" }) Assert.NotEqual(Entry(first, key), Entry(file, key));

        static string Entry(byte[] file, string key) => Regex.Match(Encoding.Latin1.GetString(file), $@"/{key} <([0-9A-F]+)>").Groups[1].Value;
    }

    [Fact]
    public void Every_stream_is_encrypted_on_its_own()
    {
        var file = Locked(Document("Ala ma kota"), "zażółć GĘŚLĄ");
        var text = Encoding.Latin1.GetString(file);
        var streams = Regex.Matches(text, @"(\d+) 0 obj\n<<((?:(?!stream\n).)*)/Length (\d+)>>\nstream\n", RegexOptions.Singleline).Where(match => !match.Value.Contains("/XRef")).ToArray();
        Assert.True(streams.Length > 4);
        Assert.All(streams, stream => Assert.Equal(0, int.Parse(stream.Groups[3].Value) % 16));
        Assert.Equal(streams.Length, streams.Select(stream => text.Substring(stream.Index + stream.Length, 16)).Distinct().Count());
        var id = Regex.Match(text, "/ID \\[<([0-9A-F]+)>").Groups[1].Value;
        Assert.Equal(32, id.Length);
    }

    /// <summary>A string in the dictionary of a stream would have to be encrypted by itself. There is none, whatever is in the document.</summary>
    [Fact]
    public void No_text_stands_open_in_front_of_a_stream()
    {
        foreach (var (_, document) in FileTests.Samples())
            foreach (Match stream in Regex.Matches(Encoding.Latin1.GetString(Locked(document with { Attachments = [] }, "a")), @" 0 obj\n<<([ -~]*)>>\nstream\n"))
                if (!stream.Value.Contains("/XRef")) Assert.DoesNotMatch(@"\(|(?<!<)<(?!<)", stream.Groups[1].Value);
    }

    [Theory]
    [InlineData("")]
    [InlineData("a\tb")]
    [InlineData("a\u00A0b")]
    [InlineData("ﬁ")]
    [InlineData("a\u0301")]
    [InlineData("\uD800")]
    [InlineData("😀")]
    public void A_password_that_programs_could_read_in_two_ways_is_refused(string password) =>
        Assert.Equal(DocumentRejection.WrongPassword, Assert.IsType<PdfResult.Rejected>(Document("a").ToPdf(new() { Password = password })).Reason);

    [Fact]
    public void A_password_has_its_limit_and_PDF_A_has_none()
    {
        Assert.NotEmpty(Locked(Document("a"), new('a', 127)));
        Assert.Equal(DocumentRejection.WrongPassword, Assert.IsType<PdfResult.Rejected>(Document("a").ToPdf(new() { Password = new('a', 128) })).Reason);
        Assert.Equal(DocumentRejection.WrongPassword, Assert.IsType<PdfResult.Rejected>(Document("a").ToPdf(new() { Password = new('ą', 64) })).Reason);
        foreach (var standard in Enum.GetValues<PdfStandard>().Where(standard => standard != PdfStandard.Pdf17))
            Assert.Equal(DocumentRejection.WrongPassword, Assert.IsType<PdfResult.Rejected>(Document("a").ToPdf(new() { Password = "a", Standard = standard })).Reason);
    }

    [Fact]
    public void Options_do_not_say_the_password() => Assert.DoesNotContain("tajne", new PdfOptions { Password = "tajne" }.ToString());
}
