using System.IO.Compression;
using Druk.Images;
using Druk.Layout;

namespace Druk.Pixels;

using Area = Druk.Vector.Area;

/// <summary>The pixels of a picture, row by row from the top, so that a large one that is shown small never has to be there as a whole.</summary>
internal abstract class PictureRows
{
    public abstract int Width { get; }

    public abstract int Height { get; }

    /// <summary>The next row: colours as bright as they are, and their opacity.</summary>
    public abstract void Next(Span<uint> row);
}

/// <summary>
/// Pixels as a PNG file packs them, which is how Druk keeps every picture that is not a JPEG (<see cref="PngFile"/>). It has unpacked them once, so they are known to be whole.
/// </summary>
internal sealed class PackedRows : PictureRows
{
    /// <summary>One stream of packed rows.</summary>
    private sealed class Plane(byte[] packed, int width, int channels, int depth) : IDisposable
    {
        private readonly ZLibStream _stream = new(new MemoryStream(packed), CompressionMode.Decompress);
        private byte[] _line = new byte[(int)(((long)width * channels * depth + 7) / 8)], _above = new byte[(int)(((long)width * channels * depth + 7) / 8)];

        public ReadOnlySpan<byte> Next()
        {
            (_line, _above) = (_above, _line);
            var filter = _stream.ReadByte();
            if (filter < 0 || _stream.ReadAtLeast(_line, _line.Length, throwOnEndOfStream: false) < _line.Length) return _line; // cannot be
            PngFile.Unfilter((byte)Math.Min(filter, 4), _line, _above, Math.Max(1, channels * depth / 8));
            return _line;
        }

        public void Dispose() => _stream.Dispose();
    }

    private readonly Effort _effort;
    private readonly Plane _colours;
    private readonly Plane? _opacity;
    private readonly int _channels, _depth;
    private readonly uint[]? _palette;
    private int _row;

    public PackedRows(PictureData data, int width, int height, Effort effort)
    {
        (_effort, _channels, _depth, Width, Height) = (effort, data.Channels, data.Depth, width, height);
        if (data.Palette is { } palette)
        {
            (_channels, _palette) = (1, new uint[256]);
            for (var i = 0; i < 256; i++) _palette[i] = 3 * i + 2 < palette.Length ? (uint)(palette[3 * i] | palette[3 * i + 1] << 8 | palette[3 * i + 2] << 16) | 0xFF000000 : 0xFF000000;
        }
        _colours = new(data.Bytes, width, _channels, _depth);
        if (data.Mask is { } mask) _opacity = new(mask, width, 1, 8);
    }

    public override int Width { get; }

    public override int Height { get; }

    public override void Next(Span<uint> row)
    {
        _effort.Add(1 + row.Length / 16);
        var line = _colours.Next();
        if (_channels == 3)
        {
            var wide = _depth / 8;
            for (int x = 0, at = 0; x < row.Length; x++, at += 3 * wide) row[x] = (uint)(line[at] | line[at + wide] << 8 | line[at + 2 * wide] << 16) | 0xFF000000;
        }
        else if (_depth >= 8)
        {
            var wide = _depth / 8;
            for (var x = 0; x < row.Length; x++) row[x] = _palette is null ? line[x * wide] * 0x010101u | 0xFF000000 : _palette[line[x]];
        }
        else
        {
            var most = (1 << _depth) - 1;
            for (var x = 0; x < row.Length; x++)
            {
                var value = line[x * _depth >> 3] >> 8 - _depth - (x * _depth & 7) & most;
                row[x] = _palette is null ? (uint)(value * 255 / most) * 0x010101u | 0xFF000000 : _palette[value];
            }
        }
        if (_opacity is not null)
        {
            var opacity = _opacity.Next();
            for (var x = 0; x < row.Length; x++) row[x] = row[x] & 0x00FFFFFF | (uint)opacity[x] << 24;
        }
        if (++_row < Height) return;
        _colours.Dispose();
        _opacity?.Dispose();
    }

}

