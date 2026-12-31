using Druk.Pdf;

namespace Druk.Typography;

/// <summary>
/// Writes PostScript outlines anew (Adobe Technical Note 5177). An outline is a small program: it calls pieces shared with others, may be made of two other glyphs,
/// and carries hints. What comes out only draws. Pieces are put where they are called for, because repeated bytes cost little once the font is compressed.
/// </summary>
internal sealed class OutlineWriter(CompactFont font, ByteWriter output, int mostBytes)
{
    private const int MostOperands = 48, MostCalls = 10; // both from Appendix B
    private const int MostSteps = 50_000_000; // for all outlines of a document; those of a font with all of Chinese, Japanese and Korean take 19 million
    private const int CallSteps = 10; // finding a piece takes longer than reading a number
    private const int NamesInEncoding = 150;

    private readonly double[] _operands = new double[MostOperands];
    private int _count, _stems, _steps;
    private bool _started, _moved, _composed;
    private (double X, double Y) _pen, _ahead; // where the pen is, and what the next move has to add
    private ushort[]? _named;

    /// <param name="glyph">Which outline.</param>
    /// <param name="width">Its width, unless it is the one the font takes for granted.</param>
    public void Write(ushort glyph, int? width)
    {
        if (width is { } own) Number(own);
        (_pen, _composed) = (default, false);
        Draw(glyph, default);
        output.Byte(14);
        if (output.Length > mostBytes) throw new DamagedFontException("The outlines of the font take over 64 MB."); // many characters may share one glyph
    }

    /// <summary>A plain box as wide as the letter, for one that is there only to be found and copied.</summary>
    /// <param name="wide">How wide the letter is.</param>
    /// <param name="bottom">Where the box begins.</param>
    /// <param name="top">Where it ends.</param>
    /// <param name="width">Its width, unless it is the one the font takes for granted.</param>
    public void Frame(int wide, int bottom, int top, int? width)
    {
        if (width is { } own) Number(own);
        Number(0);
        Number(bottom);
        output.Byte(21); // rmoveto
        foreach (var step in (ReadOnlySpan<int>)[wide, 0, 0, top - bottom, -wide, 0]) Number(step);
        output.Byte(5).Byte(14); // rlineto, endchar
    }

    private void Draw(ushort glyph, (double X, double Y) origin)
    {
        (_count, _stems, _started, _moved, _ahead) = (0, 0, false, false, (origin.X - _pen.X, origin.Y - _pen.Y));
        Run(font.Outline(glyph), font.Own(glyph), 0);
    }

    /// <returns>Whether the glyph has ended, and not only this piece of it.</returns>
    private bool Run(ReadOnlySpan<byte> code, CompactIndex own, int depth)
    {
        for (var at = 0; at < code.Length;)
        {
            if (++_steps > MostSteps) throw new DamagedFontException("The outlines of the font take far too much work.");
            var first = code[at++];
            if (first >= 32 || first == 28)
            {
                var bytes = first switch { 28 => 2, 255 => 4, >= 247 => 1, _ => 0 };
                if (at + bytes > code.Length || _count == MostOperands) throw Damaged();
                var value = 0;
                for (var i = 0; i < bytes; i++) value = value << 8 | code[at++];
                _operands[_count++] = first switch
                {
                    28 => (short)value,
                    255 => value / 65_536.0,
                    >= 251 => (251 - first) * 256 - value - 108,
                    >= 247 => (first - 247) * 256 + value + 108,
                    _ => first - 139,
                };
                continue;
            }
            switch (first)
            {
                case 1 or 3 or 18 or 23: // hints
                    Stems();
                    break;
                case 19 or 20: // which hints count from here on, a bit for each
                    Stems();
                    at += (_stems + 7) / 8;
                    if (at > code.Length) throw Damaged();
                    break;
                case 4 or 21 or 22:
                    var from = Width(first == 21 ? 2 : 1);
                    Move(first == 4 ? 0 : _operands[from], first == 22 ? 0 : _operands[_count - 1]);
                    _count = 0;
                    break;
                case 10 or 29:
                    if (depth == MostCalls || _count == 0) throw Damaged();
                    _steps += CallSteps;
                    var pieces = first == 10 ? own : font.Shared;
                    var piece = _operands[--_count] + (pieces.Count < 1240 ? 107 : pieces.Count < 33_900 ? 1131 : 32_768);
                    if (piece != Math.Floor(piece) || piece < 0 || piece >= pieces.Count) throw Damaged();
                    if (Run(pieces[(int)piece], own, depth + 1)) return true;
                    break;
                case 11:
                    return false;
                case 14:
                    End();
                    return true;
                case 12:
                    if (at == code.Length) throw Damaged();
                    if (code[at++] is not 0 and var second) Path(1200 + second);
                    else _count = 0; // once a hint for the dots of i and j
                    break;
                default:
                    Path(first);
                    break;
            }
        }
        return false;
    }

    /// <summary>The first operator of an outline may have the width of the glyph before what it needs. Says where the rest starts.</summary>
    private int Width(int wanted)
    {
        var from = !_started && _count == wanted + 1 ? 1 : 0;
        if (_count - from != wanted) throw Damaged();
        _started = true;
        return from;
    }

    private void Stems()
    {
        if (_started && _count % 2 != 0) throw Damaged();
        _started = true;
        _stems += _count / 2;
        _count = 0;
    }

