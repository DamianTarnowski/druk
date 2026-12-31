namespace Druk.Pixels;

/// <summary>The ways in which a colour can mix with the one under it (ISO 32000-1, 11.3.5).</summary>
internal static class Blending
{
    /// <summary>Lays a colour over another one. Both are as <see cref="Ink"/> has them.</summary>
    public static uint Over(string mode, uint upper, uint lower)
    {
        uint above = upper >> 24, below = lower >> 24;
        if (above == 0) return lower;
        if (below == 0) return upper;
        double opacity = above / 255.0, under = below / 255.0;
        Span<double> source = [Part(upper, 0) / opacity, Part(upper, 8) / opacity, Part(upper, 16) / opacity], back = [Part(lower, 0) / under, Part(lower, 8) / under, Part(lower, 16) / under], mixed = stackalloc double[3];
        Mix(mode, source, back, mixed);
        var all = above + below - Ink.Share(above, below);
        uint made = all << 24;
        for (var i = 0; i < 3; i++)
        {
            var value = (1 - opacity) * under * back[i] + (1 - under) * opacity * source[i] + opacity * under * mixed[i];
            made |= Math.Min(all, (uint)Math.Round(Math.Max(0, value) * 255)) << 8 * i;
        }
        return made;

        static double Part(uint colour, int bits) => (colour >> bits & 255) / 255.0;
    }

    private static void Mix(string mode, ReadOnlySpan<double> source, ReadOnlySpan<double> back, Span<double> mixed)
    {
        switch (mode)
        {
            case "Hue":
                Saturated(source, Depth(back), mixed);
                Bright(mixed, Light(back), mixed);
                return;
            case "Saturation":
                Saturated(back, Depth(source), mixed);
                Bright(mixed, Light(back), mixed);
                return;
            case "Color":
                Bright(source, Light(back), mixed);
                return;
            case "Luminosity":
                Bright(back, Light(source), mixed);
                return;
        }
        for (var i = 0; i < 3; i++) mixed[i] = One(mode, source[i], back[i]);
    }

    private static double One(string mode, double source, double back) => mode switch
    {
        "Multiply" => source * back,
        "Screen" => Screen(source, back),
        "Overlay" => Hard(back, source),
        "Darken" => Math.Min(source, back),
        "Lighten" => Math.Max(source, back),
        "ColorDodge" => back <= 0 ? 0 : source >= 1 ? 1 : Math.Min(1, back / (1 - source)),
        "ColorBurn" => back >= 1 ? 1 : source <= 0 ? 0 : 1 - Math.Min(1, (1 - back) / source),
        "HardLight" => Hard(source, back),
        "SoftLight" => source <= 0.5 ? back - (1 - 2 * source) * back * (1 - back) : back + (2 * source - 1) * ((back <= 0.25 ? ((16 * back - 12) * back + 4) * back : Math.Sqrt(back)) - back),
        "Difference" => Math.Abs(source - back),
        "Exclusion" => source + back - 2 * source * back,
        _ => source,
    };

    private static double Screen(double a, double b) => a + b - a * b;

    private static double Hard(double source, double back) => source <= 0.5 ? 2 * source * back : Screen(2 * source - 1, back);

    private static double Light(ReadOnlySpan<double> colour) => 0.3 * colour[0] + 0.59 * colour[1] + 0.11 * colour[2];

    /// <summary>How far a colour is from grey.</summary>
    private static double Depth(ReadOnlySpan<double> colour) => Math.Max(colour[0], Math.Max(colour[1], colour[2])) - Math.Min(colour[0], Math.Min(colour[1], colour[2]));

    /// <summary>A colour made as bright as this, and brought back to where colours are.</summary>
    private static void Bright(ReadOnlySpan<double> colour, double light, Span<double> made)
    {
        var more = light - Light(colour);
        for (var i = 0; i < 3; i++) made[i] = colour[i] + more;
        double now = Light(made), least = Math.Min(made[0], Math.Min(made[1], made[2])), most = Math.Max(made[0], Math.Max(made[1], made[2]));
        for (var i = 0; i < 3; i++)
        {
            if (least < 0) made[i] = now + (made[i] - now) * now / (now - least);
            if (most > 1) made[i] = now + (made[i] - now) * (1 - now) / (most - now);
        }
    }

    /// <summary>A colour made as far from grey as this.</summary>
    private static void Saturated(ReadOnlySpan<double> colour, double depth, Span<double> made)
    {
        double own = Depth(colour), least = Math.Min(colour[0], Math.Min(colour[1], colour[2]));
        for (var i = 0; i < 3; i++) made[i] = own > 0 ? (colour[i] - least) * depth / own : 0;
    }
}
