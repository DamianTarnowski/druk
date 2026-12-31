using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Druk.AI;

/// <summary>Numbers and dates as models write them and as people read them. Nothing is asked of the system, whose answers differ from one machine to another.</summary>
internal static partial class Values
{
    private const int MostDigits = 28; // a decimal holds that many without rounding

    private static readonly string[] Points = ["en", "ga", "cy", "mt", "gd", "zh", "ja", "ko", "th", "he", "hi", "ms"]; // languages that write 1.5, as Druk.Charts has them, and the others write 1,5
    private static readonly string[] Dots = ["de", "es", "it", "pt", "nl", "da", "tr", "id", "el", "hr", "sl", "ro"]; // that write 1.234
    private static readonly string[] Apart = ["cs", "da", "de", "fi", "fr", "nb", "nn", "no", "sk", "sv"]; // that write 12 % and not 12%
    private static readonly string[] Months = ["Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"];

    private static string Short(string language) => language.Split('-')[0].ToLowerInvariant();

    /// <summary>
    /// The number that a text stands for, or null when it is none, or when it could be two: 1,234 is one thing in English and another in Polish. A unit after it is passed over
    /// when it is the one that is known already.
    /// </summary>
    public static decimal? Number(string text, string unit = "")
    {
        var said = text.Trim();
        if (unit.Length > 0 && !char.IsAsciiDigit(unit[0]) && unit[0] is not ('+' or '-' or '.' or ',') && said.EndsWith(unit, StringComparison.OrdinalIgnoreCase)) said = said[..^unit.Length].TrimEnd();
        said = said.Replace('\u2212', '-').Replace('\u00A0', ' ').Replace('\u202F', ' ');
        if (Spaced().IsMatch(said)) said = said.Replace(" ", "").Replace(',', '.');
        else if (Grouped().IsMatch(said)) said = said.Replace(",", "");
        else if (WithComma().IsMatch(said)) said = said.Replace(',', '.');
        else if (!Plain().IsMatch(said)) return null;
        var digits = 0;
        foreach (var c in said) if (char.IsAsciiDigit(c)) digits++;
        return digits <= MostDigits && decimal.TryParse(said, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number) ? number : null;
    }

    [GeneratedRegex(@"^[+-]?[0-9]+(\.[0-9]+)?\z")]
    private static partial Regex Plain();

    [GeneratedRegex(@"^[+-]?[0-9]{1,3}( [0-9]{3})+([.,][0-9]+)?\z")]
    private static partial Regex Spaced();

    [GeneratedRegex(@"^[+-]?[0-9]{1,3}(,[0-9]{3})+\.[0-9]+\z")]
    private static partial Regex Grouped();

    /// <summary>A comma that cannot stand between thousands, because it has not three digits behind it, or too many or a zero in front of it.</summary>
    [GeneratedRegex(@"^[+-]?([0-9]+,([0-9]{1,2}|[0-9]{4,})|([0-9]{4,}|0),[0-9]+)\z")]
    private static partial Regex WithComma();

    /// <summary>A number as it is usual in a language. All its decimal places are kept, and zeros are added up to the least number of them.</summary>
    /// <param name="value">The number.</param>
    /// <param name="language">The language.</param>
    /// <param name="places">The least decimal places.</param>
    /// <param name="grouped">From how many digits before the decimal mark on thousands are set apart.</param>
    public static string Write(decimal value, string language, int places = 0, int grouped = 5)
    {
        var plain = Math.Abs(value).ToString(CultureInfo.InvariantCulture);
        var end = plain.IndexOf('.');
        if (end < 0) end = plain.Length;
        var code = Short(language);
        var text = new StringBuilder(plain.Length + 12);
        if (value < 0) text.Append('\u2212');
        for (var i = 0; i < end; i++)
        {
            if (i > 0 && end >= grouped && (end - i) % 3 == 0) text.Append(Points.Contains(code) ? ',' : Dots.Contains(code) ? '.' : '\u00A0');
            text.Append(plain[i]);
        }
        var after = plain.AsSpan(Math.Min(plain.Length, end + 1));
        if (after.Length > 0 || places > 0) text.Append(Mark(language)).Append(after).Append('0', Math.Max(0, places - after.Length));
        return text.ToString();
    }

    /// <summary>A number of a chart.</summary>
    public static string Write(double value, string language, int grouped = 5, int places = 0) =>
        // By way of the shortest text, because .NET 10 and 11 make different decimals of the same double.
        Write(decimal.Parse(Druk.Pdf.Rounding.To(Math.Clamp(value, -1e20, 1e20), Math.Abs(value) < 10_000 ? 2 : 1).ToString("R", CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture), language, places, grouped);

    /// <summary>How many of a character stand one after another at the most.</summary>
    public static int Longest(string text, char wanted)
    {
        var (longest, now) = (0, 0);
        foreach (var c in text) longest = Math.Max(longest, now = c == wanted ? now + 1 : 0);
        return longest;
    }

    /// <summary>What stands before the decimal places.</summary>
    public static char Mark(string language) => Points.Contains(Short(language)) ? '.' : ',';

    /// <summary>What stands between a number and its unit.</summary>
    public static string Before(string unit, string language) => unit.Length == 0 || unit is "%" or "‰" && !Apart.Contains(Short(language)) ? unit : "\u00A0" + unit;

    /// <summary>A day, a month or a year, written as 2026-12-31, 2026-12 or 2026, in the way of a language. One written with full stops stays as it is. Null when it is none.</summary>
    public static string? Date(string text, string language)
    {
        var said = text.Trim();
        if (DateOnly.TryParseExact(said, "d.M.yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)) return said;
        if (said.Length == 4 && !said.AsSpan().ContainsAnyExceptInRange('0', '9')) return said;
        var whole = DateOnly.TryParseExact(said, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day);
        if (!whole && !DateOnly.TryParseExact(said, "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out day)) return null;
        string Order(string form) => day.ToString(form, CultureInfo.InvariantCulture);
        return Short(language) switch
        {
            "en" => whole ? string.Create(CultureInfo.InvariantCulture, $"{day.Day}\u00A0{Months[day.Month - 1]}\u00A0{day.Year:0000}") : string.Create(CultureInfo.InvariantCulture, $"{Months[day.Month - 1]}\u00A0{day.Year:0000}"),
            "pl" or "de" or "cs" or "sk" or "ru" or "uk" or "fi" or "nb" or "nn" or "no" or "da" or "ro" or "bg" or "tr" or "hr" or "sl" or "et" or "lv" => Order(whole ? "dd.MM.yyyy" : "MM.yyyy"),
            "fr" or "es" or "it" or "pt" or "el" => Order(whole ? "dd/MM/yyyy" : "MM/yyyy"),
            "nl" => Order(whole ? "dd-MM-yyyy" : "MM-yyyy"),
            _ => said,
        };
    }
}