    /// <summary>Four numbers at the end stand for a letter with an accent: how far to move the accent, and the codes of the two in the Standard Encoding.</summary>
    private void End()
    {
        if (_count < 4)
        {
            Width(0);
            return;
        }
        var from = Width(4);
        var (origin, letter, accent) = ((_operands[from], _operands[from + 1]), Coded(_operands[from + 2]), Coded(_operands[from + 3]));
        if (_composed) throw Damaged();
        _composed = true;
        Draw(letter, default);
        Draw(accent, origin);
    }

    private ushort Coded(double code)
    {
        // The encoding (Appendix B of Technical Note 5176) goes through the names in order and leaves some codes out: runs of codes with the first name of each.
        var name = code switch
        {
            >= 32 and <= 126 => code - 31,
            >= 161 and <= 175 => code - 65,
            >= 177 and <= 180 => code - 66,
            >= 182 and <= 189 => code - 67,
            191 => 123,
            >= 193 and <= 200 => code - 69,
            202 or 203 => code - 70,
            >= 205 and <= 208 => code - 71,
            225 => 138,
            227 => 139,
            >= 232 and <= 235 => code - 92,
            241 => 144,
            245 => 145,
            >= 248 and <= 251 => code - 102,
            _ => 0,
        };
        _named ??= font.Named(NamesInEncoding);
        return name == Math.Floor(name) && _named[(int)name] is var glyph and not 0 ? glyph : throw new DamagedFontException("The font builds a glyph from one it does not have.");
    }

    private void Move(double x, double y)
    {
        _moved = true;
        (x, y, _ahead) = (x + _ahead.X, y + _ahead.Y, default);
        _pen = (_pen.X + x, _pen.Y + y);
        if (x != 0 || y == 0) Number(x);
        if (y != 0) Number(y);
        output.Byte((byte)(y == 0 ? 22 : x == 0 ? 4 : 21));
    }

    private void Path(int kind)
    {
        var count = _count;
        var fine = kind switch
        {
            5 => count >= 2 && count % 2 == 0, // lines
            6 or 7 => count >= 1, // lines across and up in turn
            8 => count >= 6 && count % 6 == 0, // curves
            24 => count >= 8 && count % 6 == 2, // curves and a line
            25 => count >= 8 && count % 2 == 0, // lines and a curve
            26 or 27 or 30 or 31 => count >= 4 && count % 4 <= 1, // curves that start or end straight up or across
            1234 => count == 7, // two curves that a small size may turn into a line
            1235 => count == 13,
            1236 => count == 9,
            1237 => count == 11,
            1203 or 1204 or 1205 or (>= 1209 and <= 1230) => throw new DamagedFontException("The font computes its outlines as it draws them, which is not supported."),
            _ => false,
        };
        if (!fine) throw Damaged();
        _started = true;
        if (!_moved) Move(0, 0);
        double x = 0, y = 0;
        for (var i = 0; i < count; i++)
        {
            Number(_operands[i]);
            if (IsUp(kind, i, count)) y += _operands[i];
            else if (kind != 1235 || i < 12) x += _operands[i];
        }
        if (kind == 1237) // the last number goes the way the rest has gone further, and the other way the end is level with the start
        {
            var last = _operands[10];
            (x, y) = Math.Abs(x - last) > Math.Abs(y) ? (x, 0.0) : (0.0, y + last);
        }
        if (kind is 1234 or 1236) y = 0; // these end level with their start
        _pen = (_pen.X + x, _pen.Y + y);
        if (kind >= 1200) output.Byte(12);
        output.Byte((byte)(kind % 1200));
        _count = 0;
        if (output.Length > mostBytes) throw new DamagedFontException("The outlines of the font take over 64 MB.");
    }

    /// <summary>Whether a number of an operator goes up and not across.</summary>
    private static bool IsUp(int kind, int index, int count)
    {
        var odd = count % 4;
        switch (kind)
        {
            case 7:
                return index % 2 == 0;
            case 26: // up, both, up; one more across at the start
                return index >= odd && (index - odd) % 4 != 1;
            case 27: // across, both, across; one more up at the start
                return index < odd || (index - odd) % 4 == 2;
            case 30 or 31: // each curve ends where the next one starts, up or across in turn; one more at the end, the other way
                var across = index / 4 % 2 == 0 == (kind == 31);
                return odd == 1 && index == count - 1 ? across : across ? index % 4 >= 2 : index % 2 == 0;
            case 1234:
                return index == 2;
            case 1236:
                return index is 1 or 3 or 7;
            default:
                return index % 2 == 1;
        }
    }

    private void Number(double value)
    {
        if (Math.Abs(value) >= 32_768) throw Damaged();
        if (value != Math.Floor(value))
        {
            output.Byte(255).U32((uint)(int)(value * 65_536));
            return;
        }
        var whole = (int)value;
        switch (Math.Abs(whole))
        {
            case <= 107:
                output.Byte((byte)(whole + 139));
                break;
            case <= 1131:
                var rest = Math.Abs(whole) - 108;
                output.Byte((byte)((whole > 0 ? 247 : 251) + (rest >> 8))).Byte((byte)rest);
                break;
            default:
                output.Byte(28).U16(whole);
                break;
        }
    }

    private static DamagedFontException Damaged() => new("The font has a damaged outline.");
}
