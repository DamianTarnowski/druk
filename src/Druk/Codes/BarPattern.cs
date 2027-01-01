using System.Globalization;
using Druk.Layout;

namespace Druk.Codes;

/// <summary>The bars of a code: Code 128 after ISO/IEC 15417, EAN after ISO/IEC 15420, and what GS1 writes into Code 128 after its General Specifications.</summary>
internal sealed class BarPattern
{
    /// <summary>How many modules a digit of EAN takes, and how much longer the bars at its ends and in its middle are when digits stand between them.</summary>
    public const int Digit = 7, Longer = 5;

    private const int Mark = 256; // FNC1, among the characters of the text

    // Bars and spaces of the values 0 to 105 of Code 128, and of the end.
    private const string Shapes128 =
        "212222222122222221121223121322131222122213122312132212221213221312231212112232122132122231113222123122123221223211221132221231213212223112312131311222321122" +
        "321221312212322112322211212123212321232121111323131123131321112313132113132311211313231113231311112133112331132131113123113321133121313121211331231131213113" +
        "213311213131311123311321331121312113312311332111314111221411431111111224111422121124121421141122141221112214112412122114122411142112142211241211221114413111" +
        "241112134111111242121142121241114212124112124211411212421112421211212141214121412121111143111341131141114113114311411113411311113141114131311141411131211412" +
        "211214211232";

    // The digits 0 to 9 of EAN: space, bar, space, bar. Backwards they are the second set, and as bar, space, bar, space the third.
    private static readonly byte[][] Digits = [[3, 2, 1, 1], [2, 2, 2, 1], [2, 1, 2, 2], [1, 4, 1, 1], [1, 1, 3, 2], [1, 2, 3, 1], [1, 1, 1, 4], [1, 3, 1, 2], [1, 2, 1, 3], [3, 1, 1, 2]];

    // Which of the six digits on the left come from the second set; that is how the first of the thirteen is written.
    private static readonly byte[] Second = [0b000000, 0b001011, 0b001101, 0b001110, 0b010011, 0b011001, 0b011100, 0b010101, 0b010110, 0b011010];

    private BarPattern(List<byte> widths, (string, int)[] groups, int left, int right)
    {
        (Widths, Groups, Left, Right) = ([.. widths], groups, left, right);
        foreach (var width in widths) Modules += width;
    }

    /// <summary>Bar, space, bar and so on, in modules.</summary>
    public byte[] Widths { get; }

    public int Modules { get; }

    /// <summary>The quiet zone before the bars.</summary>
    public int Left { get; }

    public int Right { get; }

    /// <summary>What to print under the bars, and how many modules after the first bar it starts.</summary>
    public (string Text, int At)[] Groups { get; }

    public bool IsEan { get; private init; }

    /// <summary>Whether the bar that starts here is one of those that reach down between the digits.</summary>
    public bool IsLong(int at) => IsEan && (at < 3 || at >= Modules - 3 || Math.Abs(at - Modules / 2) <= 2);

    public static BarPattern Make(Barcode code)
    {
        var text = code.Text ?? "";
        switch (code.Kind)
        {
            case BarcodeKind.Code128:
                if (text.Length is 0 or > 1000) throw Wrong(text.Length == 0 ? "A barcode has no text." : "The text of a barcode is over 1000 characters long.");
                foreach (var ch in text) if (ch > 127) throw Wrong($"Code 128 has no character U+{(int)ch:X4}{(char.IsSurrogate(ch) ? "" : $" ({ch})")}; it knows only ASCII.");
                return Code128([.. text], text, code);
            case BarcodeKind.Gs1128:
                return Code128(Gs1(text), text.Replace("\\(", "(").Replace("\\)", ")"), code);
            case BarcodeKind.Ean13:
                return Ean(WithCheck(text, 13), code);
            case BarcodeKind.Ean8:
                return Ean(WithCheck(text, 8), code);
            default:
                throw new RefusedException(DocumentRejection.WrongNumber, $"There is no barcode {code.Kind}.");
        }
    }

    private static RefusedException Wrong(string message) => new(DocumentRejection.WrongBarcode, message);

    // EAN

