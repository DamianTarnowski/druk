using System.Globalization;
using System.Text;

namespace Druk;

internal sealed partial class Sheet
{
    // ---- what things are called ----

    private Label LabelOf(Node node)
    {
        if (FieldOf(node) is { Label: { } mine }) return new(mine, node.Known is { } own ? Of(own).Choices : null);
        return node.Known is { } known ? Of(known) : new(Label.Named(node.Local), null);

        Label Of(Element element)
        {
            if (_labels.TryGetValue(element, out var label)) return label;
            label = Label.Of(_done.Schemas.WordsOf(element)?.In(IsPolish ? "pl" : "en"), element.Name.Local, node.Kind);
            if (Ministry.Shorter.TryGetValue(label.Text, out var shorter)) label = label with { Text = shorter };
            return _labels[element] = label;
        }
    }

    /// <summary>What something is called, in no more than so many letters. When that takes something away, the whole goes to the notes at the end.</summary>
    private string Named(Node node, int most) => Noted(LabelOf(node).Text, CodeOf(node) ?? node.Local, most);

    private string Noted(string text, string code, int most)
    {
        var cut = Label.Cut(text, most);
        if (cut.Length < text.Length && _noted.Add((code, text))) _notes.Add((code.Length > 0 ? code : Label.Cut(text, 26), text));
        return cut;
    }

    /// <summary>The number that a field has on the printed form, by its name or by a mark on it.</summary>
    private string? CodeOf(Node node)
    {
        if (!_look.ShowCodes) return null;
        if (node.Attribute("poz") is { Length: <= 8 } place) return place;
        var name = node.Local;
        if (name.Length is > 1 and <= 5 && node.Kind is { IsMark: true } && name.All(char.IsAsciiLetterUpper)) return name; // marks in a register, such as MPP
        return name.Length <= 9 && name.IndexOf('_') is 1 or 2 or 3 && name.Any(char.IsAsciiDigit) && name.All(letter => letter == '_' || char.IsAsciiLetterOrDigit(letter)) ? name : null;
    }

    // ---- attributes ----

    /// <summary>Takes what the schema itself fixes, such as the version of the form. It says nothing about this one file, so it stands once at the end.</summary>
    private bool IsMark(Node attribute)
    {
        if (attribute.Said is not { } said) return _shown[attribute.Number] = true;
        if (attribute.Local == "rola" && attribute.Known?.Fixed == said) return _shown[attribute.Number] = true; // it is the title there
        if (attribute.Local == "poz" && attribute.Parent is { } parent && CodeOf(parent) == said) return _shown[attribute.Number] = true;
        if ((attribute.Known?.Fixed is not { } wanted || Node.Line(wanted) != said) && !(attribute.Parent?.Local == "TrescDokumentu" && attribute.Known is not null)) return false;
        _shown[attribute.Number] = true;
        if (_marked.Add((attribute.Local, said))) _marks.Add($"{attribute.Local}{Nbsp}{said}");
        return true;
    }

    private void MarksOf(Node node)
    {
        foreach (var attribute in node.Attributes) IsMark(attribute);
    }

    /// <summary>What the attributes of a value add to it, such as a currency.</summary>
    private string Behind(Node node)
    {
        List<string>? all = null;
        foreach (var attribute in node.Attributes)
            if (FieldOf(attribute) is not { Hidden: true } && !IsMark(attribute)) (all ??= []).Add($"{Named(attribute, LongestHead)}: {Value(attribute)}");
        return all is null ? "" : $" ({string.Join(", ", all)})";
    }

    // ---- values ----

    private static bool IsAmount(Node node) => node.IsLeaf && node.Kind is { Values: null } kind && (kind.Basis == Basis.Decimal || kind is { Basis: Basis.Integer, IsMoney: true });

    private static bool IsNumber(Node node) => IsAmount(node) || node.IsLeaf && node.Kind is { Values: null, Basis: Basis.Integer };

    private static bool IsMarked(Node node) => node.Kind is { IsMark: true } && node.Said == "1";

