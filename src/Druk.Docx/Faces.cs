using System.Text;
using Druk.Layout;

namespace Druk.Docx;

/// <summary>A typeface as Word knows it: by name, with bold and italic as switches.</summary>
/// <param name="Name">The name in the file.</param>
/// <param name="Bold">Whether Word is asked for bold letters.</param>
/// <param name="Italic">Whether Word is asked for italic letters.</param>
internal readonly record struct Face(string Name, bool Bold, bool Italic);

/// <summary>Turns fonts into names, and finds the one that has a character.</summary>
internal sealed class Faces(Document document, DocxOptions options, Notes notes)
{
    /// <summary>The font asked for and after it the ones to look in for what it lacks.</summary>
    internal sealed class Choice(Face[] faces, Font[] fonts)
    {
        private readonly bool[] _plain = [.. Enumerable.Range(0, 128).Select(code => fonts[0].Glyph(code) != 0)]; // nearly all characters are among these

        public Face this[int index] => faces[index];

        /// <summary>The first font that has the character, or -1.</summary>
        public int Find(Rune rune)
        {
            if (rune.IsAscii && _plain[rune.Value]) return 0;
            for (var i = 0; i < fonts.Length; i++) if (fonts[i].Glyph(rune.Value) != 0) return i;
            return -1;
        }
    }

    private readonly Dictionary<(FontFamily, bool, bool), Choice> _choices = [];
    private readonly Dictionary<Font, string> _names = new(ReferenceEqualityComparer.Instance);
    private readonly List<(string Name, Font Font)> _used = []; // in the order they came up

    public Choice Of(FontFamily family, bool bold, bool italic)
    {
        if (_choices.TryGetValue((family, bold, italic), out var known)) return known;
        if (family.Regular is null) throw new RefusedException(DocumentRejection.MissingFont, "A typeface has no upright font.");
        var fonts = new List<Font> { family.Pick(bold, italic) ?? family.Regular };
        var faces = new List<Face> { Make(family, bold, italic) };
        for (var i = 0; i < document.Fallback.Count; i++)
        {
            if (document.Fallback[i]?.Regular is null) throw new RefusedException(DocumentRejection.MissingFont, $"{nameof(Document.Fallback)}[{i}] has no upright font.");
            var pick = document.Fallback[i].Pick(bold, italic);
            fonts.Add(pick ?? document.Fallback[i].Regular);
            faces.Add(pick is null ? new(Name(document.Fallback[i].Regular), false, false) : Make(document.Fallback[i], bold, italic));
        }
        return _choices[(family, bold, italic)] = new([.. faces], [.. fonts]);
    }

    private Face Make(FontFamily family, bool bold, bool italic)
    {
        var name = Name(family.Regular);
        if (family.Pick(bold, italic) is not { } font)
        {
            notes.Add(DocxChangeKind.Font, $"The typeface {name} has no {(bold, italic) switch { (true, false) => "bold", (false, true) => "italic", _ => "bold italic" }} font, so Word will make one up or take its own.");
            return new(name, bold, italic);
        }
        // Word finds the usual four by the name of the family. One with a name of its own, such as Lato Heavy, is a family to Word, and bold of that would be too much.
        var own = Name(font);
        return own == name ? new(name, bold, italic) : new(own, font.IsBold, font.IsItalic);
    }

    private string Name(Font font)
    {
        if (_names.TryGetValue(font, out var known)) return known;
        var own = font.Family ?? font.Name;
        var name = options.FontNames is { } names && names.TryGetValue(own, out var other) && Words.InAttribute(other) is { Length: > 0 } clean ? clean : own;
        if (!_used.Exists(one => one.Name == name)) _used.Add((name, font));
        return _names[font] = name;
    }

    /// <summary>Tells Word what the typefaces are like, so that it finds similar ones where they are missing.</summary>
    public void Write(Part part)
    {
        part.Root("fonts");
        foreach (var (name, font) in _used)
        {
            part.Start("font");
            part.With("name", name);
            if (options.Substitutes is { } all && all.TryGetValue(name, out var other) && Words.InAttribute(other) is { Length: > 0 } substitute && substitute != name) part.Value("altName", substitute);
            var panose = font.Panose;
            if (panose.Length == 10 && panose.IndexOfAnyExcept((byte)0) >= 0) part.Value("panose1", Convert.ToHexString(panose));
            // Letters for text (2) of which the kinds of serifs from 11 on are none at all.
            var text = panose.Length == 10 && panose[0] == 2;
            part.Value("family", font.IsFixedPitch ? "modern" : !text || panose[1] < 2 ? "auto" : panose[1] >= 11 ? "swiss" : "roman");
            part.Value("pitch", font.IsFixedPitch ? "fixed" : "variable");
            part.End();
        }
        part.End();
    }
}
