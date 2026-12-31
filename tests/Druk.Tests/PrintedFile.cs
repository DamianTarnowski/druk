using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace Druk.Tests;

/// <summary>Reads back what Druk wrote: objects, and on each page the text with its place. It knows only the kind of file Druk makes.</summary>
internal sealed partial class PrintedFile
{
    public sealed record Piece(string Text, double X, double Top, double Size, string Font, double Width);

    private readonly byte[] _file;
    private readonly Dictionary<int, (int Kind, int A, int B)> _places = [];
    private readonly Dictionary<int, string> _packed = [];

    public PrintedFile(byte[] file)
    {
        _file = file;
        var tail = Encoding.Latin1.GetString(file, Math.Max(0, file.Length - 60), Math.Min(60, file.Length));
        var start = int.Parse(StartXref().Match(tail).Groups[1].Value, CultureInfo.InvariantCulture);
        var (dictionary, data) = StreamAt(start);
        Trailer = dictionary;
        // Three columns of 1, 4 and 2 bytes, each row as differences from the one above.
        var widths = Regex.Match(dictionary, @"/W \[(\d+) (\d+) (\d+)\]").Groups.Values.Skip(1).Select(group => int.Parse(group.Value, CultureInfo.InvariantCulture)).ToArray();
        var length = widths.Sum();
        var row = new byte[length];
        for (var number = 0; (number + 1) * (length + 1) <= data.Length; number++)
        {
            Assert.Equal(2, data[number * (length + 1)]);
            for (var i = 0; i < length; i++) row[i] += data[number * (length + 1) + 1 + i];
            int Column(int index) => row.AsSpan(widths.Take(index).Sum(), widths[index]).ToArray().Aggregate(0, (sum, value) => sum << 8 | value);
            _places[number] = (Column(0), Column(1), Column(2));
        }
        foreach (var (number, (kind, holder, index)) in _places)
        {
            if (kind != 2) continue;
            var (box, content) = StreamAt(_places[holder].A);
            var first = Int(box, "First");
            var text = Encoding.Latin1.GetString(content);
            var heads = text[..first].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            Assert.Equal(number, int.Parse(heads[2 * index], CultureInfo.InvariantCulture));
            var from = first + int.Parse(heads[2 * index + 1], CultureInfo.InvariantCulture);
            var to = 2 * index + 3 < heads.Length ? first + int.Parse(heads[2 * index + 3], CultureInfo.InvariantCulture) : text.Length;
            _packed[number] = text[from..to];
        }
        var root = Object(Reference(Trailer, "Root"));
        Root = root;
        Pages = [.. References(Object(Reference(root, "Pages")), "Kids")];
    }

    public string Trailer { get; }

    public string Root { get; }

    public List<int> Pages { get; }

    public IEnumerable<int> Numbers => _places.Where(place => place.Value.Kind != 0).Select(place => place.Key);

    public string Object(int number) => _places[number] is (1, var at, _) ? DictionaryAt(at).Text : _packed[number];

    public byte[] Stream(int number) => StreamAt(_places[number].A).Data;

    public static int Reference(string dictionary, string key) => int.Parse(Regex.Match(dictionary, $@"/{key} (\d+) 0 R").Groups[1].Value, CultureInfo.InvariantCulture);