    /// <summary>What an element or an attribute says, as people write it, and with what its attributes add.</summary>
    private string Value(Node node)
    {
        _shown[node.Number] = true;
        var text = node.Said is { } said ? Written(node, said) : "";
        return node.IsAttribute ? text : text + Behind(node);
    }

    private string Written(Node node, string said)
    {
        if (LabelOf(node).Choices is { } choices && choices.TryGetValue(said, out var meaning)) return meaning.Length > 0 ? meaning : Say("tak", "yes");
        if (node.Kind is not { } kind) return said;
        if (Ministry.Meaning(node.Local, said) is { } known) return known;
        if (kind.Values is { } values)
        {
            if (values.TryGetValue(said, out var words) && words is not null)
            {
                var text = words.In(IsPolish ? "pl" : "en");
                return said.Length < 3 || text.Contains(said, StringComparison.OrdinalIgnoreCase) ? text : $"{text} ({said})";
            }
            if (kind.IsMark && said == "1" && !LabelOf(node).Text.StartsWith("Liczba ", StringComparison.Ordinal)) return Say("tak", "yes"); // a few that count are of the type of a mark
        }
        return kind.Basis switch
        {
            Basis.Decimal => Number(said, kind.IsMoney || kind.Places == 2 ? 2 : 0),
            Basis.Integer when kind.IsMoney => Number(said, 0),
            Basis.Day => Day(said),
            Basis.Time => Time(said),
            Basis.Truth => said is "1" or "true" ? Say("tak", "yes") : said is "0" or "false" ? Say("nie", "no") : said,
            _ => said,
        };
    }

    /// <summary>
    /// A number of the file as people write it. It is worked on as text, so not one digit is lost or made up: only noughts at the end come, to have at least so many decimal
    /// places. What is no number stays as it is.
    /// </summary>
    private string Number(string number, int places)
    {
        if (!Forms.IsNumber(number)) return number;
        var below = number[0] == '-';
        var digits = number.AsSpan(number[0] is '-' or '+' ? 1 : 0);
        var point = digits.IndexOf('.');
        var whole = point < 0 ? digits : digits[..point];
        var rest = point < 0 ? [] : digits[(point + 1)..];
        var text = new StringBuilder(number.Length + 12);
        if (below) text.Append('\u2212');
        for (var i = 0; i < whole.Length; i++)
        {
            if (i > 0 && (whole.Length - i) % 3 == 0) text.Append(IsPolish ? Nbsp : ',');
            text.Append(whole[i]);
        }
        if (rest.Length > 0 || places > 0) text.Append(Point).Append(rest).Append('0', Math.Max(0, places - rest.Length));
        return text.ToString();
    }

    private char Point => IsPolish ? ',' : '.';

    private string Day(string text) => Forms.TryDay(text, out var day, out var offset) ? Day(day) + (offset.Length == 0 ? "" : $"{Nbsp}({Zone(offset)})") : text;

