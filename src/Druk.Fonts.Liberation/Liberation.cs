namespace Druk.Fonts;

/// <summary>The Liberation typefaces, version 2.1.5, under the SIL Open Font License 1.1. Each font is read when it is first used.</summary>
public static class Liberation
{
    private static readonly Lazy<FontFamily> LazySans = new(() => Family("LiberationSans")), LazySerif = new(() => Family("LiberationSerif")), LazyMono = new(() => Family("LiberationMono"));

    /// <summary>Without serifs, with the widths of Arial.</summary>
    public static FontFamily Sans => LazySans.Value;

    /// <summary>With serifs, with the widths of Times New Roman.</summary>
    public static FontFamily Serif => LazySerif.Value;

    /// <summary>With letters of equal width, with the widths of Courier New.</summary>
    public static FontFamily Mono => LazyMono.Value;

    private static FontFamily Family(string name) => new(Read(name + "-Regular")) { Bold = Read(name + "-Bold"), Italic = Read(name + "-Italic"), BoldItalic = Read(name + "-BoldItalic") };

    private static Font Read(string name)
    {
        using var stream = typeof(Liberation).Assembly.GetManifestResourceStream(name) ?? throw new InvalidOperationException($"The font {name} is missing from the assembly.");
        var data = new byte[stream.Length];
        stream.ReadExactly(data);
        return Font.Load(data);
    }
}