    public static IEnumerable<int> References(string dictionary, string key) =>
        Regex.Matches(Regex.Match(dictionary, $@"/{key} \[([^\]]*)\]").Groups[1].Value, @"(\d+) 0 R").Select(match => int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture));

    private static int Int(string dictionary, string key) => int.Parse(Regex.Match(dictionary, $@"/{key} (\d+)").Groups[1].Value, CultureInfo.InvariantCulture);

    /// <summary>Text of a page as the pieces it was drawn in, from the first drawn.</summary>
    public List<Piece> Text(int page)
    {
        var dictionary = Object(Pages[page - 1]);
        var height = double.Parse(Regex.Match(dictionary, @"/MediaBox \[0 0 \S+ ([\d.]+)\]").Groups[1].Value, CultureInfo.InvariantCulture);
        var resources = Object(Reference(dictionary, "Resources"));
        var operations = Encoding.Latin1.GetString(Stream(Reference(dictionary, "Contents")));
        var pieces = new List<Piece>();
        var (font, size) = ("", 0.0);
        foreach (Match match in Shown().Matches(operations))
        {
            if (match.Groups["font"].Success)
            {
                (font, size) = (match.Groups["font"].Value, double.Parse(match.Groups["size"].Value, CultureInfo.InvariantCulture));
                continue;
            }
            var (characters, widths, name) = Font(Reference(resources, font));
            var text = new StringBuilder();
            double width = 0;
            foreach (Match part in Regex.Matches(match.Groups["show"].Value, @"<([0-9A-Fa-f]*)>|(-?[\d.]+)"))
            {
                if (part.Groups[2].Success) width -= double.Parse(part.Groups[2].Value, CultureInfo.InvariantCulture) * size / 1000;
                for (var i = 0; i < part.Groups[1].Length; i += 4)
                {
                    var slot = Convert.ToInt32(part.Groups[1].Value.Substring(i, 4), 16);
                    text.Append(characters[slot]);
                    width += widths[slot - 1] * size / 1000;
                }
            }
            pieces.Add(new(text.ToString(), double.Parse(match.Groups["x"].Value, CultureInfo.InvariantCulture), height - double.Parse(match.Groups["y"].Value, CultureInfo.InvariantCulture), size, name, width));
        }
        return pieces;
    }

    /// <summary>Lines of a page from the top: pieces with the same baseline put together from the left.</summary>
    public List<string> Lines(int page) =>
        [.. Text(page).GroupBy(piece => Math.Round(piece.Top, 1)).OrderBy(group => group.Key).Select(group => string.Concat(group.OrderBy(piece => piece.X).Select(piece => piece.Text)))];

    /// <summary>An element of the structure with what is read in it: other elements and pieces of text, in their order.</summary>
    public sealed record Element(string Kind, string Dictionary, List<object> Kids)
    {
        /// <summary>The tree as text, such as <c>Document(H1'Title' P'Words')</c>.</summary>
        public override string ToString() => Kind + (Kids.Count == 1 && Kids[0] is string text ? $"'{text}'" : Kids.Count == 0 ? "" : $"({string.Join(' ', Kids.Select(kid => kid is string said ? $"'{said}'" : kid.ToString()))})");

        public string Text => string.Concat(Kids.Select(kid => kid as string ?? ((Element)kid).Text));

        public IEnumerable<Element> All => Kids.OfType<Element>().SelectMany(kid => kid.All).Prepend(this);
    }

    /// <summary>The structure from its root, checked on the way: everything on a page belongs to one element or is said not to be read, and both sides agree about it.</summary>
    public Element Structure()
    {
        Assert.Contains("/MarkInfo <</Marked true>>", Root);
        var root = Object(Reference(Root, "StructTreeRoot"));
        var parents = Regex.Matches(Object(Reference(root, "ParentTree")), @"(\d+) (\d+) 0 R").ToDictionary(match => int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture), match => int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture));
        Assert.Equal(parents.Count, Int(root, "ParentTreeNextKey"));
        var pieces = new Dictionary<(int Page, int Number), string>();
        for (var i = 0; i < Pages.Count; i++)
        {
            var page = Object(Pages[i]);
            Assert.Contains("/Tabs /S", page);
            var found = Marked(page);
            foreach (var (number, text) in found) pieces.Add((Pages[i], number), text);
            Assert.Equal(found.Count, Regex.Matches(Object(parents[Int(page, "StructParents")]), " 0 R").Count);
        }
        var seen = new HashSet<(int, int)>();
        var links = new HashSet<int>();
        var tree = Read(Reference(root, "K"), Reference(Root, "StructTreeRoot"));
        Assert.Equal(pieces.Count, seen.Count);
        Assert.Equal(Pages.SelectMany(page => References(Object(page), "Annots")).Order(), links.Order());
        return tree;

        Element Read(int number, int parent)
        {
            var text = Object(number);
            Assert.Equal(parent, Reference(text, "P"));
            var kids = new List<object>();
            var page = text.Contains("/Pg ") ? Reference(text, "Pg") : 0;
            var list = Regex.Match(text, @"/K (\[(?<all>.*?)\]|(?<all>\d+ 0 R|\d+|<<.*?>>))(?= /|>>$)");
            foreach (Match kid in Regex.Matches(list.Groups["all"].Value, @"<</Type /(?<kind>\w+) /Pg (?<page>\d+) 0 R /\w+ (?<number>\d+)( 0 R)?>>|(?<element>\d+) 0 R|(?<piece>\d+)"))
            {
                int Group(string name) => int.Parse(kid.Groups[name].Value, CultureInfo.InvariantCulture);
                if (kid.Groups["element"].Success) kids.Add(Read(Group("element"), number));
                else if (kid.Groups["kind"].Value == "OBJR")
                {
                    var link = Object(Group("number"));
                    Assert.Contains("/Contents ", link);
                    Assert.Equal(number, parents[Int(link, "StructParent")]);
                    Assert.True(links.Add(Group("number")));
                }
                else
                {
                    var place = kid.Groups["piece"].Success ? (page, Group("piece")) : (Group("page"), Group("number"));
                    Assert.True(seen.Add(place));
                    Assert.Equal(number, int.Parse(Regex.Matches(Object(parents[Int(Object(place.Item1), "StructParents")]), @"(\d+) 0 R")[place.Item2].Groups[1].Value, CultureInfo.InvariantCulture));
                    if (kids.Count > 0 && kids[^1] is string before) kids[^1] = before + pieces[place];
                    else kids.Add(pieces[place]);
                }
            }
            return new(Regex.Match(text, @"^<</S /(\w+)").Groups[1].Value, text, kids);
        }
    }

    /// <summary>What the marked pieces of a page say. Fails when anything is drawn outside them or one stands in another.</summary>
    private Dictionary<int, string> Marked(string page)
    {
        var resources = Object(Reference(page, "Resources"));
        var pieces = new Dictionary<int, string>();
        string font = "", open = "";
        foreach (Match match in Regex.Matches(Encoding.Latin1.GetString(Stream(Reference(page, "Contents"))), @"/(?<tag>\w+) <<(?<about>[^>]*)>> BDC|(?<end>\bEMC\b)|/(?<font>F\d+) \S+ Tf|\[(?<show>[^\]]*)\] TJ|(?<paint>\b(f|S|s|Do)\b)"))
        {
            if (match.Groups["tag"].Success)
            {
                Assert.Equal("", open);
                open = match.Groups["about"].Value;
                if (open.StartsWith("/MCID ", StringComparison.Ordinal)) pieces.Add(int.Parse(open[6..], CultureInfo.InvariantCulture), "");
                else Assert.Equal("Artifact", match.Groups["tag"].Value);
            }
            else if (match.Groups["end"].Success)
            {
                Assert.NotEqual("", open);
                open = "";
            }
            else if (match.Groups["font"].Success) font = match.Groups["font"].Value;
            else
            {
                Assert.NotEqual("", open);
                if (!match.Groups["show"].Success || !open.StartsWith("/MCID ", StringComparison.Ordinal)) continue;
                var characters = Font(Reference(resources, font)).Characters;
                pieces[int.Parse(open[6..], CultureInfo.InvariantCulture)] += string.Concat(Regex.Matches(match.Groups["show"].Value, "<([0-9A-F]*)>").SelectMany(part => part.Groups[1].Value.Chunk(4)).Select(slot => characters[Convert.ToInt32(new(slot), 16)]));
            }
        }
        Assert.Equal("", open);
        return pieces;
    }

    private readonly Dictionary<int, (Dictionary<int, string>, double[], string)> _fonts = [];

    private (Dictionary<int, string> Characters, double[] Widths, string Name) Font(int number)
    {
        if (_fonts.TryGetValue(number, out var known)) return known;
        var font = Object(number);
        var map = Encoding.Latin1.GetString(Stream(Reference(font, "ToUnicode")));
        var characters = Regex.Matches(map, @"^<([0-9A-Fa-f]{4})> <([0-9A-Fa-f]+)>$", RegexOptions.Multiline)
            .Where(match => map.LastIndexOf("beginbfchar", match.Index, StringComparison.Ordinal) > map.LastIndexOf("endbfchar", match.Index, StringComparison.Ordinal))
            .ToDictionary(match => Convert.ToInt32(match.Groups[1].Value, 16), match => Encoding.BigEndianUnicode.GetString(Convert.FromHexString(match.Groups[2].Value)));
        var descendant = Object(References(font, "DescendantFonts").Single());
        var widths = Regex.Match(descendant, @"/W \[1 \[([^\]]*)\]").Groups[1].Value.Split(' ').Select(value => double.Parse(value, CultureInfo.InvariantCulture)).ToArray();
        return _fonts[number] = (characters, widths, Regex.Match(font, @"/BaseFont /[A-Z]{6}\+(\S+)").Groups[1].Value);
    }

    private (string Dictionary, byte[] Data) StreamAt(int at)
    {
        var (dictionary, end) = DictionaryAt(at);
        var start = Encoding.Latin1.GetString(_file, end, 12).IndexOf("stream\n", StringComparison.Ordinal) + end + 7;
        var data = _file.AsSpan(start, Int(dictionary, "Length")).ToArray();
        Assert.Equal("endstream", Encoding.Latin1.GetString(_file, start + data.Length, 11).Trim());
        if (!dictionary.Contains("/FlateDecode", StringComparison.Ordinal)) return (dictionary, data);
        using var unpacked = new MemoryStream();
        using (var packed = new ZLibStream(new MemoryStream(data), CompressionMode.Decompress)) packed.CopyTo(unpacked);
        return (dictionary, unpacked.ToArray());
    }

    private (string Text, int End) DictionaryAt(int at)
    {
        var start = _file.AsSpan(at).IndexOf("<<"u8) + at;
        var depth = 0;
        for (var i = start; ; i++)
        {
            if (_file[i] == '<' && _file[i + 1] == '<') (depth, i) = (depth + 1, i + 1);
            else if (_file[i] == '>' && _file[i + 1] == '>' && --depth == 0) return (Encoding.Latin1.GetString(_file, start, i + 2 - start), i + 2);
            else if (_file[i] == '>' && _file[i + 1] == '>') i++;
        }
    }

    [GeneratedRegex(@"startxref\s+(\d+)")]
    private static partial Regex StartXref();

    [GeneratedRegex(@"/(?<font>F\d+) (?<size>[\d.]+) Tf|BT (?:3 Tr )?(?<x>-?[\d.]+) (?<y>-?[\d.]+) Td \[(?<show>[^\]]*)\] TJ")]
    private static partial Regex Shown();
}