/// <summary>A picture, perhaps made smaller already, as <see cref="Ink"/> has pixels.</summary>
/// <param name="Width">Its width in pixels.</param>
/// <param name="Height">Its height.</param>
/// <param name="Pixels">Row by row from the top, as it was stored.</param>
/// <param name="Across">How many of its pixels the whole picture takes across. The last one may be there only in part.</param>
/// <param name="Down">And down.</param>
internal sealed record Bitmap(int Width, int Height, uint[] Pixels, double Across, double Down)
{
    /// <summary>Reads a picture as large as it has to be, or somewhat larger.</summary>
    /// <param name="picture">The picture.</param>
    /// <param name="wide">How many pixels it will take across, as it is stored.</param>
    /// <param name="high">And down.</param>
    /// <param name="effort">What the work is taken from.</param>
    public static Bitmap Read(Picture picture, double wide, double high, Effort effort)
    {
        const long MostAtOnce = 16_000_000;
        const int Widest = 2_000_000; // a row is held as a whole
        var data = picture.Data;
        var (width, height) = picture.Turn >= 5 ? (picture.Height, picture.Width) : (picture.Width, picture.Height);
        PictureRows rows;
        var shrink = 1;
        if (data.Dictionary.Contains("/DCTDecode"))
        {
            while (shrink < 8 && (width >= 2 * shrink * wide && height >= 2 * shrink * high || (long)width * height / (shrink * shrink) > MostAtOnce)) shrink *= 2;
            var jpeg = new JpegRows(data.Bytes, shrink, effort);
            (rows, shrink) = (jpeg, jpeg.Shrink);
        }
        else if (width > Widest) throw new RefusedException(DocumentRejection.TooLarge, $"A picture is {width} pixels wide, and only those of up to {Widest} can be drawn.");
        else rows = new PackedRows(data, width, height, effort);

        var profile = ColourProfile.Read(data.Profile, data.Palette is null ? data.Channels : 3);

        // So many pixels next to one another become one, which is what is seen from far away.
        double across = width / (double)shrink, down = height / (double)shrink;
        int byAcross = Fewer(across / wide), byDown = Fewer(down / high);
        while ((across / byAcross + 1) * (down / byDown + 1) > 2 * MostAtOnce) (byAcross, byDown) = (byAcross + 1, byDown + 1);
        int columns = (rows.Width + byAcross - 1) / byAcross, lines = (rows.Height + byDown - 1) / byDown;
        var pixels = new uint[columns * lines];
        var row = new uint[rows.Width];
        if (byAcross == 1 && byDown == 1)
            for (var y = 0; y < lines; y++)
            {
                Next();
                row.CopyTo(pixels.AsSpan(y * columns));
            }
        else
        {
            var sums = new int[4 * columns];
            for (var y = 0; y < lines; y++)
            {
                sums.AsSpan().Clear();
                var taken = Math.Min(byDown, rows.Height - y * byDown);
                for (var i = 0; i < taken; i++)
                {
                    Next();
                    Gather(row, sums, byAcross);
                }
                for (var x = 0; x < columns; x++)
                {
                    int count = taken * Math.Min(byAcross, rows.Width - x * byAcross), half = count / 2;
                    pixels[y * columns + x] = (uint)((sums[4 * x] + half) / count | (sums[4 * x + 1] + half) / count << 8 | (sums[4 * x + 2] + half) / count << 16) | (uint)((sums[4 * x + 3] + half) / count) << 24;
                }
            }
        }
        return new(columns, lines, pixels, across / byAcross, down / byDown);

        static int Fewer(double times) => times >= 2 ? (int)Math.Min(times, 2000) : 1;

        void Next()
        {
            rows.Next(row);
            profile?.Change(row);
            foreach (ref var pixel in row.AsSpan()) if (pixel >> 24 != 255) pixel = Ink.Times(pixel | 0xFF000000, pixel >> 24);
        }
    }

    private static void Gather(ReadOnlySpan<uint> row, Span<int> sums, int by)
    {
        for (int x = 0, to = 0; x < row.Length; to += 4)
        {
            uint one = 0, other = 0; // two colours in each, which has room for the sum of 256 pixels
            var end = Math.Min(row.Length, x + by);
            while (x < end)
            {
                for (var stop = Math.Min(end, x + 128); x < stop; x++)
                {
                    one += row[x] & 0x00FF00FF;
                    other += row[x] >> 8 & 0x00FF00FF;
                }
                sums[to] += (int)(one & 0xFFFF);
                sums[to + 1] += (int)(other & 0xFFFF);
                sums[to + 2] += (int)(one >> 16);
                sums[to + 3] += (int)(other >> 16);
                one = other = 0;
            }
        }
    }
}

/// <summary>A picture as it lies on the page, when its sides run along the rows and columns of pixels.</summary>
internal sealed class StraightPicture : Shade
{
    /// <summary>What a pixel is made of: so many of the picture from here on, each with a share, all of which make 4096.</summary>
    private readonly record struct Source(int First, int Start, int Count);

    private readonly uint[] _made;
    private readonly int _left, _top, _width;

