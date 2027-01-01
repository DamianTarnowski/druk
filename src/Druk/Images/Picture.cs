using System.Diagnostics.CodeAnalysis;
using Druk.Images;

namespace Druk;

/// <summary>
/// A picture ready to go into documents. It can be shared by any number of documents and threads. A JPEG goes in as it is, without losing quality once more,
/// but without the metadata it carries, such as the place where a photo was taken. Colours are taken as sRGB unless the file has an ICC profile.
/// </summary>
public sealed class Picture
{
    /// <summary>The most pixels a picture may have.</summary>
    public static int MaxPixels => 100_000_000;

    internal Picture(int width, int height, PictureData data, byte turn = 1)
    {
        (Data, Turn) = (data, turn);
        (Width, Height) = turn >= 5 ? (height, width) : (width, height);
    }

    /// <summary>Width in pixels, as shown.</summary>
    public int Width { get; }

    /// <summary>Height in pixels, as shown.</summary>
    public int Height { get; }

    internal PictureData Data { get; }

    /// <summary>EXIF orientation, from 1 to 8.</summary>
    internal byte Turn { get; }

    /// <summary>Reads a JPEG or PNG file.</summary>
    /// <exception cref="InvalidDataException">The file is damaged or of another kind.</exception>
    public static Picture Load(ReadOnlySpan<byte> file) => TryLoad(file, out var picture, out var problem) ? picture : throw new InvalidDataException(problem);

    /// <summary>Reads a JPEG or PNG file that may be anything, for example one uploaded by a user.</summary>
    /// <param name="file">The file.</param>
    /// <param name="picture">The picture, if it can be used.</param>
    /// <param name="problem">What is wrong with it, if it cannot.</param>
    public static bool TryLoad(ReadOnlySpan<byte> file, [NotNullWhen(true)] out Picture? picture, [NotNullWhen(false)] out string? problem)
    {
        try
        {
            picture = file switch
            {
                [0xFF, 0xD8, 0xFF, ..] => JpegFile.Read(file),
                [0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A, ..] => PngFile.Read(file),
                _ => throw new DamagedPictureException("Not a JPEG or PNG file."),
            };
            problem = null;
            return true;
        }
        catch (DamagedPictureException damage)
        {
            (picture, problem) = (null, damage.Message);
            return false;
        }
    }

    /// <summary>A picture from pixels in memory, for formats Druk does not read itself.</summary>
    /// <param name="width">Width in pixels.</param>
    /// <param name="height">Height in pixels.</param>
    /// <param name="rgba">Red, green, blue and opacity of every pixel, in sRGB, row by row from the top.</param>
    public static Picture FromPixels(int width, int height, ReadOnlySpan<byte> rgba)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(width, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(height, 1);
        if ((long)width * height > MaxPixels) throw new ArgumentException($"A picture may have at most {MaxPixels} pixels.", nameof(rgba));
        if (rgba.Length != (long)width * height * 4) throw new ArgumentException("There must be four bytes for every pixel.", nameof(rgba));
        var colours = new byte[width * height * 3];
        var opacity = new byte[width * height];
        for (int from = 0, to = 0, i = 0; i < opacity.Length; from += 4, to += 3, i++)
        {
            rgba.Slice(from, 3).CopyTo(colours.AsSpan(to));
            opacity[i] = rgba[from + 3];
        }
        return new(width, height, PngFile.Pack(width, height, 3, colours, opacity, null, null));
    }
}
