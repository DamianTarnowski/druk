using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using Druk.Pdf;
using Druk.Typography;

namespace Druk;

/// <summary>
/// One font read from a TrueType or OpenType file. It can be shared by any number of documents and threads. Only the characters a document uses are put into the PDF.
/// </summary>
public sealed class Font
{
    private const int MostBytes = 64 * 1024 * 1024;

    private readonly FontTable _glyf, _loca, _hmtx, _cmap;
    private readonly Dictionary<string, FontTable> _tables;
    private readonly CompactFont? _compact; // outlines of an .otf; those of a .ttf are in the two tables above
    private readonly Kerning _kerning;
    private readonly Dictionary<ushort, ushort>? _always; // glyphs that others stand for at this place of a variable font
    private Substitution? _shapes, _sequences; // two threads may both make one, and it comes out the same
    private readonly Variation? _at;
    private readonly string? _family;
    private readonly bool _longOffsets, _wideMap;
    private readonly int _metrics;

    private Font(ReadOnlySpan<byte> data, string? name) : this(Directory(data, name), null, null, null) { }

    /// <param name="tables">Its tables.</param>
    /// <param name="at">Which of the fonts of a variable font it is; null for an ordinary font and for a variable one as it was drawn.</param>
    /// <param name="name">What it is called, when not as its tables say.</param>
    /// <param name="family">What its family is called, when not as its tables say.</param>
    private Font(Dictionary<string, FontTable> tables, Variation? at, string? name, string? family)
    {
        _tables = tables;
        _at = at;
        _family = family;
        var head = Table("head");
        if (head.Length < 54) throw new DamagedFontException("The font has a 'head' table that is cut short.");
        UnitsPerEm = head.U16(18);
        if (UnitsPerEm is < 16 or > 16_384) throw new DamagedFontException("The font has an impossible size of the em square.");
        Box = (head.S16(36), head.S16(38), head.S16(40), head.S16(42));
        _longOffsets = head.S16(50) != 0;
        GlyphCount = Table("maxp").U16(4);
        if (GlyphCount == 0) throw new DamagedFontException("The font has no glyphs.");
        var hhea = Table("hhea");
        (Ascender, Descender, LineGap) = (hhea.S16(4), hhea.S16(6), hhea.S16(8));
        _metrics = hhea.U16(34);
        _hmtx = Table("hmtx");
        if (_metrics == 0 || _metrics > GlyphCount || _hmtx.Length < 4 * _metrics + 2 * (GlyphCount - _metrics)) throw new DamagedFontException("The font has too few glyph widths.");
        if (!_tables.ContainsKey("glyf") && _tables.ContainsKey("CFF2")) throw new DamagedFontException("Variable fonts with PostScript outlines are not supported, only those with one weight (.otf).");
        if (!_tables.ContainsKey("glyf") && _tables.ContainsKey("CFF ")) _compact = new(Table("CFF "), GlyphCount, UnitsPerEm);
        else (_glyf, _loca) = (Table("glyf"), Table("loca"));
        if (_compact is null && _loca.Length < (GlyphCount + 1) * (_longOffsets ? 4 : 2)) throw new DamagedFontException("The font has too few glyph positions.");

        CapHeight = Ascender * 7 / 10;
        SmallHeight = Ascender / 2;
        if (_tables.TryGetValue("OS/2", out var os2) && os2.Length >= 78)
        {
            var rights = os2.U16(8);
            if ((rights & 0xF) == 2) throw new DamagedFontException("The licence set in the font does not allow embedding.");
            if (os2.U16(0) >= 2 && (rights & 0x300) != 0) throw new DamagedFontException("The licence set in the font does not allow embedding a part of it, and Druk embeds only what a document uses.");
            var selection = os2.U16(62);
            IsItalic = (selection & 1) != 0;
            IsBold = (selection & 32) != 0;
            if ((selection & 128) != 0 || Ascender == 0 && Descender == 0) (Ascender, Descender, LineGap) = (os2.S16(68), os2.S16(70), os2.S16(72));
            if (os2.U16(0) >= 2 && os2.Length >= 90 && os2.S16(88) > 0) CapHeight = os2.S16(88);
            if (os2.U16(0) >= 2 && os2.Length >= 90 && os2.S16(86) > 0) SmallHeight = os2.S16(86);
        }
        if (Ascender - Descender <= 0) throw new DamagedFontException("The font has no height.");
        (UnderlinePosition, UnderlineThickness) = (-UnitsPerEm / 10, UnitsPerEm / 20);
        if (_tables.TryGetValue("post", out var post) && post.Length >= 16)
        {
            ItalicAngle = post.S16(4) + post.U16(6) / 65_536.0;
            IsFixedPitch = post.U32(12) != 0;
            if (post.S16(10) > 0) (UnderlinePosition, UnderlineThickness) = (post.S16(8), post.S16(10));
        }
        Name = name ?? ReadName(_tables.GetValueOrDefault("name")) ?? "Font";
        (_cmap, _wideMap) = ReadMap();
        _kerning = new(_tables.GetValueOrDefault("GPOS"), _tables.GetValueOrDefault("kern"), at);
        if (_tables.TryGetValue("fvar", out var fvar)) Axes = Array.AsReadOnly(Variation.Axes(fvar, Called));
        IsColoured = _tables.ContainsKey("COLR") && _tables.ContainsKey("CPAL");
        if (at is not null) _always = Substitution.Always(_tables.GetValueOrDefault("GSUB"), at);
        if (_always is not null && _always.Values.Any(glyph => glyph >= GlyphCount)) throw new DamagedFontException("The font asks for a glyph it does not have.");
        if (_compact is null)
            for (var glyph = 0; glyph < GlyphCount; glyph++) GlyphData((ushort)glyph); // every outline has to lie inside the file
    }