    /// <param name="bitmap">The picture.</param>
    /// <param name="whole">The pixels that all of it takes.</param>
    /// <param name="part">Those that are seen.</param>
    /// <param name="turned">Whether its rows are columns on the page.</param>
    /// <param name="fromRight">Whether its first column, or row when turned, is on the right.</param>
    /// <param name="fromBottom">Whether its first row, or column when turned, is at the bottom.</param>
    /// <param name="effort">What the work is taken from.</param>
    public StraightPicture(Bitmap bitmap, Area whole, Area part, bool turned, bool fromRight, bool fromBottom, Effort effort)
    {
        (_left, _top, _width) = (part.Left, part.Top, part.Width);
        _made = new uint[part.Width * part.Height];
        effort.Add(1 + part.Width * part.Height / 4);
        var across = Sources(turned ? bitmap.Height : bitmap.Width, turned ? bitmap.Down : bitmap.Across, whole.Width, part.Left - whole.Left, part.Width, fromRight, out var sharesAcross);
        var down = Sources(turned ? bitmap.Width : bitmap.Height, turned ? bitmap.Across : bitmap.Down, whole.Height, part.Top - whole.Top, part.Height, fromBottom, out var sharesDown);
        effort.Add((sharesAcross.Length + sharesDown.Length) / 16);

        // First every row of the picture that is needed is made as long as it has to be, and then rows are put together.
        var kept = new Dictionary<int, int[]>();
        var spare = new Stack<int[]>();
        var sums = new int[4 * part.Width];
        for (var y = 0; y < part.Height; y++)
        {
            var source = down[y];
            foreach (var old in kept.Keys.Where(row => row < source.First || row >= source.First + source.Count).ToArray())
            {
                spare.Push(kept[old]);
                kept.Remove(old);
            }
            var to = _made.AsSpan(y * part.Width, part.Width);
            if (source.Count > 1) sums.AsSpan().Clear();
            for (var i = 0; i < source.Count; i++)
            {
                if (!kept.TryGetValue(source.First + i, out var row))
                {
                    effort.Add(1 + (sharesAcross.Length + part.Width) / 16);
                    kept[source.First + i] = row = spare.TryPop(out var used) ? used : new int[4 * part.Width];
                    Along(bitmap, source.First + i, turned, across, sharesAcross, row);
                }
                if (source.Count == 1)
                {
                    for (int x = 0, at = 0; x < to.Length; x++, at += 4) to[x] = Pixel(row[at] + 128 >> 8, row[at + 1] + 128 >> 8, row[at + 2] + 128 >> 8, row[at + 3] + 128 >> 8);
                    break;
                }
                var share = sharesDown[source.Start + i];
                for (var at = 0; at < sums.Length; at++) sums[at] += row[at] * share;
                if (y + 1 < down.Length && source.First + i >= down[y + 1].First && source.First + i < down[y + 1].First + down[y + 1].Count) continue;
                kept.Remove(source.First + i); // of very many rows that become one not all are kept
                spare.Push(row);
            }
            if (source.Count > 1) for (int x = 0, at = 0; x < to.Length; x++, at += 4) to[x] = Pixel(sums[at] + (1 << 19) >> 20, sums[at + 1] + (1 << 19) >> 20, sums[at + 2] + (1 << 19) >> 20, sums[at + 3] + (1 << 19) >> 20);
        }

        static uint Pixel(int red, int green, int blue, int opacity) => (uint)(red | green << 8 | blue << 16) | (uint)opacity << 24;
    }

    /// <summary>A row of the picture as long as it has to be, times 256.</summary>
    private static void Along(Bitmap bitmap, int row, bool turned, Source[] sources, ReadOnlySpan<int> shares, int[] to)
    {
        var (start, step) = turned ? (row, bitmap.Width) : (row * bitmap.Width, 1);
        for (int x = 0, at = 0; x < sources.Length; x++, at += 4)
        {
            var (first, from, count) = sources[x];
            var place = start + first * step;
            if (count == 1)
            {
                var pixel = bitmap.Pixels[place];
                (to[at], to[at + 1], to[at + 2], to[at + 3]) = ((int)(pixel & 255) << 8, (int)(pixel >> 8 & 255) << 8, (int)(pixel >> 16 & 255) << 8, (int)(pixel >> 24) << 8);
                continue;
            }
            int red = 8, green = 8, blue = 8, opacity = 8;
            for (var i = 0; i < count; i++, place += step)
            {
                var pixel = bitmap.Pixels[place];
                var share = shares[from + i];
                red += (int)(pixel & 255) * share;
                green += (int)(pixel >> 8 & 255) * share;
                blue += (int)(pixel >> 16 & 255) * share;
                opacity += (int)(pixel >> 24) * share;
            }
            (to[at], to[at + 1], to[at + 2], to[at + 3]) = (red >> 4, green >> 4, blue >> 4, opacity >> 4);
        }
    }

