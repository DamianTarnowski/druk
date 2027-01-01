using System.Globalization;
using System.Text;
using System.Xml;

namespace Druk.Tool;

/// <summary>Works on Word files that somebody else has made: shows what they say, puts changes in and compares two of them.</summary>
internal static class Wording
{
    /// <summary>How much of a file is shown at once. The rest is there for whoever asks for it.</summary>
    private const int Most = 60_000;

    /// <summary>The text with a number before every paragraph.</summary>
    /// <param name="files">Where the file is.</param>
    /// <param name="name">Its name.</param>
    /// <param name="first">The first paragraph that is shown.</param>
    /// <param name="last">The last one, or nothing for as many as there are.</param>
    /// <param name="all">Whether all of it is shown, however long it is.</param>
    public static Outcome Read(Files files, string name, int first, int? last, bool all)
    {
        if (Open(files, name, out var problem) is not { } file) return new(false, problem);
        var count = file.Paragraphs.Count;
        if (first < 1 || first > Math.Max(1, count) || last < first) return new(false, $"The file has {count} paragraphs, counted from 1.");
        var made = new StringBuilder();
        if (first == 1 && file.Lock is { } reason) made.Append("Nothing in this file can be changed. ").Append(reason).Append('\n');
        // As many whole paragraphs as there is room for. One alone may be longer.
        var (from, end) = (first, Math.Max(first, Math.Min(last ?? count, count)));
        var to = all ? end : Math.Min(end, first + 99);
        while (to < end && WordJson.Numbered(file, first, to).Length <= Most) (from, to) = (to, (int)Math.Min(end, 2L * to - first + 1));
        var text = WordJson.Numbered(file, first, to);
        if (to == end && (all || first == end || text.Length <= Most)) return new(true, made.Append(text.Length == 0 ? "There is no text in it." : text.TrimEnd('\n')).ToString());
        while (from < to)
        {
            var middle = (from + to + 1) / 2;
            if (WordJson.Numbered(file, first, middle).Length <= Most) from = middle;
            else to = middle - 1;
        }
        return new(true, made.Append(WordJson.Numbered(file, first, from)).Append(CultureInfo.InvariantCulture, $"=== The file goes on to paragraph {end}. Ask for it from {from + 1}. ===").ToString());
    }

    /// <summary>All of the text, as a reader sees it.</summary>
    /// <param name="files">Where the file is.</param>
    /// <param name="name">Its name.</param>
    /// <param name="isMarkdown">Whether it is Markdown with the changes and comments, and not the words alone.</param>
    public static Outcome Whole(Files files, string name, bool isMarkdown) =>
        Open(files, name, out var problem) is { } file ? new(true, file.ToText(new() { Markdown = isMarkdown, Changes = isMarkdown, Comments = isMarkdown })) : new(false, problem);

    /// <summary>Puts changes into a file, so that Word shows them.</summary>
    /// <param name="files">Where the files are.</param>
    /// <param name="name">The file.</param>
    /// <param name="output">The new one.</param>
    /// <param name="edits">The changes, as <see cref="WordJson.Schema"/> has them.</param>
    /// <param name="author">Whose changes they are.</param>
    /// <param name="replace">Whether there may be a file with the name of the new one.</param>
    public static Outcome Revise(Files files, string name, string output, string edits, string? author, bool replace)
    {
        if (Refuses(files, output, replace, name) is { } refused) return new(false, refused);
        if (Open(files, name, out var problem) is not { } file) return new(false, problem);
        switch (WordJson.Read(edits, file))
        {
            case WordJsonResult.Rejected wrong: return new(false, wrong.Message);
            case WordJsonResult.Done { Edits.Count: 0 }: return new(false, "There are no changes, so no file was written.");
            case WordJsonResult.Done done: return Write(files, file, done.Edits, [.. done.Notices.Select(one => one.ToString())], output, author, replace);
            default: throw new InvalidOperationException();
        }
    }

    /// <summary>Writes the older of two files with everything that the newer one says otherwise as changes.</summary>
    /// <param name="files">Where the files are.</param>
    /// <param name="older">The older one.</param>
    /// <param name="newer">The newer one.</param>
    /// <param name="output">The file with the changes.</param>
    /// <param name="author">Whose changes they are.</param>
    /// <param name="replace">Whether there may be a file with the name of the new one.</param>
    public static Outcome Compare(Files files, string older, string newer, string output, string? author, bool replace)
    {
        if (Refuses(files, output, replace, older, newer) is { } refused) return new(false, refused);
        if (Open(files, older, out var problem) is not { } one || Open(files, newer, out problem) is not { } other) return new(false, problem);
        var (edits, notices) = one.ChangesTo(other);
        if (edits.Count == 0) return new(true, string.Join('\n', [notices.Count == 0 ? "The words of both files are the same, so no file was written." : "Nothing can be shown as a change, so no file was written.", .. notices.Select(notice => "- " + notice)]));
        return Write(files, one, edits, notices, output, author, replace);
    }

    private static Outcome Write(Files files, WordFile file, IReadOnlyList<WordEdit> edits, IReadOnlyList<string> notices, string output, string? author, bool replace)
    {
        if (string.IsNullOrWhiteSpace(author)) author = "Druk";
        if (author.Length > 200 || !author.EnumerateRunes().All(one => !Rune.IsControl(one) && one != Rune.ReplacementChar && (one.Utf16SequenceLength == 2 || XmlConvert.IsXmlChar((char)one.Value)))) return new(false, "The name of the author cannot be written.");
        if (file.Revise(edits, new() { Author = author, Time = DateTimeOffset.Now }) is not WordReviseResult.Done done) return new(false, string.Join('\n', ((WordReviseResult.Rejected)file.Revise(edits, new() { Author = author })).Problems.Select(one => one.Message)));
        if (files.Write(output, done.Bytes, replace) is { } problem) return new(false, problem);
        var comments = edits.Count(edit => edit is WordEdit.Remark || edit.Comment is not null);
        var changes = edits.Count(edit => edit is not WordEdit.Remark);
        var made = new StringBuilder().Append(CultureInfo.InvariantCulture, $"{output}: {changes} {(changes == 1 ? "change" : "changes")} and {comments} {(comments == 1 ? "comment" : "comments")} by {author}. Word shows them, and whoever reads the file accepts or refuses them.");
        foreach (var notice in notices.Concat(done.Notices.Select(one => one.Message))) made.Append("\n- ").Append(notice);
        return new(true, made.ToString());
    }

    private static string? Refuses(Files files, string output, bool replace, params ReadOnlySpan<string> sources)
    {
        // A file with macros and a template stay what they are, and Word opens neither under another ending.
        var ending = Path.GetExtension(sources[0]).ToLowerInvariant() is ".docm" or ".dotx" or ".dotm" ? Path.GetExtension(sources[0]).ToLowerInvariant() : ".docx";
        if (!output.EndsWith(ending, StringComparison.OrdinalIgnoreCase)) return $"The name of the new file has to end with {ending}{(ending == ".docx" ? "" : $", as that of '{sources[0]}' does")}.";
        foreach (var source in sources) if (files.AreOne(source, output)) return $"'{output}' is the file that is read. Choose another name for the new one.";
        return files.Refuses(output, replace);
    }

    private static WordFile? Open(Files files, string name, out string problem)
    {
        if (files.Read(name, out problem) is not { } bytes) return null;
        if (WordFile.Open(bytes) is WordOpenResult.Opened(var file)) return file;
        problem = $"'{name}' cannot be opened. {((WordOpenResult.Rejected)WordFile.Open(bytes)).Message}";
        return null;
    }
}
