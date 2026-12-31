using Druk.Pdf;
using System.Globalization;

namespace Druk.Charts;

/// <summary>An axis of round numbers.</summary>
/// <param name="From">Where it starts.</param>
/// <param name="To">Where it ends.</param>
/// <param name="Ticks">The numbers on it, from the lowest.</param>
/// <param name="Decimals">How many decimal places they need.</param>
internal sealed record Scale(double From, double To, double[] Ticks, int Decimals)
{
    /// <summary>The largest number a chart takes. Above it, neighbouring numbers are no longer apart enough.</summary>
    public const double Most = 1e15;

    /// <summary>How much of the way from the start to the end lies below a value.</summary>
    public double Share(double value) => (value - From) / (To - From);

    /// <summary>Makes one that has the values in it.</summary>
    /// <param name="low">The lowest value.</param>
    /// <param name="high">The highest one.</param>
    /// <param name="axis">What is asked for.</param>
    /// <param name="parts">Into how many parts it may be divided at the most.</param>
    /// <param name="whole">Whether all values are whole, so that no other numbers make sense.</param>
    public static Scale Make(double low, double high, Axis axis, int parts, bool whole)
    {
        (low, high) = (axis.From ?? low, axis.To ?? high);
        if (high - low <= Math.Max(Math.Abs(low), Math.Abs(high)) * 1e-9) (low, high) = (axis.From ?? (axis.To is null && low > 0 ? 0 : low), axis.To ?? (high < 0 ? 0 : high == low && low == 0 ? 1 : high));
        if (high - low <= 1e-9)
        {
            var more = Math.Max(1, Math.Abs(low));
            if (axis.To is null) high = low + more;
            else low = high - more;
        }
        // Between two ends that were asked for, there may be no multiple of a large step.
        while (axis.Step is null && Inside((high - low) / parts) < 2 && parts < 100) parts++;
        var (step, decimals) = axis.Step is { } asked ? (asked, Places([asked])) : Round((high - low) / parts, whole);
        double first = Math.Floor(low / step + 1e-9), last = Math.Ceiling(high / step - 1e-9);
        if (axis.From is not null) first = Math.Ceiling(low / step - 1e-9);
        if (axis.To is not null) last = Math.Floor(high / step + 1e-9);
        var ticks = new double[Math.Max(0, (int)(last - first) + 1)];
        for (var i = 0; i < ticks.Length; i++) ticks[i] = Rounding.To((first + i) * step, decimals);
        ticks = Array.FindAll(ticks, tick => tick >= (axis.From ?? tick) - (high - low) * 1e-9 && tick <= (axis.To ?? tick) + (high - low) * 1e-9);
        return new(axis.From ?? (ticks.Length > 0 ? ticks[0] : low), axis.To ?? (ticks.Length > 0 ? ticks[^1] : high), ticks, decimals);

        int Inside(double least)
        {
            if (axis.From is null || axis.To is null) return 2;
            var one = Round(least, whole).Step;
            return (int)Math.Min(2, Math.Floor(high / one + 1e-9) - Math.Ceiling(low / one - 1e-9) + 1);
        }
    }

    /// <summary>The next step of 1, 2, 2.5 or 5 with zeros, and how many decimal places its multiples need.</summary>
    private static (double Step, int Decimals) Round(double least, bool whole)
    {
        if (whole && least < 1) return (1, 0);
        double power = 1;
        var places = 0;
        while (power * 10 <= least) power *= 10;
        while (power / Ten(places) > least) places++; // power is 1 then
        foreach (var step in (ReadOnlySpan<double>)[1, 2, 2.5, 5])
        {
            if (step == 2.5 && whole && power == 1) continue;
            var decimals = places + (step == 2.5 && power == 1 ? 1 : 0);
            if (power * step / Ten(places) >= least * (1 - 1e-9)) return (power * step / Ten(places), decimals);
        }
        return (power * 10 / Ten(places), Math.Max(0, places - 1));
    }

    private static double Ten(int power)
    {
        var ten = 1.0;
        for (; power > 0; power--) ten *= 10;
        return ten;
    }

    /// <summary>How many decimal places it takes to write all of these, six at the most.</summary>
    public static int Places(IEnumerable<double> values)
    {
        var places = 0;
        foreach (var value in values)
            while (places < 6 && Math.Abs(value * Ten(places) - Math.Round(value * Ten(places))) > 1e-7 * Math.Max(1, Math.Abs(value * Ten(places)) * 1e-6)) places++;
        return places;
    }

    /// <summary>Writes a number the way the language has it.</summary>
    /// <param name="value">The number.</param>
    /// <param name="decimals">How many decimal places.</param>
    /// <param name="language">The language, if known.</param>
    /// <param name="grouped">Whether thousands stand apart.</param>
    public static string Write(double value, int decimals, string? language, bool grouped)
    {
        var text = Math.Abs(value).ToString("F" + decimals.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
        var minus = value < 0 && text.AsSpan().ContainsAnyInRange('1', '9');
        var end = text.IndexOf('.');
        if (end < 0) end = text.Length;
        else if (HasComma(language)) text = string.Concat(text.AsSpan(0, end), ",", text.AsSpan(end + 1));
        if (grouped) for (var at = end - 3; at > 0; at -= 3) text = text.Insert(at, "\u00A0");
        return minus ? "\u2212" + text : text;
    }

    private static bool HasComma(string? language)
    {
        if (language is null) return false;
        var end = language.IndexOf('-');
        return (end < 0 ? language : language[..end]).ToLowerInvariant() is not ("en" or "ga" or "cy" or "mt" or "gd" or "zh" or "ja" or "ko" or "th" or "he" or "hi" or "ms");
    }
}