    /// <summary>What each of some pixels next to one another is made of.</summary>
    /// <param name="count">How many the picture has.</param>
    /// <param name="length">How many of them are the whole picture.</param>
    /// <param name="wanted">How many pixels the whole takes.</param>
    /// <param name="from">The first that is needed.</param>
    /// <param name="needed">How many are.</param>
    /// <param name="backwards">Whether the picture begins at the other end.</param>
    /// <param name="shares">The shares of all.</param>
    private static Source[] Sources(int count, double length, int wanted, int from, int needed, bool backwards, out int[] shares)
    {
        const int All = 4096;
        var sources = new Source[needed];
        var gathered = new List<int>(2 * needed);
        var each = length / wanted;
        for (var i = 0; i < needed; i++)
        {
            var at = backwards ? wanted - 1 - from - i : from + i;
            var start = gathered.Count;
            if (Math.Abs(each - 1) < 1e-9 || each <= Small) // one for one, or large squares
            {
                sources[i] = new(Math.Clamp((int)Math.Floor((at + 0.5) * each), 0, count - 1), start, 1);
                continue;
            }
            int first, last;
            if (each < 1) // between the middles of two
            {
                var place = (at + 0.5) * each - 0.5;
                var before = (int)Math.Floor(place);
                (first, last) = (Math.Clamp(before, 0, count - 1), Math.Clamp(before + 1, 0, count - 1));
                if (first < last)
                {
                    var share = (int)((place - before) * All + 0.5);
                    gathered.Add(All - share);
                    gathered.Add(share);
                }
            }
            else // as much of each as the pixel covers
            {
                double left = at * each, right = Math.Min(left + each, length);
                (first, last) = (Math.Clamp((int)Math.Floor(left), 0, count - 1), Math.Clamp((int)Math.Ceiling(right) - 1, 0, count - 1));
                if (first < last)
                {
                    var given = 0; // rounded from the left edge on, so that however many there are, all of them make the whole and none is below nothing
                    for (var one = first; one <= last; one++)
                    {
                        var now = one == last ? All : (int)((Math.Min(one + 1, right) - left) / (right - left) * All + 0.5);
                        gathered.Add(now - given);
                        given = now;
                    }
                }
            }
            sources[i] = new(first, start, Math.Max(1, last - first + 1));
        }
        shares = [.. gathered];
        return sources;
    }

    /// <summary>With pixels made over four times as large as they were, a picture is shown as the squares it is made of: a small sign stays sharp, and nothing can help a photo.</summary>
    internal const double Small = 0.25;

    public override void Row(int x, int y, Span<uint> colours) => _made.AsSpan((y - _top) * _width + x - _left, colours.Length).CopyTo(colours);
}

/// <summary>A picture that lies on the page in any other way.</summary>
/// <param name="bitmap">The picture.</param>
/// <param name="back">From the pixels of the page to those of the picture.</param>
internal sealed class TurnedPicture(Bitmap bitmap, Transform back) : Shade
{
    public override void Row(int x, int y, Span<uint> colours)
    {
        double startX = back.A * (x + 0.5) + back.C * (y + 0.5) + back.E, startY = back.B * (x + 0.5) + back.D * (y + 0.5) + back.F;
        var isSharp = back.Growth <= StraightPicture.Small;
        for (var i = 0; i < colours.Length; i++)
        {
            double left = startX + i * back.A, top = startY + i * back.B;
            if (isSharp)
            {
                colours[i] = At((int)Math.Floor(left), (int)Math.Floor(top));
                continue;
            }
            int across = (int)Math.Floor((left - 0.5) * 256), down = (int)Math.Floor((top - 0.5) * 256), column = across >> 8, row = down >> 8;
            uint right = (uint)(across & 255), below = (uint)(down & 255);
            colours[i] = Mix(Mix(At(column, row), At(column + 1, row), right), Mix(At(column, row + 1), At(column + 1, row + 1), right), below);
        }

        static uint Mix(uint one, uint other, uint share)
        {
            const uint Two = 0x00FF00FF;
            return ((one & Two) * (256 - share) + (other & Two) * share + 0x00800080 >> 8 & Two) | (one >> 8 & Two) * (256 - share) + (other >> 8 & Two) * share + 0x00800080 & ~Two;
        }
    }

    private uint At(int column, int row) => bitmap.Pixels[Math.Clamp(row, 0, bitmap.Height - 1) * bitmap.Width + Math.Clamp(column, 0, bitmap.Width - 1)];
}