    /// <summary>PostScript name, such as <c>LiberationSans-Bold</c>.</summary>
    public string Name { get; }

    /// <summary>Whether the font calls itself bold.</summary>
    public bool IsBold { get; }

    /// <summary>Whether the font calls itself italic.</summary>
    public bool IsItalic { get; }

    /// <summary>In which ways the letters of a variable font can change. Empty for an ordinary font, and for one that <see cref="At"/> gave.</summary>
    public IReadOnlyList<FontAxis> Axes { get; } = [];

    /// <summary>
    /// One of the many fonts that a variable font holds, such as <c>font.At(("wght", 650))</c>. A variable font by itself is printed as it was drawn, which can be the
    /// thinnest it has. Making a font takes some time, up to a second for Chinese: make it once and keep it.
    /// </summary>
    /// <param name="places">Names of axes and the values on them, as in <see cref="Axes"/>. The others stay as they were drawn.</param>
    /// <exception cref="ArgumentException">The font has no such axis, or it does not go that far.</exception>
    /// <exception cref="InvalidDataException">What the font says about its axes is damaged.</exception>
    public Font At(params IReadOnlyList<(string Axis, double Value)> places)
    {
        ArgumentNullException.ThrowIfNull(places);
        var values = Axes.Select(axis => axis.Usual).ToArray();
        foreach (var (tag, value) in places)
        {
            var i = 0;
            while (i < values.Length && Axes[i].Tag != tag) i++;
            if (i == values.Length) throw new ArgumentException(Axes.Count == 0 ? $"{Name} is not a variable font, so it has no axis '{tag}'." : $"{Name} has no axis '{tag}'. It has: {string.Join(", ", Axes.Select(axis => axis.Tag))}.", nameof(places));
            if (!(value >= Axes[i].Least && value <= Axes[i].Most)) throw new ArgumentOutOfRangeException(nameof(places), value, FormattableString.Invariant($"The axis '{tag}' of {Name} goes from {Axes[i].Least:0.##} to {Axes[i].Most:0.##}."));
            values[i] = value;
        }
        try
        {
            return Made(values);
        }
        catch (DamagedFontException damage)
        {
            throw new InvalidDataException(damage.Message);
        }
    }

