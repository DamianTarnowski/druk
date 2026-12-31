namespace Druk.Fonts;

/// <summary>Noto Color Emoji, version 2.055, under the SIL Open Font License 1.1.</summary>
public static class Noto
{
    private static readonly Lazy<FontFamily> LazyEmoji = new(() => new(Read("NotoColorEmoji")));

    /// <summary>
    /// Emoji in colours. Put it into <see cref="Document.Fallback"/>, after typefaces with letters: it has figures as well, which are meant for signs such as 1️⃣. It is read
    /// when it is first used.
    /// </summary>
    public static FontFamily Emoji => LazyEmoji.Value;

    private static Font Read(string name)
    {
        using var stream = typeof(Noto).Assembly.GetManifestResourceStream(name) ?? throw new InvalidOperationException($"The font {name} is missing from the assembly.");
        var data = new byte[stream.Length];
        stream.ReadExactly(data);
        return Font.Load(data);
    }
}