    private static string WithCheck(string text, int length)
    {
        if (text.Length != length && text.Length != length - 1 || !text.All(char.IsAsciiDigit)) throw Wrong($"EAN-{length} takes {length - 1} digits, or {length} with the check digit, and nothing else. This is '{Short(text)}'.");
        var check = CheckDigit(text.AsSpan(0, length - 1));
        if (text.Length == length && text[^1] != check) throw Wrong($"The check digit of {text} is wrong: it should be {check}.");
        return text[..(length - 1)] + check;
    }

    /// <summary>Counted from the end, digits weigh 3 and 1 in turn, and with this one they add up to a multiple of ten.</summary>
    private static char CheckDigit(ReadOnlySpan<char> digits)
    {
        var sum = 0;
        for (var i = 0; i < digits.Length; i++) sum += (digits[^(i + 1)] - '0') * (i % 2 == 0 ? 3 : 1);
        return (char)('0' + (10 - sum % 10) % 10);
    }

    private static BarPattern Ean(string digits, Barcode look)
    {
        var long13 = digits.Length == 13;
        var second = long13 ? Second[digits[0] - '0'] : 0;
        var rest = long13 ? digits[1..] : digits;
        var half = rest.Length / 2;
        var widths = new List<byte> { 1, 1, 1 };
        for (var i = 0; i < half; i++)
        {
            var shape = Digits[rest[i] - '0'];
            if ((second >> (half - 1 - i) & 1) == 0) widths.AddRange(shape);
            else for (var j = 3; j >= 0; j--) widths.Add(shape[j]);
        }
        widths.AddRange([1, 1, 1, 1, 1]);
        for (var i = half; i < rest.Length; i++) widths.AddRange(Digits[rest[i] - '0']);
        widths.AddRange([1, 1, 1]);
        int left = look.QuietZone ?? (long13 ? 11 : 7), right = look.QuietZone ?? 7, middle = 3 + Digit * half + 5;
        if (long13 && look.ShowText) left = Math.Max(left, 9);
        (string, int)[] groups = [(rest[..half], 3), (rest[half..], middle)];
        return new(widths, long13 ? [(digits[..1], -9), .. groups] : groups, left, right) { IsEan = true };
    }

    // Code 128

    private static BarPattern Code128(int[] text, string shown, Barcode look)
    {
        var widths = new List<byte>();
        var values = Values(text);
        var check = values[0];
        for (var i = 1; i < values.Count; i++) check = (check + i * values[i]) % 103;
        values.Add(check);
        foreach (var value in values)
            foreach (var width in Shapes128.AsSpan(6 * value, 6)) widths.Add((byte)(width - '0'));
        widths.AddRange([2, 3, 3, 1, 1, 1, 2]); // the end
        var quiet = look.QuietZone ?? 10;
        return new(widths, [(string.Concat(shown.Select(ch => ch is < ' ' or '\x7F' ? ' ' : ch)), 0)], quiet, quiet);
    }

    /// <summary>
    /// The shortest row of values that says the text. There are three sets of characters: A with capitals and control characters, B with capitals and small
    /// letters, C with pairs of digits. From the end of the text backwards it is worked out how many values the rest takes when the reader is in each of them.
    /// </summary>
    internal static List<int> Values(ReadOnlySpan<int> text)
    {
        const int A = 0, B = 1, C = 2;
        var costs = new int[text.Length + 1, 3];
        var steps = new Step[text.Length, 3];
        for (var i = text.Length - 1; i >= 0; i--)
        {
            for (var set = A; set <= C; set++)
            {
                costs[i, set] = int.MaxValue / 2;
                if (text[i] == Mark) Try(i, set, Step.Say, 1 + costs[i + 1, set]);
                else if (set == C)
                {
                    if (IsPair(text, i)) Try(i, set, Step.Say, 1 + costs[i + 2, set]);
                }
                else if (Value(text[i], set) >= 0) Try(i, set, Step.Say, 1 + costs[i + 1, set]);
                else Try(i, set, Step.Shift, 2 + costs[i + 1, set]); // every character is in A or in B
            }
            // Going over to another set is worth it only when something is said there next.
            var (a, b, c) = (costs[i, A], costs[i, B], costs[i, C]);
            for (var set = A; set <= C; set++)
            {
                if (set != B) Try(i, set, Step.ToB, 1 + b);
                if (set != C) Try(i, set, Step.ToC, 1 + c);
                if (set != A) Try(i, set, Step.ToA, 1 + a);
            }
        }
        var now = costs[0, B] <= costs[0, C] ? costs[0, B] <= costs[0, A] ? B : A : costs[0, C] <= costs[0, A] ? C : A;
        var values = new List<int> { 103 + now };
        for (var i = 0; i < text.Length;)
            switch (steps[i, now])
            {
                case Step.ToA:
                    values.Add(101);
                    now = A;
                    break;
                case Step.ToB:
                    values.Add(100);
                    now = B;
                    break;
                case Step.ToC:
                    values.Add(99);
                    now = C;
                    break;
                case Step.Shift:
                    values.Add(98);
                    values.Add(Value(text[i++], 1 - now));
                    break;
                default:
                    if (text[i] == Mark) values.Add(102);
                    else if (now != C) values.Add(Value(text[i], now));
                    else values.Add((text[i++] - '0') * 10 + text[i] - '0');
                    i++;
                    break;
            }
        return values;

        void Try(int i, int set, Step step, int cost)
        {
            if (cost < costs[i, set]) (costs[i, set], steps[i, set]) = (cost, step);
        }

        static bool IsPair(ReadOnlySpan<int> text, int i) => i + 1 < text.Length && text[i] is >= '0' and <= '9' && text[i + 1] is >= '0' and <= '9';

        static int Value(int ch, int set) => ch < 32 ? set == A ? ch + 64 : -1 : ch < 96 || set == B ? ch - 32 : -1;
    }