    private string Day(DateOnly day) => IsPolish ? day.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture) : day.ToString("d MMMM yyyy", CultureInfo.InvariantCulture).Replace(' ', Nbsp);

    private string Time(string text) => Forms.TryTime(text, out var day, out var time, out var offset) ? $"{Day(day)} {time}{(offset.Length == 0 ? "" : $" {Zone(offset)}")}" : text;

    private static string Zone(string offset) => offset == "Z" ? "UTC" : "UTC" + offset.Replace('-', '\u2212');

    /// <summary>The text with its lines, as somebody wrote it.</summary>
    private static string Lines(string text) => string.Join('\n', text.ReplaceLineEndings("\n").Split('\n').Select(line => Node.Line(line) ?? "")).Trim('\n');

    // ---- things that several elements say together ----

    /// <summary>The parts of an address. Only an element with nothing else in it is one.</summary>
    private static bool IsAddress(Node node)
    {
        if (node.IsLeaf || node["Miejscowosc"] is null || node.Elements.Count > 12 || node.HasText) return false;
        foreach (var part in node.Elements)
            if (!part.IsLeaf || part.Local is not ("KodKraju" or "Wojewodztwo" or "Powiat" or "Gmina" or "Ulica" or "NrDomu" or "NrLokalu" or "Miejscowosc" or "KodPocztowy" or "Poczta" or "GLN")) return false;
        return node.Elements.Select(one => one.Local).Distinct().Count() == node.Elements.Count;
    }

    private string Address(Node node)
    {
        string? Take(string name) => node[name] is { HasText: true } part && FieldOf(part) is not { Hidden: true } ? Value(part) : null;
        _shown[node.Number] = true;
        var (street, house, flat, code, town, post) = (Take("Ulica"), Take("NrDomu"), Take("NrLokalu"), Take("KodPocztowy"), Take("Miejscowosc"), Take("Poczta"));
        var number = flat is null ? house : $"{house} {Say("lok.", "flat")} {flat}".Trim();
        var first = string.Join(' ', new[] { street ?? (number is null ? null : town), number }.OfType<string>());
        var second = string.Join(' ', new[] { code, post is not null && post != town ? $"{post}, {town}" : town }.OfType<string>());
        var third = string.Join(", ", new[]
        {
            Take("Gmina") is { } gmina ? $"{Say("gmina", "commune")} {gmina}" : null, Take("Powiat") is { } powiat ? $"{Say("powiat", "county")} {powiat}" : null,
            Take("Wojewodztwo") is { } region ? $"{Say("województwo", "region")} {region}" : null, Take("KodKraju") is { } country ? Label.Calm(country) : null, Take("GLN") is { } gln ? $"GLN {gln}" : null,
        }.OfType<string>());
        return string.Join('\n', new[] { first, second, third }.Where(one => one.Length > 0));
    }

    /// <summary>Two days and nothing else.</summary>
    private static bool IsPeriod(Node node) => node.Elements is [{ Local: "DataOd", IsLeaf: true }, { Local: "DataDo" or "DataDoOpis", IsLeaf: true }] && !node.HasText;

    private string Period(Node node)
    {
        _shown[node.Number] = true;
        return $"{Value(node.Elements[0])} – {Value(node.Elements[1])}";
    }

    /// <summary>One line for an element that is short enough for it, or nothing.</summary>
    private string? OneLine(Node node)
    {
        if (node.IsLeaf || node.Attributes.Exists(one => one.HasText) && !IsAddress(node)) return null;
        if (IsAddress(node))
        {
            MarksOf(node);
            return Address(node);
        }
        return IsPeriod(node) ? Period(node) : null;
    }

    // ---- files inside ----

    /// <summary>Whether it is a file and not a few bytes, such as a hash, that belong on the page as they are.</summary>
    private static bool IsFile(Node node) => node is { IsLeaf: true, Kind.Basis: Basis.Bytes, HasText: true } && (node.Text.Length > 200 || NameBeside(node) is not null);

    private static Node? NameBeside(Node node)
    {
        foreach (var part in (node.Parent?.Elements ?? []).Take(30))
            if (part.IsLeaf && part.HasText && !ReferenceEquals(part, node) && part.Local.StartsWith("Nazwa", StringComparison.Ordinal) || part.Local is "FileName" or "Filename" or "Name" && part.IsLeaf) return part;
        return null;
    }

    /// <summary>What the page says in place of a file.</summary>
    private string File(Node node)
    {
        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(node.Text);
        }
        catch (FormatException)
        {
            return Say("uszkodzony plik (to nie jest Base64)", "a damaged file (no Base64)"); // and it stays among what is not shown
        }
        _shown[node.Number] = true;
        _files.Add((node, NameBeside(node)?.Said, bytes));
        return $"{Say("plik", "file")}, {Number(bytes.Length.ToString(CultureInfo.InvariantCulture), 0)}{Nbsp}{Say(Plural(bytes.Length), bytes.Length == 1 ? "byte" : "bytes")}";
    }

    private static string Plural(int count) => count == 1 ? "bajt" : count % 10 is >= 2 and <= 4 && count % 100 is < 12 or > 14 ? "bajty" : "bajtów";
}
