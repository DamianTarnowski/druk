using System.Collections.Frozen;

namespace Druk.Vector;

/// <summary>Colours as style sheets write them (CSS Color, level 4), without the ones that need a colour profile.</summary>
internal static class SvgColour
{
    private const string Names = """
        aliceblue f0f8ff antiquewhite faebd7 aqua 00ffff aquamarine 7fffd4 azure f0ffff beige f5f5dc bisque ffe4c4 black 000000 blanchedalmond ffebcd blue 0000ff
        blueviolet 8a2be2 brown a52a2a burlywood deb887 cadetblue 5f9ea0 chartreuse 7fff00 chocolate d2691e coral ff7f50 cornflowerblue 6495ed cornsilk fff8dc
        crimson dc143c cyan 00ffff darkblue 00008b darkcyan 008b8b darkgoldenrod b8860b darkgray a9a9a9 darkgreen 006400 darkgrey a9a9a9 darkkhaki bdb76b
        darkmagenta 8b008b darkolivegreen 556b2f darkorange ff8c00 darkorchid 9932cc darkred 8b0000 darksalmon e9967a darkseagreen 8fbc8f darkslateblue 483d8b
        darkslategray 2f4f4f darkslategrey 2f4f4f darkturquoise 00ced1 darkviolet 9400d3 deeppink ff1493 deepskyblue 00bfff dimgray 696969 dimgrey 696969
        dodgerblue 1e90ff firebrick b22222 floralwhite fffaf0 forestgreen 228b22 fuchsia ff00ff gainsboro dcdcdc ghostwhite f8f8ff gold ffd700 goldenrod daa520
        gray 808080 green 008000 greenyellow adff2f grey 808080 honeydew f0fff0 hotpink ff69b4 indianred cd5c5c indigo 4b0082 ivory fffff0 khaki f0e68c
        lavender e6e6fa lavenderblush fff0f5 lawngreen 7cfc00 lemonchiffon fffacd lightblue add8e6 lightcoral f08080 lightcyan e0ffff lightgoldenrodyellow fafad2
        lightgray d3d3d3 lightgreen 90ee90 lightgrey d3d3d3 lightpink ffb6c1 lightsalmon ffa07a lightseagreen 20b2aa lightskyblue 87cefa lightslategray 778899
        lightslategrey 778899 lightsteelblue b0c4de lightyellow ffffe0 lime 00ff00 limegreen 32cd32 linen faf0e6 magenta ff00ff maroon 800000 mediumaquamarine 66cdaa
        mediumblue 0000cd mediumorchid ba55d3 mediumpurple 9370db mediumseagreen 3cb371 mediumslateblue 7b68ee mediumspringgreen 00fa9a mediumturquoise 48d1cc
        mediumvioletred c71585 midnightblue 191970 mintcream f5fffa mistyrose ffe4e1 moccasin ffe4b5 navajowhite ffdead navy 000080 oldlace fdf5e6 olive 808000
        olivedrab 6b8e23 orange ffa500 orangered ff4500 orchid da70d6 palegoldenrod eee8aa palegreen 98fb98 paleturquoise afeeee palevioletred db7093
        papayawhip ffefd5 peachpuff ffdab9 peru cd853f pink ffc0cb plum dda0dd powderblue b0e0e6 purple 800080 rebeccapurple 663399 red ff0000 rosybrown bc8f8f
        royalblue 4169e1 saddlebrown 8b4513 salmon fa8072 sandybrown f4a460 seagreen 2e8b57 seashell fff5ee sienna a0522d silver c0c0c0 skyblue 87ceeb
        slateblue 6a5acd slategray 708090 slategrey 708090 snow fffafa springgreen 00ff7f steelblue 4682b4 tan d2b48c teal 008080 thistle d8bfd8 tomato ff6347
        turquoise 40e0d0 violet ee82ee wheat f5deb3 white ffffff whitesmoke f5f5f5 yellow ffff00 yellowgreen 9acd32
        """;

    private static readonly FrozenDictionary<string, Colour> Named = Names.Split((char[])[' ', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries).Chunk(2)
        .ToFrozenDictionary(pair => pair[0], pair => Colour.Hex(pair[1]), StringComparer.OrdinalIgnoreCase);

    public static bool TryRead(string text, out Colour colour)
    {
        text = text.Trim();
        colour = default;
        if (text.Equals("transparent", StringComparison.OrdinalIgnoreCase))
        {
            colour = new(0, 0, 0, 0);
            return true;
        }
        if (text.StartsWith('#'))
        {
            var digits = text.Length is 4 or 5 ? "#" + string.Concat(text.Skip(1).Select(digit => new string(digit, 2))) : text;
            if (digits.Length is not (7 or 9) || !digits.Skip(1).All(char.IsAsciiHexDigit)) return false;
            colour = Colour.Hex(digits);
            return true;
        }
        return Named.TryGetValue(text, out colour) || Function(text, out colour);
    }

    /// <summary><c>rgb()</c> and <c>hsl()</c>, with commas or with spaces, and with an opacity or without.</summary>
    private static bool Function(string text, out Colour colour)
    {
        colour = default;
        var scan = new Scanner(text);
        var hue = scan.Name() switch
        {
            var name when name.Equals("rgb", StringComparison.OrdinalIgnoreCase) || name.Equals("rgba", StringComparison.OrdinalIgnoreCase) => false,
            var name when name.Equals("hsl", StringComparison.OrdinalIgnoreCase) || name.Equals("hsla", StringComparison.OrdinalIgnoreCase) => (bool?)true,
            _ => null,
        };
        if (hue is not { } isHue || scan.Next != '(') return false;
        scan.Skip();
        Span<double> parts = stackalloc double[4];
        Span<bool> percent = stackalloc bool[4];
        parts[3] = 1;
        var count = 0;
        for (; count < 4 && scan.Number(out parts[count]); count++)
        {
            if (scan.Next == '%')
            {
                percent[count] = true;
                scan.Skip();
            }
            else if (count == 0 && isHue && scan.Rest.StartsWith("deg", StringComparison.OrdinalIgnoreCase)) scan.Skip(3);
            scan.Comma();
            if (count == 2 && scan.Next == '/') scan.Skip();
        }
        if (scan.Next != ')') return false;
        scan.Skip();
        scan.Space();
        if (!scan.Ended || count < 3) return false;
        var opacity = count == 3 ? 1 : Math.Clamp(percent[3] ? parts[3] / 100 : parts[3], 0, 1);
        if (isHue)
        {
            if (percent[0] || !percent[1] || !percent[2]) return false;
            double around = parts[0] / 30, saturation = Math.Clamp(parts[1] / 100, 0, 1), lightness = Math.Clamp(parts[2] / 100, 0, 1);
            var reach = saturation * Math.Min(lightness, 1 - lightness);
            byte Channel(double from)
            {
                var place = (from + around) % 12;
                if (place < 0) place += 12;
                return Byte(255 * (lightness - reach * Math.Max(-1, Math.Min(Math.Min(place - 3, 9 - place), 1))));
            }

            colour = new(Channel(0), Channel(8), Channel(4), opacity);
            return true;
        }
        if (percent[0] != percent[1] || percent[1] != percent[2]) return false;
        if (percent[0]) for (var i = 0; i < 3; i++) parts[i] = parts[i] * 255 / 100;
        colour = new(Byte(parts[0]), Byte(parts[1]), Byte(parts[2]), opacity);
        return true;

        static byte Byte(double value) => (byte)Math.Clamp(Math.Round(value, MidpointRounding.AwayFromZero), 0, 255);
    }
}
