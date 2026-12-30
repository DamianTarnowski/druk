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

    [GeneratedRegex(@"/(?<font>F\d+) (?<size>[\d.]+) Tf|BT (?<x>-?[\d.]+) (?<y>-?[\d.]+) Td \[(?<show>[^\]]*)\] TJ")]
    private static partial Regex Shown();
}