    /// <summary>Draws the letters of a variable font for other places on its axes.</summary>
    private Font Made(double[] values)
    {
        if (Axes.Count == 0) return this;
        var at = Variation.At(Axes, values, _tables.GetValueOrDefault("avar"), _tables.GetValueOrDefault("GDEF"));
        var tables = new Dictionary<string, FontTable>(_tables, StringComparer.Ordinal);
        foreach (var used in (string[])["fvar", "gvar", "avar", "cvar", "HVAR", "MVAR", "STAT", "cvt ", "fpgm", "prep"]) tables.Remove(used); // hints are for the letters as they were
        var (glyf, loca, hmtx) = (new ByteWriter(_glyf.Length + 1024), new ByteWriter(4 * GlyphCount + 4), new byte[4 * GlyphCount]);
        var outlines = _tables.TryGetValue("gvar", out var gvar) && gvar.Length >= 20 ? new Variation.Outlines(at, gvar) : throw new DamagedFontException("The variable font does not say how its outlines vary.");
        var starts = new int[GlyphCount];
        loca.U32(0);
        for (var glyph = 0; glyph < GlyphCount; glyph++)
        {
            (var advance, starts[glyph]) = outlines.Write(glyf, glyph, GlyphData((ushort)glyph), Advance((ushort)glyph), Bearing((ushort)glyph));
            BinaryPrimitives.WriteUInt16BigEndian(hmtx.AsSpan(4 * glyph), (ushort)advance);
            while (glyf.Length % 4 != 0) glyf.Byte(0);
            if (glyf.Length > MostBytes) throw new DamagedFontException("The outlines of the font take over 64 MB.");
            loca.U32((uint)glyf.Length);
        }
        if (glyf.Length == 0) glyf.U32(0);

        var changes = at.Metrics(_tables.GetValueOrDefault("MVAR")).GroupBy(one => one.Tag).ToDictionary(group => group.Key, group => group.First().Change);
        var (weight, slant) = (Value("wght"), Value("slnt"));
        var head = Copy("head", 54);
        BinaryPrimitives.WriteInt16BigEndian(head.AsSpan(50), 1);
        var hhea = Copy("hhea", 36);
        BinaryPrimitives.WriteUInt16BigEndian(hhea.AsSpan(34), (ushort)GlyphCount);
        foreach (var (tag, place) in new[] { ("hasc", 4), ("hdsc", 6), ("hlgp", 8) }) Change(hhea, place, tag); // the measures of a line are in two tables
        if (tables.TryGetValue("OS/2", out var old) && old.Length >= 78)
        {
            var os2 = Copy("OS/2", 0);
            foreach (var (tag, place) in new[] { ("hasc", 68), ("hdsc", 70), ("hlgp", 72), ("xhgt", 86), ("cpht", 88) }) Change(os2, place, tag);
            if (weight is { } heavy)
            {
                BinaryPrimitives.WriteUInt16BigEndian(os2.AsSpan(4), (ushort)Math.Clamp(Math.Round(heavy), 1, 1000));
                BinaryPrimitives.WriteUInt16BigEndian(os2.AsSpan(62), (ushort)(old.U16(62) & ~0x60 | (heavy >= 700 ? 0x20 : 0)));
            }
            if (Value("ital") >= 0.5 || slant is not null and not 0) os2[63] |= 1;
        }
        if (tables.TryGetValue("post", out var post) && post.Length >= 16)
        {
            var copy = Copy("post", 0);
            Change(copy, 8, "undo");
            Change(copy, 10, "unds");
            if (slant is { } degrees) BinaryPrimitives.WriteInt32BigEndian(copy.AsSpan(4), (int)Math.Round(Math.Clamp(degrees, -89, 89) * 65_536));
        }
        var outlineBytes = glyf.ToArray();
        tables["glyf"] = new(outlineBytes, 0, outlineBytes.Length);
        tables["loca"] = new(loca.ToArray(), 0, loca.Length);
        tables["hmtx"] = new(hmtx, 0, hmtx.Length);
        var (name, family) = Names(values);
        // The frames are part of the tables, and those of composed glyphs need the font to be there. The first one only measures.
        var measured = new Font(tables, at, name, family);
        var reader = new GlyphReader(measured);
        int left = int.MaxValue, bottom = int.MaxValue, right = int.MinValue, top = int.MinValue;
        for (var glyph = 0; glyph < GlyphCount; glyph++)
        {
            var place = (int)measured._loca.U32(4 * glyph);
            if (measured._loca.U32(4 * glyph + 4) == place) continue;
            var frame = outlineBytes.AsSpan(place, 10);
            if (BinaryPrimitives.ReadInt16BigEndian(frame) < 0)
            {
                var (box, points) = reader.Frame((ushort)glyph);
                outlines.Work(points);
                for (var i = 0; i < 4; i++) BinaryPrimitives.WriteInt16BigEndian(frame[(2 + 2 * i)..], (short)Math.Clamp(box[i], short.MinValue, short.MaxValue));
            }
            int x = BinaryPrimitives.ReadInt16BigEndian(frame[2..]);
            BinaryPrimitives.WriteInt16BigEndian(hmtx.AsSpan(4 * glyph + 2), (short)Math.Clamp(x - starts[glyph], short.MinValue, short.MaxValue));
            (left, bottom) = (Math.Min(left, x), Math.Min(bottom, BinaryPrimitives.ReadInt16BigEndian(frame[4..])));
            (right, top) = (Math.Max(right, BinaryPrimitives.ReadInt16BigEndian(frame[6..])), Math.Max(top, BinaryPrimitives.ReadInt16BigEndian(frame[8..])));
        }
        if (left <= right)
            foreach (var (place, value) in new[] { (36, left), (38, bottom), (40, right), (42, top) }) BinaryPrimitives.WriteInt16BigEndian(head.AsSpan(place), (short)value);
        return new(tables, at, name, family);

        double? Value(string tag)
        {
            for (var i = 0; i < values.Length; i++) if (Axes[i].Tag == tag) return values[i];
            return null;
        }

        byte[] Copy(string tag, int least)
        {
            var copy = tables[tag].Bytes.ToArray();
            if (copy.Length < least) throw new DamagedFontException($"The font has a '{tag}' table that is cut short.");
            tables[tag] = new(copy, 0, copy.Length);
            return copy;
        }

        void Change(byte[] table, int place, string tag)
        {
            if (changes.TryGetValue(tag, out var change) && place + 2 <= table.Length)
                BinaryPrimitives.WriteInt16BigEndian(table.AsSpan(place), (short)Math.Clamp(BinaryPrimitives.ReadInt16BigEndian(table.AsSpan(place)) + change, short.MinValue, short.MaxValue));
        }
    }

