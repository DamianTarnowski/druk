using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Druk.AI;

/// <summary>The clauses of a contract, and the texts that refer to them by a name.</summary>
internal sealed partial class AnswerReader
{
    /// <summary>Something with a name.</summary>
    /// <param name="Id">The name as it was written first.</param>
    /// <param name="Path">Where that is.</param>
    /// <param name="Section">The section it stands in, or is: how many headings of the first level there are down to it.</param>
    /// <param name="Counts">Whether that section has a number.</param>
    /// <param name="Smaller">Whether it is a heading of a lower level, which has none.</param>
    private sealed record Target(string Id, string Path, int Section, bool Counts, bool Smaller = false);

    private readonly Dictionary<string, Target> _names = new(StringComparer.OrdinalIgnoreCase);
    private int _section; // the one that is being read
    private int _clauses; // of the first level in it so far
    private int? _number; // its own
    private int _numbers; // of the sections so far

    [GeneratedRegex(@"\[\[([^\[\]\n]{1,200})\]\]")]
    private static partial Regex Reference();

    private static bool IsClause(Target one) => one.Path.Contains(".items[", StringComparison.Ordinal);

    private static string Mark(string id) => $"clause-{id}";

    /// <summary>A name without what belongs only into the text, or to a link.</summary>
    private static string Simple(string id) => Bare(Bare(id)).TrimStart('#').Trim();

    /// <summary>Finds the names of headings and clauses, to which texts before them may refer.</summary>
    private void Find(IReadOnlyList<(JsonElement Value, string Path)> blocks)
    {
        var (section, counts) = (0, false);
        foreach (var (block, path) in blocks)
        {
            if (block.ValueKind != JsonValueKind.Object || Property(block, "type") is not { ValueKind: JsonValueKind.String } type) continue;
            if (Is(type, "heading"))
            {
                // What is wrong with the fields is told when the block is made.
                var fields = Fields.Of(block, path, new(), ["type", "id", "level", "unnumbered", "text"])!;
                var smaller = fields.Whole("level", 1, 1, 5) > 1;
                if (!smaller) (section, counts) = (section + 1, !fields.Is("unnumbered"));
                Name(fields, new("", path, section, counts, smaller));
            }
            else if (Is(type, "clauses") && Property(block, "items") is { ValueKind: JsonValueKind.Array } items)
            {
                var at = 0;
                foreach (var item in items.EnumerateArray())
                {
                    var place = string.Create(CultureInfo.InvariantCulture, $"{path}.items[{at++}]");
                    if (item.ValueKind == JsonValueKind.Object) Name(Fields.Of(item, place, new(), ["id", "level", "text"])!, new("", place, section, counts));
                }
            }
        }

        void Name(Fields fields, Target one)
        {
            var id = Simple(fields.Line("id"));
            if (id.Length == 0) return;
            if (id.Length > 150 || id.AsSpan().IndexOfAny("[]\\`") >= 0) _findings.Wrong(one.Path + ".id", "There has to be a short name, such as payment, that texts refer to as [[payment]], or an empty string.");
            else if (_names.TryAdd(id, one with { Id = id })) return;
            // Small models call a section and its first clause the same. What is said of the section is true of the clause in it.
            else if (_names[id] is var other && other.Section == one.Section && !other.Smaller && !IsClause(other) && IsClause(one)) _findings.Notice(one.Path + ".id", $"The section has the id '{Fields.Cut(id)}' as well, so [[{Fields.Cut(id)}]] means the section.");
            else _findings.Wrong(one.Path + ".id", Twice(id, other.Path));
        }
    }

    /// <summary>Begins a section, or not, and gives a heading its name.</summary>
    private Heading Section(Fields fields, Heading heading)
    {
        if (look.Clauses is null) return heading;
        if (heading.Level == 2) (_section, _clauses, _number) = (_section + 1, 0, fields.Is("unnumbered") ? null : ++_numbers);
        return heading with { Numbered = !fields.Is("unnumbered"), Id = Id(fields.Line("id"), fields.Path) };
    }

    private string? Id(string said, string path) => _names.TryGetValue(Simple(said), out var one) && one.Path == path ? Mark(one.Id) : null;

    /// <summary>Clauses, which are counted through to the end of their section, whatever stands between them.</summary>
    private Block? Clauses(Fields? fields, string where)
    {
        if (fields is null || look.Clauses is not { } looks) return null;
        var items = new List<(int Level, Block Block, string Path)>();
        foreach (var (item, path) in fields.Some("items"))
        {
            if (_findings.Full) return null;
            if (Fields.Of(item, path, _findings, ["id", "level", "text"]) is not { } one) continue;
            var level = one.Whole("level", 1, 1, 6);
            if (level > looks.Levels.Count) _findings.Wrong(path + ".level", $"There are {looks.Levels.Count} levels of clauses here. Say it with fewer.");
            // What goes on under the last clause after a table would begin again with its first point.
            else if (items.Count == 0 ? level > 1 : level > items[^1].Level + 1)
                _findings.Wrong(path + ".level", items.Count == 0 ? "The first clause of a block has the level 1." : $"A clause of level {level} has to stand under one of level {level - 1}.");
            var text = Paragraphs(one.Needed("text"), path + ".text");
            items.Add((level, Id(one.Line("id"), path) is { } id ? text with { Id = id } : text, path + ".text"));
        }
        if (items.Count == 0) return null;
        var made = Nested(items, where, level => looks.Marker(level, _number));
        made = Called(made, 0);
        _clauses += made.Items.Count;
        return made with { Start = _clauses - made.Items.Count + 1 };

        List Called(List list, int level) => list with
        {
            Reference = looks.Levels[Math.Min(level, looks.Levels.Count - 1)].Reference,
            Items = [.. list.Items.Select(item => item is Column { Blocks: [var text, List under] } both ? both with { Blocks = [text, Called(under, level + 1)] } : item)],
        };
    }

