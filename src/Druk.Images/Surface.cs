using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Druk.Vector;

namespace Druk.Pixels;

using Area = Druk.Vector.Area;

/// <summary>Pixels that are being painted, as <see cref="Ink"/> has them.</summary>
internal sealed class Surface(Area area, uint[] pixels)
{
    public Area Area => area;

    /// <summary>At least as many as there are in the area.</summary>
    public uint[] Pixels => pixels;

    /// <summary>The part on which something may have been painted.</summary>
    public Area Touched { get; private set; }

    public Span<uint> Row(int y, int from, int to) => pixels.AsSpan((y - area.Top) * area.Width + from - area.Left, to - from);

    public void Touch(Area part)
    {
        if (part.IsNothing) return;
        Touched = Touched.IsNothing ? part : new(Math.Min(Touched.Left, part.Left), Math.Min(Touched.Top, part.Top), Math.Max(Touched.Right, part.Right), Math.Max(Touched.Bottom, part.Bottom));
    }
}

/// <summary>How much of each pixel is let through, up to 255.</summary>
internal sealed class Mask(Area area)
{
    public Area Area => area;

    public byte[] Shares { get; } = new byte[area.Width * area.Height];

    public Span<byte> Row(int y, int from, int to) => Shares.AsSpan((y - area.Top) * area.Width + from - area.Left, to - from);
}

/// <summary>
/// A colour in one number: red in the lowest eight bits, then green, blue and opacity. While it is being painted with, a colour is made darker by what is seen through it,
/// so that laying one over another takes a single multiplication. Everything is counted in whole numbers.
/// </summary>
internal static class Ink
{
    private const uint Two = 0x00FF00FF;

    /// <summary>A colour as opaque as this says, up to 255.</summary>
    public static uint Of(Colour colour, uint opacity = 255) => Times((uint)(colour.Red | colour.Green << 8 | colour.Blue << 16) | 0xFF000000, opacity);

    public static uint Opacity(double share) => (uint)Math.Round(Math.Clamp(share, 0, 1) * 255);

    /// <summary>So much of a colour, up to 255, its opacity included.</summary>
    public static uint Times(uint colour, uint share)
    {
        if (share == 255) return colour;
        uint one = (colour & Two) * share + 0x00800080, other = (colour >> 8 & Two) * share + 0x00800080;
        return (one + (one >> 8 & Two)) >> 8 & Two | other + (other >> 8 & Two) & ~Two;
    }

    /// <summary>A share of a share.</summary>
    public static uint Share(uint a, uint b)
    {
        var both = a * b + 128;
        return both + (both >> 8) >> 8;
    }

    public static uint Over(uint upper, uint lower) => upper + Times(lower, 255 - (upper >> 24));

    /// <summary>Lays one colour over some pixels.</summary>
    public static void Cover(Span<uint> row, uint ink)
    {
        var left = 255 - (ink >> 24);
        if (left == 0)
        {
            row.Fill(ink);
            return;
        }
        uint last = 0, made = ink; // neighbours are mostly alike
        foreach (ref var pixel in row)
        {
            if (pixel != last) (last, made) = (pixel, ink + Times(pixel, left));
            pixel = made;
        }
    }

    /// <summary>Colours as bright as they are, whatever the opacity, which is how files keep them.</summary>
    public static void Brighten(Span<uint> pixels)
    {
        for (var at = 0; at < pixels.Length; at++)
        {
            var pixel = pixels[at];
            var opacity = pixel >> 24;
            if (opacity is 0 or 255) continue;
            pixels[at] = Whole(pixel & 255) | Whole(pixel >> 8 & 255) << 8 | Whole(pixel >> 16 & 255) << 16 | opacity << 24;

            uint Whole(uint part) => Math.Min(255, (part * 255 + opacity / 2) / opacity);
        }
    }

    /// <summary>Four bytes for every pixel.</summary>
    public static byte[] Bytes(ReadOnlySpan<uint> pixels)
    {
        var bytes = MemoryMarshal.AsBytes(pixels).ToArray();
        if (!BitConverter.IsLittleEndian) BinaryPrimitives.ReverseEndianness(pixels, MemoryMarshal.Cast<byte, uint>(bytes.AsSpan()));
        return bytes;
    }

    public static ReadOnlySpan<uint> Pixels(byte[] bytes)
    {
        var pixels = MemoryMarshal.Cast<byte, uint>(bytes);
        if (BitConverter.IsLittleEndian) return pixels;
        var turned = new uint[pixels.Length];
        BinaryPrimitives.ReverseEndianness(pixels, turned);
        return turned;
    }
}
