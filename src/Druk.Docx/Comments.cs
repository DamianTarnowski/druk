using Druk.Layout;

namespace Druk.Docx;

/// <summary>The remarks beside the text. Word keeps them in a file of their own.</summary>
/// <param name="shared">What all parts of the file have in common.</param>
/// <param name="open">Makes the file, when there is a first remark.</param>
internal sealed class Comments(Shared shared, Func<Part> open)
{
    private readonly HashSet<Comment> _known = new(ReferenceEqualityComparer.Instance);
    private Part? _part;

    /// <summary>Writes a remark and gives its number, or nothing when it stands in the file already.</summary>
    public int? Add(Comment comment)
    {
        if (!_known.Add(comment)) return null;
        if (_part is null)
        {
            _part = open();
            _part.Root("comments");
        }
        var (id, author) = (_known.Count - 1, shared.Author(comment.Author));
        _part.Start("comment");
        Flow.Signed(_part, id, author, comment.Time);
        _part.With("initials", string.Concat(author.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(3).Select(word => System.Globalization.StringInfo.GetNextTextElement(word))));
        shared.Effort.Add(comment.Text?.Length ?? 0);
        foreach (var line in (comment.Text ?? "").ReplaceLineEndings("\n").Split('\n'))
        {
            _part.Start("p");
            _part.Start("r");
            _part.Start("t");
            _part.Xml.WriteAttributeString("xml", "space", null, "preserve");
            _part.Xml.WriteString(Words.InAttribute(line));
            _part.End();
            _part.End();
            _part.End();
        }
        _part.End();
        return id;
    }

    public void Finish() => _part?.End();
}