    /// <summary>Puts numbers where a text names a clause, as in <c>[[payment]]</c>.</summary>
    private IReadOnlyList<Inline> Numbered(IReadOnlyList<Inline> said, string path, bool isLink = false)
    {
        if (look.Clauses is not { } looks || !said.Any(one => one is Link || one is Text { Value: var value } && value.Contains("[[", StringComparison.Ordinal))) return said;
        var words = new List<Inline>(said.Count);
        foreach (var one in said)
        {
            if (one is Link link && !isLink) words.Add(new Link(link.Target, Numbered(link.Content, path, true)) { Style = link.Style });
            else if (one is Text text && !IsCode(text))
            {
                var from = 0;
                foreach (Match found in Reference().Matches(text.Value))
                {
                    if (found.Index > from) words.Add(text with { Value = text.Value[from..found.Index] });
                    from = found.Index + found.Length;
                    if (Clause(found.Groups[1].Value, text.Value.AsSpan(0, found.Index), looks, path) is not { } id) continue;
                    var number = new NumberOf(Mark(id), text.Style) { Path = looks.Path };
                    words.Add(isLink ? number : new Link("#" + Mark(id), number) { Style = new() });
                }
                if (from < text.Value.Length) words.Add(from == 0 ? text : text with { Value = text.Value[from..] });
            }
            else words.Add(one);
        }
        return words;
    }

    private string? Clause(string said, ReadOnlySpan<char> before, ClauseLook looks, string path)
    {
        var name = Fields.Cut(said);
        if (!_names.TryGetValue(Simple(said), out var one))
            _findings.Wrong(path, $"The text refers to [[{name}]], and no clause and no heading has this id. " + (_names.Count == 0 ? "Give the one you mean this id, or say it without a reference." : $"There are only these: {string.Join(", ", _names.Values.Take(60).Select(known => known.Id))}."));
        else if (one.Smaller) _findings.Wrong(path, $"The text refers to [[{name}]], a heading of a lower level, which has no number. Refer to a clause under it, or write its words.");
        else if (!one.Counts && (one.Section != _section || !IsClause(one)))
            _findings.Wrong(path, $"The text refers to [[{name}]], which stands under a heading without a number, so nobody could tell where to look. Say in words where it is, such as the name of the annex, without the reference.");
        else if (Twice(before.TrimEnd()) is { } twice)
            _findings.Wrong(path, $"The program writes the words of a reference as well, so '{twice} [[{name}]]' would have '{twice}' twice. Write only [[{name}]].");
        else return one.Id;
        return null;

        // A bracket before a reference belongs to the text.
        string? Twice(ReadOnlySpan<char> before)
        {
            foreach (var words in looks.Levels.Select(level => level.Reference).Prepend(looks.Heading))
                if (words?[..words.IndexOf('{', StringComparison.Ordinal)].Trim() is { } word && word.AsSpan().Trim("([").Length > 0 && Ends(before, word)) return word;
            return null;
        }

        static bool Ends(ReadOnlySpan<char> text, string word) => text.EndsWith(word, StringComparison.OrdinalIgnoreCase) && (text.Length == word.Length || !char.IsLetter(word[0]) || !char.IsLetter(text[^(word.Length + 1)]));
    }

    /// <summary>What a reference looks like, from another section and from the same one.</summary>
    internal static (string Far, string Near) Example(ClauseLook looks, FontFamily font)
    {
        // The second clause of the third section, and the first point under it if there may be one.
        Block point = looks.Levels.Count > 1 ? new Column("", new List(new Paragraph("") { Id = "x" }) { Marker = looks.Marker(2, 3), Reference = looks.Levels[1].Reference }) : new Paragraph("") { Id = "x" };
        var (near, far) = (new NumberOf("x") { Path = looks.Path }, new NumberOf("x") { Path = NumberPath.Whole });
        var document = new Document
        {
            Font = font, HeadingNumbers = ["", looks.Format],
            Body = [new Heading(2, "a"), new Heading(2, "b"), new Heading(2, "c"), new List("", point, new Paragraph(near)) { Marker = looks.Marker(1, 3), Reference = looks.Levels[0].Reference }, new Paragraph(far)],
        };
        var chapters = new Layout.Chapters(document, new(10, default));
        return (chapters.Number(far), chapters.Number(near));
    }
}