    /// <summary>What a font made of a variable one is called in a PDF, such as <c>Inter-SemiBold</c> or <c>Inter_650wght</c>, and what its family is called in other programs.</summary>
    private (string Name, string? Family) Names(double[] values)
    {
        var family = Called(16) ?? Family;
        var plain = Clean(Called(25) ?? family ?? Name);
        if (_tables.TryGetValue("fvar", out var fvar) && Variation.Named(fvar, values) is { } number && Called(number) is { } style)
        {
            // Regular, bold and their italics are one family for other programs, and every other weight is one of its own.
            var own = string.Join(' ', style.Split(' ').Where(word => word is not ("Regular" or "Bold" or "Italic")));
            return (Clean($"{plain}-{style}"), own.Length == 0 || family is null ? family : $"{family} {own}");
        }
        for (var i = 0; i < values.Length; i++) if (values[i] != Axes[i].Usual) plain += FormattableString.Invariant($"_{values[i]:0.##}{Axes[i].Tag}").Replace('.', '-');
        return (Clean(plain), family);

        static string Clean(string text) => string.Concat(text.Where(ch => char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_').Take(63)) is { Length: > 0 } clean ? clean : "Font";
    }

    /// <summary>Whether some glyphs have colours of their own.</summary>
    internal bool IsColoured { get; }

    /// <summary>Those colours. What is read once is kept in it, so every document has its own.</summary>
    internal ColourGlyphs ReadColours() => new(this, _tables["COLR"], _tables["CPAL"]);

    /// <summary>Glyphs that several characters make together. Asked for only in a font with colours.</summary>
    internal Substitution Sequences => _sequences ??= Substitution.Sequences(_tables.GetValueOrDefault("GSUB"));

    /// <summary>Whether the outlines are PostScript ones, which a PDF holds in another way.</summary>
    internal bool IsCompact => _compact is not null;

    /// <summary>The PostScript outlines of an .otf.</summary>
    internal CompactFont? Compact => _compact;

    internal bool IsFixedPitch { get; }
    internal int UnitsPerEm { get; }
    internal int GlyphCount { get; }
    internal int Ascender { get; }
    internal int Descender { get; }
    internal int LineGap { get; }
    internal int CapHeight { get; }

    /// <summary>How high a small letter such as x is.</summary>
    internal int SmallHeight { get; }

    internal int UnderlinePosition { get; }
    internal int UnderlineThickness { get; }
    internal double ItalicAngle { get; }
    internal (int Left, int Bottom, int Right, int Top) Box { get; }

    /// <summary>
    /// Reads a font: TrueType (.ttf) or OpenType with PostScript outlines (.otf). Variable fonts of the second kind are refused. From a collection of several
    /// (.ttc) one is chosen by its name.
    /// </summary>
    /// <exception cref="InvalidDataException">The file is damaged, of another kind, holds several fonts, or does not allow embedding.</exception>
    public static Font Load(ReadOnlySpan<byte> data) => TryLoad(data, out var font, out var problem) ? font : throw new InvalidDataException(problem);

    /// <summary>Reads a font (.ttf, .otf) that may be anything, for example one uploaded by a user.</summary>
    /// <param name="data">The file.</param>
    /// <param name="font">The font, if it can be used.</param>
    /// <param name="problem">What is wrong with it, if it cannot.</param>
    public static bool TryLoad(ReadOnlySpan<byte> data, [NotNullWhen(true)] out Font? font, [NotNullWhen(false)] out string? problem) => TryRead(data, null, out font, out problem);

    /// <summary>Reads one font of a collection (.ttc, .otc), such as <c>Font.Load(file, "Helvetica-Bold")</c>.</summary>
    /// <param name="data">The file.</param>
    /// <param name="name">Which one: a name that <see cref="NamesIn"/> gives.</param>
    /// <exception cref="InvalidDataException">There is no such font in the file, or it cannot be used.</exception>
    public static Font Load(ReadOnlySpan<byte> data, string name) => TryLoad(data, name, out var font, out var problem) ? font : throw new InvalidDataException(problem);

    /// <summary>Reads one font of a collection (.ttc, .otc) that may be anything, for example one uploaded by a user.</summary>
    /// <param name="data">The file.</param>
    /// <param name="name">Which one: a name that <see cref="NamesIn"/> gives.</param>
    /// <param name="font">The font, if it can be used.</param>
    /// <param name="problem">What is wrong with it, if it cannot.</param>
    public static bool TryLoad(ReadOnlySpan<byte> data, string name, [NotNullWhen(true)] out Font? font, [NotNullWhen(false)] out string? problem)
    {
        ArgumentNullException.ThrowIfNull(name);
        return TryRead(data, name, out font, out problem);
    }

    /// <summary>
    /// The PostScript names of the fonts in a file: of all of them in a collection (.ttc, .otc), of the only one in another file. Where two have the same name, the
    /// later ones have a number behind it. Empty when the file is no font. The fonts themselves are not checked.
    /// </summary>
    /// <param name="data">The file.</param>
    public static IReadOnlyList<string> NamesIn(ReadOnlySpan<byte> data)
    {
        if (data.Length > MostBytes) return [];
        try
        {
            return Array.AsReadOnly(Names(data, Starts(data)));
        }
        catch (DamagedFontException)
        {
            return [];
        }
    }

    private static bool TryRead(ReadOnlySpan<byte> data, string? name, [NotNullWhen(true)] out Font? font, [NotNullWhen(false)] out string? problem)
    {
        try
        {
            if (data.Length > MostBytes) throw new DamagedFontException("The font is over 64 MB.");
            (font, problem) = (new Font(data, name), null);
            return true;
        }
        catch (DamagedFontException damage)
        {
            (font, problem) = (null, damage.Message);
            return false;
        }
    }

    /// <summary>Whether the font has a glyph for this character.</summary>
    public bool Has(Rune character) => Glyph(character.Value) != 0;

    /// <summary>The glyph for a character, 0 when there is none.</summary>
    internal ushort Glyph(int character)
    {
        var glyph = _wideMap ? InWideMap(character) : InNarrowMap(character);
        return glyph >= GlyphCount ? (ushort)0 : _always is not null && _always.TryGetValue((ushort)glyph, out var other) ? other : (ushort)glyph;
    }

    /// <summary>Other shapes of its letters. They are read when a document first asks for one, so their mistakes are found only then.</summary>
    internal Substitution Shapes => _shapes ??= new(_tables.GetValueOrDefault("GSUB"), _at);

    internal int Advance(ushort glyph) => _hmtx.U16(4 * Math.Min(glyph, _metrics - 1));

    /// <summary>How far from the pen the outline of a glyph starts.</summary>
    internal int Bearing(ushort glyph) => _hmtx.S16(glyph < _metrics ? 4 * glyph + 2 : 4 * _metrics + 2 * (glyph - _metrics));

    /// <summary>What the font adds to the advance of two neighbours in one script.</summary>
    /// <param name="script">The script they are in.</param>
    /// <param name="left">The first.</param>
    /// <param name="right">The second.</param>
    /// <param name="taken">Kept from pair to pair along the text, and 0 where it starts anew.</param>
    internal (int Left, int Right) Kern(Script script, ushort left, ushort right, ref ulong taken) => _kerning.Between(script, left, right, ref taken);

    /// <summary>A table that only a few fonts have. An empty one when this is not among them.</summary>
    internal FontTable Extra(string tag) => _tables.GetValueOrDefault(tag);

    private FontTable Table(string tag) =>
        _tables.TryGetValue(tag, out var table) && table.Exists ? table : throw new DamagedFontException($"The font has no '{tag.TrimEnd()}' table.");

    private const uint Collection = 0x74746366;

    /// <summary>Where the fonts of a file begin.</summary>
    private static int[] Starts(ReadOnlySpan<byte> data)
    {
        const int Most = 256;
        if (data.Length < 12) throw new DamagedFontException("Not a font file.");
        if (U32(data, 0) != Collection) return Checked(data, 0) ? [0] : [];
        var count = U32(data, 8);
        if (count == 0 || count > Most || data.Length < 12 + 4 * count) throw new DamagedFontException(count > Most ? $"The file has more than {Most} fonts in it." : "The collection of fonts is cut short.");
        var starts = new int[count];
        for (var i = 0; i < starts.Length; i++) starts[i] = U32(data, 12 + 4 * i) is var start && start <= data.Length - 12 ? (int)start : throw new DamagedFontException("The collection of fonts is cut short.");
        return starts;
    }

    /// <summary>Refuses what is no font or a kind that cannot be used.</summary>
    private static bool Checked(ReadOnlySpan<byte> data, int start) =>
        U32(data, start) switch
        {
            0x00010000 or 0x74727565 or 0x4F54544F => true,
            0x774F4646 or 0x774F4632 => throw new DamagedFontException("Web fonts (.woff, .woff2) are not supported, only the files they are made from (.ttf, .otf)."),
            _ => throw new DamagedFontException("Not a TrueType or OpenType font."),
        };

    /// <summary>What they are called. Every name is there once.</summary>
    private static string[] Names(ReadOnlySpan<byte> data, int[] starts)
    {
        const int Longest = 2 * 65535 + 200; // no name that would be read ends further than this
        var names = new string[starts.Length];
        var known = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < names.Length; i++)
        {
            var name = "Font";
            for (int k = 0, tables = U16(data, starts[i] + 4); k < tables && starts[i] + 28 + 16 * k <= data.Length; k++)
            {
                var record = data[(starts[i] + 12 + 16 * k)..];
                if (!record.StartsWith("name"u8)) continue;
                var (start, length) = (U32(record, 8), U32(record, 12));
                if (start < data.Length && Math.Min(Longest, Math.Min(length, data.Length - start)) is var there) name = Read(data.Slice((int)start, (int)there)) ?? name;
                break;
            }
            names[i] = known.Add(name) ? name : $"{name}#{i + 1}"; // this sign is in none of them
        }
        return names;

        // One damaged table does not keep the others from being found.
        static string? Read(ReadOnlySpan<byte> table)
        {
            try
            {
                return ReadName(new(table.ToArray(), 0, table.Length));
            }
            catch (DamagedFontException)
            {
                return null;
            }
        }
    }

    private static ushort U16(ReadOnlySpan<byte> data, int at) => BinaryPrimitives.ReadUInt16BigEndian(data[at..]);

    private static uint U32(ReadOnlySpan<byte> data, int at) => BinaryPrimitives.ReadUInt32BigEndian(data[at..]);

    /// <param name="data">The file.</param>
    /// <param name="name">Which font of it; null when there should be only one.</param>
    private static Dictionary<string, FontTable> Directory(ReadOnlySpan<byte> data, string? name)
    {
        var starts = Starts(data);
        var start = starts[0];
        if (name is not null || starts.Length > 1)
        {
            var names = Names(data, starts);
            if (name is null || Array.IndexOf(names, name) < 0)
                throw new DamagedFontException($"{(name is null ? $"There are {names.Length} fonts in the file. Choose one of them by its name" : $"There is no font '{(name.Length > 80 ? name[..80] + "…" : name)}' in the file. There is")}: {string.Join(", ", names.Take(12))}{(names.Length > 12 ? $" and {names.Length - 12} more" : "")}.");
            start = starts[Array.IndexOf(names, name)];
        }
        Checked(data, start);
        var places = new Dictionary<string, (int Start, int Length)>(StringComparer.Ordinal);
        var directory = data[(start + 4)..];
        var count = U16(directory, 0);
        if (directory.Length < 8 + 16 * count) throw new DamagedFontException("The font file is cut short.");
        long all = 0;
        for (var i = 0; i < count; i++)
        {
            var record = directory.Slice(8 + 16 * i, 16);
            var (from, length) = (U32(record, 8), U32(record, 12));
            if (from > data.Length || length > data.Length - from) throw new DamagedFontException("The font file is cut short.");
            if (places.TryAdd(Encoding.ASCII.GetString(record[..4]), ((int)from, (int)length))) all += length;
        }
        var tables = new Dictionary<string, FontTable>(StringComparer.Ordinal);
        if (U32(data, 0) != Collection)
        {
            var file = data.ToArray();
            foreach (var (tag, (from, length)) in places) tables.Add(tag, new(file, from, length));
            return tables;
        }
        // Of a collection only what this font needs is kept.
        if (all > data.Length) throw new DamagedFontException("The tables of the font lie on one another.");
        var kept = new byte[all];
        var end = 0;
        foreach (var (tag, (from, length)) in places)
        {
            data.Slice(from, length).CopyTo(kept.AsSpan(end));
            tables.Add(tag, new(kept, end, length));
            end += length;
        }
        return tables;
    }

    /// <summary>
    /// The family as programs list it, such as <c>Liberation Sans</c>: the name in English on Windows, or the first one there is. A bold font of the four usual
    /// ones has the name of its family here, a heavier or a lighter one has a name of its own. Read again each time.
    /// </summary>
    internal string? Family => _family ?? Called(1);

    /// <summary>A name by its number, in English on Windows, or the first one there is.</summary>
    private string? Called(int number)
    {
        const int Longest = 64;
        if (!_tables.TryGetValue("name", out var names) || names.Length < 6) return null;
        string? any = null;
        try
        {
            var strings = names.From(names.U16(4));
            for (var i = 0; i < names.U16(2); i++)
            {
                var record = 6 + 12 * i;
                if (names.U16(record + 6) != number || names.U16(record + 8) > 4 * Longest) continue;
                var bytes = strings.Slice(names.U16(record + 10), names.U16(record + 8));
                var text = (names.U16(record) == 1 ? Encoding.Latin1.GetString(bytes) : Encoding.BigEndianUnicode.GetString(bytes)).Trim();
                if (text.Length is 0 or > Longest || text.Any(ch => char.IsControl(ch) || char.IsSurrogate(ch) || ch is ',' or ';' or '"' or '\uFFFE' or '\uFFFF')) continue;
                if (names.U16(record) == 3 && names.U16(record + 4) == 0x409) return text;
                any ??= text;
            }
        }
        catch (DamagedFontException) { } // names are not needed for printing, so nobody has checked them
        return any;
    }

    /// <summary>Ten numbers that say what kind of letters these are, by which another program can choose similar ones. Empty when the font does not say.</summary>
    internal ReadOnlySpan<byte> Panose => _tables.TryGetValue("OS/2", out var os2) && os2.Length >= 78 ? os2.Slice(32, 10) : default;

    /// <summary>The PostScript name in the table <c>name</c>.</summary>
    private static string? ReadName(FontTable names)
    {
        const int Most = 4096;
        if (names.Length < 6) return null;
        var strings = names.From(names.U16(4));
        for (var i = 0; i < Math.Min((int)names.U16(2), Most); i++)
        {
            var record = 6 + 12 * i;
            if (names.U16(record + 6) != 6 || names.U16(record + 8) > 200) continue;
            var bytes = strings.Slice(names.U16(record + 10), names.U16(record + 8));
            var text = names.U16(record) == 1 ? Encoding.Latin1.GetString(bytes) : Encoding.BigEndianUnicode.GetString(bytes);
            // Only what a PDF name can hold without escapes; the name is for people, nothing is looked up by it.
            var clean = string.Concat(text.Where(ch => char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_'));
            if (clean.Length is > 0 and <= 63) return clean;
        }
        return null;
    }

    private (FontTable Map, bool Wide) ReadMap()
    {
        var cmap = Table("cmap");
        FontTable? wide = null, narrow = null;
        for (var i = 0; i < cmap.U16(2); i++)
        {
            var record = 4 + 8 * i;
            var (platform, encoding) = (cmap.U16(record), cmap.U16(record + 2));
            if (platform != 0 && !(platform == 3 && encoding is 1 or 10)) continue;
            var map = cmap.From(cmap.Size(record + 4));
            var format = map.U16(0);
            if (format == 12 && wide is null)
            {
                if (map.U32(12) > (uint)(map.Length - 16) / 12) throw new DamagedFontException("The character table of the font is cut short.");
                wide = map;
            }
            else if (format == 4 && narrow is null)
            {
                if (map.Length < 16 + 4 * map.U16(6)) throw new DamagedFontException("The character table of the font is cut short.");
                narrow = map;
            }
        }
        return wide is { } w ? (w, true) : narrow is { } n ? (n, false) : throw new DamagedFontException("The font has no table of Unicode characters.");
    }

    private uint InWideMap(int character)
    {
        int low = 0, high = (int)_cmap.U32(12) - 1;
        while (low <= high)
        {
            var middle = (low + high) / 2;
            var group = 16 + 12 * middle;
            if (character < _cmap.U32(group)) high = middle - 1;
            else if (character > _cmap.U32(group + 4)) low = middle + 1;
            else return _cmap.U32(group + 8) + ((uint)character - _cmap.U32(group));
        }
        return 0;
    }

    private uint InNarrowMap(int character)
    {
        if (character > 0xFFFE) return 0;
        var size = _cmap.U16(6) & ~1; // two bytes for each segment
        int low = 0, high = size / 2 - 1;
        while (low < high)
        {
            var middle = (low + high) / 2;
            if (_cmap.U16(14 + 2 * middle) < character) low = middle + 1;
            else high = middle;
        }
        if (low >= size / 2) return 0;
        var start = _cmap.U16(16 + size + 2 * low);
        if (character < start || character > _cmap.U16(14 + 2 * low)) return 0;
        var delta = _cmap.U16(16 + 2 * size + 2 * low);
        var at = 16 + 3 * size + 2 * low;
        var range = _cmap.U16(at);
        if (range == 0) return (ushort)(character + delta);
        var place = at + range + 2 * (character - start);
        if (place + 2 > _cmap.Length) return 0;
        var glyph = _cmap.U16(place);
        return glyph == 0 ? 0u : (ushort)(glyph + delta);
    }

    /// <summary>The outline of a glyph of a .ttf as it is in the file.</summary>
    internal ReadOnlySpan<byte> GlyphData(ushort glyph) => GlyphTable(glyph).Bytes;

    internal FontTable GlyphTable(ushort glyph)
    {
        long start = _longOffsets ? _loca.U32(4 * glyph) : 2L * _loca.U16(2 * glyph);
        long end = _longOffsets ? _loca.U32(4 * glyph + 4) : 2L * _loca.U16(2 * glyph + 2);
        if (end < start || end > _glyf.Length) throw new DamagedFontException("The font has an outline outside its file.");
        return _glyf.Part((int)start, (int)(end - start));
    }

    /// <summary>
    /// A font with only these glyphs, numbered in this order after the empty box that every font starts with. Hinting stays out: it is more than half of
    /// many fonts and matters only on screens with large pixels. Tables a PDF reader does not look at stay out as well; of an .otf only the outlines are left.
    /// </summary>
    internal byte[] Subset(IReadOnlyList<ushort> glyphs, Func<int, bool>? isDrawing = null)
    {
        var order = new List<ushort>(glyphs.Count + 16) { 0 };
        order.AddRange(glyphs);
        if (_compact is not null) return _compact.Subset(order, Advance, Name, Box, MostBytes, IsDrawing, Math.Min(Descender, Ascender), Math.Max(Descender, Ascender));
        var parts = new Dictionary<ushort, ushort>(); // where a part of a composed glyph, such as an accent, will be
        for (var i = order.Count - 1; i >= 0; i--) if (!IsDrawing(i)) parts[order[i]] = (ushort)i;

        var glyf = new ByteWriter(16 * 1024);
        var offsets = new List<int> { 0 };
        for (var i = 0; i < order.Count; i++) // grows while it runs, as composed glyphs bring in their parts
        {
            if (IsDrawing(i)) WriteFrame(glyf, Advance(order[i]));
            else WriteOutline(glyf, GlyphData(order[i]), order, parts);
            while (glyf.Length % 4 != 0) glyf.Byte(0);
            if (glyf.Length > MostBytes) throw new DamagedFontException("The outlines of the font take over 64 MB."); // many characters may share one glyph
            offsets.Add(glyf.Length);
        }

        var count = order.Count;
        var longOffsets = glyf.Length > 131_070;
        var loca = new ByteWriter(count * 4 + 4);
        foreach (var offset in offsets) _ = longOffsets ? loca.U32((uint)offset) : loca.U16(offset / 2);
        var hmtx = new ByteWriter(count * 4);
        for (var i = 0; i < order.Count; i++) hmtx.U16(Advance(order[i])).U16((ushort)(IsDrawing(i) ? 0 : Bearing(order[i])));
        var head = Table("head").Slice(0, 54).ToArray();
        head.AsSpan(8, 4).Clear();
        BinaryPrimitives.WriteInt16BigEndian(head.AsSpan(50), (short)(longOffsets ? 1 : 0));
        var hhea = Table("hhea").Slice(0, 36).ToArray();
        BinaryPrimitives.WriteUInt16BigEndian(hhea.AsSpan(34), (ushort)count);
        var maxp = Table("maxp").Bytes.ToArray();
        BinaryPrimitives.WriteUInt16BigEndian(maxp.AsSpan(4), (ushort)count);
        if (maxp.Length >= 32) maxp.AsSpan(16, 12).Clear(); // room for the hinting that is no longer there
        if (maxp.Length >= 32 && isDrawing is not null) // a font of nothing but pictures may have no outlines, and now it has frames
        {
            if (BinaryPrimitives.ReadUInt16BigEndian(maxp.AsSpan(6)) < 4) maxp[7] = 4;
            if (BinaryPrimitives.ReadUInt16BigEndian(maxp.AsSpan(8)) < 1) maxp[9] = 1;
        }

        return Assemble([("glyf", glyf.ToArray()), ("head", head), ("hhea", hhea), ("hmtx", hmtx.ToArray()), ("loca", loca.ToArray()), ("maxp", maxp)]);

        bool IsDrawing(int place) => isDrawing is not null && place > 0 && place <= glyphs.Count && isDrawing(place - 1);
    }

    /// <summary>A plain box in place of a letter that is there only to be found and copied. PDFium passes over letters that have no outline.</summary>
    private void WriteFrame(ByteWriter output, int width)
    {
        const byte OnLine = 0x01;
        short right = (short)Math.Min(width, short.MaxValue), bottom = (short)Math.Clamp(Descender, short.MinValue / 2, short.MaxValue / 2), top = (short)Math.Clamp(Ascender, short.MinValue / 2, short.MaxValue / 2);
        if (top < bottom) (top, bottom) = (bottom, top);
        output.U16(1).U16(0).U16((ushort)bottom).U16((ushort)right).U16((ushort)top).U16(3).U16(0).Byte(OnLine).Byte(OnLine).Byte(OnLine).Byte(OnLine)
            .U16(0).U16(0).U16((ushort)right).U16(0)
            .U16((ushort)bottom).U16((ushort)(top - bottom)).U16(0).U16((ushort)(bottom - top));
    }

    private void WriteOutline(ByteWriter output, ReadOnlySpan<byte> data, List<ushort> order, Dictionary<ushort, ushort> parts)
    {
        if (data.Length < 10) return; // a space
        var contours = BinaryPrimitives.ReadInt16BigEndian(data);
        if (contours == 0) return; // a space as well, with nothing but its frame
        if (contours > 0)
        {
            var hints = 10 + 2 * contours;
            if (hints + 2 > data.Length) throw new DamagedFontException("The font has a damaged outline.");
            var length = BinaryPrimitives.ReadUInt16BigEndian(data[hints..]);
            if (hints + 2 + length > data.Length) throw new DamagedFontException("The font has a damaged outline.");
            var points = data[(hints + 2 + length)..];
            var count = BinaryPrimitives.ReadUInt16BigEndian(data[(hints - 2)..]) + 1;
            output.Bytes(data[..hints]).U16(0).Bytes(points[..PointBytes(points, count)]);
            return;
        }
        output.Bytes(data[..10]);
        const int WideNumbers = 0x0001, OneScale = 0x0008, More = 0x0020, TwoScales = 0x0040, Matrix = 0x0080, Hints = 0x0100;
        for (var at = 10; ;)
        {
            if (at + 4 > data.Length) throw new DamagedFontException("The font has a damaged outline.");
            var flags = BinaryPrimitives.ReadUInt16BigEndian(data[at..]);
            var part = BinaryPrimitives.ReadUInt16BigEndian(data[(at + 2)..]);
            if (part >= GlyphCount) throw new DamagedFontException("The font builds a glyph from one it does not have.");
            if (!parts.TryGetValue(part, out var place))
            {
                if (order.Count == ushort.MaxValue) throw new DamagedFontException("The document uses more glyphs of the font than one font in a PDF can have.");
                parts[part] = place = (ushort)order.Count;
                order.Add(part);
            }
            var size = 4 + ((flags & WideNumbers) != 0 ? 4 : 2) + ((flags & OneScale) != 0 ? 2 : (flags & TwoScales) != 0 ? 4 : (flags & Matrix) != 0 ? 8 : 0);
            if (at + size > data.Length) throw new DamagedFontException("The font has a damaged outline.");
            output.U16(flags & ~Hints).U16(place).Bytes(data[(at + 4)..(at + size)]);
            at += size;
            if ((flags & More) == 0) return;
        }
    }

    /// <summary>How much of the data the points of an outline take; what follows is only padding.</summary>
    private static int PointBytes(ReadOnlySpan<byte> data, int count)
    {
        const int ShortX = 0x02, ShortY = 0x04, Repeat = 0x08, SameX = 0x10, SameY = 0x20;
        int at = 0, coordinates = 0;
        while (count > 0)
        {
            if (at >= data.Length || (data[at] & Repeat) != 0 && at + 1 >= data.Length) throw new DamagedFontException("The font has a damaged outline.");
            var flags = data[at++];
            var times = (flags & Repeat) != 0 ? data[at++] + 1 : 1;
            count -= times;
            coordinates += times * (((flags & ShortX) != 0 ? 1 : (flags & SameX) != 0 ? 0 : 2) + ((flags & ShortY) != 0 ? 1 : (flags & SameY) != 0 ? 0 : 2));
        }
        return count == 0 && at + coordinates <= data.Length ? at + coordinates : throw new DamagedFontException("The font has a damaged outline.");
    }

    private static byte[] Assemble((string Tag, byte[] Data)[] tables)
    {
        var count = tables.Length;
        var power = System.Numerics.BitOperations.Log2((uint)count);
        var file = new ByteWriter(tables.Sum(table => table.Data.Length) + 256);
        file.U32(0x00010000).U16(count).U16(16 << power).U16(power).U16(16 * count - (16 << power));
        var offset = 12 + 16 * count;
        var head = 0;
        foreach (var (tag, data) in tables)
        {
            if (tag == "head") head = offset;
            file.Text(tag).U32(Checksum(data)).U32((uint)offset).U32((uint)data.Length);
            offset += (data.Length + 3) & ~3;
        }
        foreach (var (_, data) in tables)
        {
            file.Bytes(data);
            while (file.Length % 4 != 0) file.Byte(0);
        }
        var bytes = file.ToArray();
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(head + 8), 0xB1B0AFBA - Checksum(bytes));
        return bytes;
    }

    private static uint Checksum(ReadOnlySpan<byte> data)
    {
        uint sum = 0;
        for (; data.Length >= 4; data = data[4..]) sum += BinaryPrimitives.ReadUInt32BigEndian(data);
        for (var i = 0; i < data.Length; i++) sum += (uint)data[i] << (24 - 8 * i);
        return sum;
    }
}