    private enum Step : byte { Say, Shift, ToA, ToB, ToC }

    // GS1

    /// <summary>How long an identifier with its value is, by the first two digits, for those that need no mark after them.</summary>
    private static int KnownLength(ReadOnlySpan<char> identifier) => int.Parse(identifier[..2], CultureInfo.InvariantCulture) switch
    {
        0 => 20, 1 or 2 or 3 => 16, 4 => 18, >= 11 and <= 19 => 8, 20 => 4, >= 31 and <= 36 => 10, 41 => 16, _ => 0,
    };

    /// <summary>Characters of the text without parentheses, with a mark at the start and after every value whose end is not known otherwise.</summary>
    private static int[] Gs1(string text)
    {
        var result = new List<int> { Mark };
        var open = false; // whether the value before needs a mark after it
        for (var at = 0; at < text.Length;)
        {
            var close = text[at] == '(' ? text.IndexOf(')', at) : -1;
            var identifier = close < 0 ? "" : text[(at + 1)..close];
            if (identifier.Length is < 2 or > 4 || !identifier.All(char.IsAsciiDigit)) throw Wrong($"The text of a GS1-128 code has its parts as (01)05901234123457: two to four digits in parentheses and then the value. This is '{Short(text[at..])}'.");
            var value = new List<char>();
            for (at = close + 1; at < text.Length && text[at] != '('; at++)
            {
                if (text[at] == '\\' && at + 1 < text.Length && text[at + 1] is '(' or ')') at++;
                else if (!char.IsAsciiLetterOrDigit(text[at]) && !"!\"%&'*+,-./_:;<=>?".Contains(text[at])) throw Wrong($"A value in a GS1-128 code cannot have the character '{text[at]}'.");
                value.Add(text[at]);
            }
            if (value.Count == 0) throw Wrong($"({identifier}) in a GS1-128 code has no value.");
            var known = KnownLength(identifier);
            if (known > 0)
            {
                var digits = identifier[..2] switch { ['3', _] => 4, "41" => 3, _ => 2 };
                if (identifier.Length != digits || digits + value.Count != known || !value.All(char.IsAsciiDigit)) throw Wrong($"({identifier}) in a GS1-128 code takes an identifier of {digits} digits and a value of {known - digits}. This is '{Short(string.Concat(value))}'.");
                if (identifier[..2] is "00" or "01" or "02" or "03" or "41" && CheckDigit([.. value.SkipLast(1)]) is var check && check != value[^1]) throw Wrong($"The check digit of ({identifier}){string.Concat(value)} is wrong: it should be {check}.");
            }
            if (open) result.Add(Mark);
            open = known == 0;
            foreach (var ch in identifier) result.Add(ch);
            foreach (var ch in value) result.Add(ch);
        }
        if (result.Count is 1 or > 49) throw Wrong(result.Count == 1 ? "A barcode has no text." : $"A GS1-128 code holds 48 characters, and these are {result.Count - 1}.");
        return [.. result];
    }

    private static string Short(string text) => text.Length <= 40 ? text : text[..40] + "...";
}
