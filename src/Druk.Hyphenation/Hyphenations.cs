using System.Reflection;

namespace Druk;

/// <summary>Where words are divided at the ends of lines in a dozen languages. Set one as <see cref="TextStyle.Hyphenation"/>. Each is read when it is first used.</summary>
public static class Hyphenations
{
    /// <summary>Dutch.</summary>
    public static Hyphenation Dutch => field ??= Read("nl");

    /// <summary>English as it is written in Great Britain.</summary>
    public static Hyphenation EnglishBritish => field ??= Read("en-gb", 3);

    /// <summary>English as it is written in the United States.</summary>
    public static Hyphenation EnglishAmerican => field ??= Read("en-us", 3);

    /// <summary>French.</summary>
    public static Hyphenation French => field ??= Read("fr");

    /// <summary>German, in the spelling of 1996.</summary>
    public static Hyphenation German => field ??= Read("de-1996");

    /// <summary>Italian.</summary>
    public static Hyphenation Italian => field ??= Read("it");

    /// <summary>Lithuanian.</summary>
    public static Hyphenation Lithuanian => field ??= Read("lt");

    /// <summary>Polish.</summary>
    public static Hyphenation Polish => field ??= Read("pl");

    /// <summary>Portuguese.</summary>
    public static Hyphenation Portuguese => field ??= Read("pt", 3);

    /// <summary>Slovak.</summary>
    public static Hyphenation Slovak => field ??= Read("sk", 3);

    /// <summary>Spanish.</summary>
    public static Hyphenation Spanish => field ??= Read("es");

    /// <summary>Ukrainian.</summary>
    public static Hyphenation Ukrainian => field ??= Read("uk");

    /// <summary>The one for a language given as in <see cref="Document.Language"/>, such as <c>pl</c> or <c>en-US</c>, or null when there is none for it.</summary>
    public static Hyphenation? For(string? language)
    {
        var parts = (language ?? "").Split('-', '_');
        return parts[0].ToLowerInvariant() switch
        {
            "de" => German,
            "en" => parts.TakeWhile(part => part.Length > 1).Contains("us", StringComparer.OrdinalIgnoreCase) ? EnglishAmerican : EnglishBritish, // what follows a single letter is private
            "es" => Spanish,
            "fr" => French,
            "it" => Italian,
            "lt" => Lithuanian,
            "nl" => Dutch,
            "pl" => Polish,
            "pt" => Portuguese,
            "sk" => Slovak,
            "uk" => Ukrainian,
            _ => null,
        };
    }

    private static Hyphenation Read(string name, int right = 2)
    {
        using var file = Assembly.GetExecutingAssembly().GetManifestResourceStream(name)!;
        using var reader = new StreamReader(file);
        var text = reader.ReadToEnd();
        var end = text.IndexOf("\n=\n", StringComparison.Ordinal);
        return Hyphenation.Load(text[..end], text[(end + 3)..], 2, right);
    }
}
