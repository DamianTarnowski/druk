using System.Text;

namespace Druk;

/// <summary>A document as text: for a language model to read, for a search to index, or to be compared with what a model was asked to write.</summary>
public static class MarkdownExport
{
    /// <summary>
    /// The whole document as Markdown, in the order in which it is read: headings with their numbers, paragraphs with emphasis and links, lists, tables, charts as tables
    /// of their numbers, notes, and pictures as their descriptions. What comes back on every page is left out: headers, footers, backgrounds and watermarks, and so are the numbers
    /// of pages in a list of contents. Of a <see cref="FirstThatFits"/> the first variant is taken.
    /// <para>
    /// Whatever <see cref="Markdown.Read(string, MarkdownLook?)"/> made of a text becomes a text that it makes the same of. Where Markdown has no way to say how something looks, the
    /// words stay and the look is left out. A document that is damaged or far too long gives no exception; when something had to be cut off, the last line says so.
    /// </para>
    /// </summary>
    /// <param name="document">The document.</param>
    /// <param name="look">
    /// The look that parts of the document were read from Markdown with, if any. From it code is known that has no font of its own, and formulas. Without it code is whatever is set in letters of
    /// one width.
    /// </param>
    public static string ToMarkdown(this Document document, MarkdownLook? look = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        return new AI.MarkdownWriter(document, look).Write();
    }

    /// <summary>
    /// The document with its own text as Markdown attached, as another form of the same content. Programs that read PDF files for language models can take that instead of guessing where a table or
    /// a column begins. Attachments need PDF/A-3 or no standard at all: with PDF/A-2 the document is refused. Do this last, because the text does not follow later changes.
    /// </summary>
    /// <param name="document">The document.</param>
    /// <param name="fileName">The name of the attached file.</param>
    /// <param name="look">As in <see cref="ToMarkdown"/>.</param>
    public static Document WithMarkdown(this Document document, string fileName = "document.md", MarkdownLook? look = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(fileName);
        var file = new Attachment(fileName, "text/markdown", Encoding.UTF8.GetBytes(document.ToMarkdown(look))) { Role = AttachmentRole.Alternative, Description = "The text of this document as Markdown", Modified = document.Created };
        return document with { Attachments = [.. document.Attachments, file] };
    }
}
