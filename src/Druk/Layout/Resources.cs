using System.Text;
using Druk.Pdf;

namespace Druk.Layout;

/// <summary>Fonts, pictures and degrees of opacity of one document. All pages share one list of them.</summary>
internal sealed partial class Resources
{
    private readonly Dictionary<Font, FontUse> _fonts = [];
    private readonly Dictionary<Picture, int> _pictures = [];
    private readonly Dictionary<double, int> _opacities = [];

    public FontUse Use(Font font)
    {
        if (!_fonts.TryGetValue(font, out var use)) _fonts[font] = use = new(font, _fonts.Count + 1);
        return use;
    }

    public int Picture(Picture picture) => Number(_pictures, picture);

    public int Opacity(double opacity) => Number(_opacities, opacity);

    internal static int Number<T>(Dictionary<T, int> numbers, T key) where T : notnull
    {
        if (!numbers.TryGetValue(key, out var number)) numbers[key] = number = numbers.Count + 1;
        return number;
    }

    public void Write(PdfFile file, int self)
    {
        var text = new StringBuilder("<<");
        if (_fonts.Values.Any(use => use.IsUsed))
        {
            text.Append("/Font <<");
            foreach (var use in _fonts.Values.Where(use => use.IsUsed))
            {
                var number = file.Reserve();
                use.Write(file, number);
                if (_drawings is not null) (_written ??= [])[use] = number;
                text.Append("/F").Append(use.Index).Append(' ').Append(number).Append(" 0 R ");
            }
            text.Append(">> ");
        }
        if (_pictures.Count > 0 || _drawings is not null)
        {
            text.Append("/XObject <<");
            foreach (var (picture, index) in _pictures) text.Append("/P").Append(index).Append(' ').Append(Write(file, picture.Data)).Append(" 0 R ");
            WriteDrawings(file, text);
            text.Append(">> ");
        }
        if (_opacities.Count > 0)
        {
            text.Append("/ExtGState <<");
            foreach (var (opacity, index) in _opacities)
            {
                var value = PdfFile.Number(opacity, 3);
                text.Append("/G").Append(index).Append(" <</ca ").Append(value).Append(" /CA ").Append(value).Append(">> ");
            }
            text.Append(">> ");
        }
        file.Set(self, text.Append(">>").ToString());
    }

    private static int Write(PdfFile file, Images.PictureData data)
    {
        const string Kind = "/Type /XObject /Subtype /Image ";
        var colours = data.Channels == 3 || data.Palette is not null ? "/DeviceRGB" : "/DeviceGray";
        if (data.Profile is { } profile) colours = $"[/ICCBased {file.AddStream($"/N {(colours == "/DeviceRGB" ? 3 : 1)}", profile)} 0 R]";
        if (data.Palette is { } palette) colours = $"[/Indexed {colours} {palette.Length / 3 - 1} <{Convert.ToHexString(palette)}>]";
        if (data.Palette is not null && file.IsProtected) colours = $"{file.Add(colours)} 0 R"; // text in the dictionary of a stream is not encrypted with the stream
        var mask = data.Mask is null ? "" : $" /SMask {file.AddStream(Kind + data.MaskDictionary + " /ColorSpace /DeviceGray", data.Mask, pack: false)} 0 R";
        return file.AddStream(Kind + data.Dictionary + " /ColorSpace " + colours + mask, data.Bytes, pack: false);
    }
}
