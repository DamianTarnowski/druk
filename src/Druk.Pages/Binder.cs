using System.Globalization;
using System.Text;
using Druk.Pdf;

namespace Druk.Pages;

/// <summary>
/// Makes one file of pages from many. Only what a page needs comes along: every object is copied when something on a page asks for it, once, and never a page
/// by way of another, or the whole of each file would follow. Data stay packed as they are.
/// </summary>
internal sealed partial class Binder
{
    /// <summary>What is known of one of the files the pages come from.</summary>
    private sealed class Part(Source source)
    {
        public Source Source => source;

        /// <summary>From the number of an object there to its number here.</summary>
        public Dictionary<int, int> Numbers { get; } = [];

        /// <summary>From a page there to the pages here that show it.</summary>
        public Dictionary<int, List<int>> Places { get; } = [];

        /// <summary>Pages drawn on others.</summary>
        public Dictionary<int, int> Forms { get; } = [];

        /// <summary>Looks of notes and fields that are drawn as part of a page.</summary>
        public Dictionary<(int Look, int Layer), int> Looks { get; } = [];

        public Dictionary<int, Drawing> Drawings { get; } = [];

        /// <summary>The pages that come along, by themselves or drawn on others.</summary>
        public HashSet<int> Used { get; } = [];

        /// <summary>What pages draw with, by the number of the object.</summary>
        public Dictionary<int, Entries?> Resources { get; } = [];

        /// <summary>The address from which those in this file are seen, or nothing when it says none. Null until somebody asks.</summary>
        public string? Address { get; set; }

        /// <summary>For what pages have in common, how many of those use it.</summary>
        public Dictionary<object, int>? Users { get; set; }

        /// <summary>Layers that can be switched on and off, there and here.</summary>
        public List<(int Old, int New)> Layers { get; } = [];

        public Dictionary<string, Value>? Destinations { get; set; }

        public HashSet<PagesLoss> Lost { get; } = [];
    }

    /// <summary>The drawing of a page: the streams it stands in, and how it ends, which is looked at only when something else is drawn after it.</summary>
    private sealed record Drawing(List<int> Streams)
    {
        public Flow? Flow { get; set; }

        /// <summary>Whether all of it could be read.</summary>
        public bool IsWhole { get; set; } = true;

        /// <summary>The number of its mended copy.</summary>
        public int Mended { get; set; }
    }

    /// <summary>Something to draw by its name, already moved to its place.</summary>
    private readonly record struct Stamp(int Form, Matrix Way);

    private static readonly string[] Boxes = ["BleedBox", "TrimBox", "ArtBox"];

    private readonly PdfFile _out = new();
    private readonly PdfPage[] _pages;
    private readonly int[] _numbers;
    private readonly Work _work;
    private readonly BundlePlan? _plan;
    private readonly List<Part> _parts = [];
    private readonly Dictionary<Source, Part> _partOf = [];
    private readonly Dictionary<PdfPage, int> _forms = [];
    private readonly Dictionary<string, int> _small = [];
    private readonly Queue<(Part Part, int Number, int To)> _waiting = new();

    /// <param name="pages">The pages of the new file.</param>
    /// <param name="ct">Stops the work.</param>
    /// <param name="plan">What a bundle wants besides, when they are part of one.</param>
    /// <param name="work">Counts the work of several files together.</param>
    public Binder(PdfPage[] pages, CancellationToken ct, BundlePlan? plan = null, Work? work = null)
    {
        (_pages, _numbers, _plan) = (pages, new int[pages.Length], plan);
        var met = new HashSet<PdfPage>();
        for (var i = 0; i < pages.Length; i++)
        {
            Meet(pages[i]);
            var places = _partOf[pages[i].Source].Places;
            if (!places.TryGetValue(pages[i].Index, out var known)) places[pages[i].Index] = known = [];
            known.Add(i);
        }
        _work = work ?? new(_parts.Sum(part => Work.For(part.Source.Length)) + 100_000L * Work.Pages(pages), ct);

        void Meet(PdfPage page)
        {
            if (!met.Add(page)) return;
            if (!_partOf.ContainsKey(page.Source)) _parts.Add(_partOf[page.Source] = new(page.Source));
            _partOf[page.Source].Used.Add(page.Index);
            foreach (var layer in page.Under) Meet(layer.Page);
            foreach (var layer in page.Over) Meet(layer.Page);
        }
    }

    /// <summary>
    /// How long the file is after each page, up to the first that goes beyond a limit. Nothing comes of it but the numbers. What pages share counts for the first
    /// of them, so this finds in one go how many pages fit into a file.
    /// </summary>
    public List<int> Measure(long limit)
    {
        var tree = _out.Reserve();
        for (var i = 0; i < _numbers.Length; i++) _numbers[i] = _out.Reserve();
        var ends = new List<int>();
        for (var i = 0; i < _numbers.Length; i++)
        {
            _out.Set(_numbers[i], Page(i, tree));
            CopyWaiting();
            ends.Add(_out.Length);
            if (_out.Length > limit) break;
        }
        return ends;
    }

    /// <summary>What a file that pages come from had and does not have here.</summary>
    public IEnumerable<PagesLoss> LostOf(Source source) => _partOf.TryGetValue(source, out var part) ? part.Lost : [];

    public PagesResult.Done Bind(PagesOptions options)
    {
        var tree = _out.Reserve();
        for (var i = 0; i < _numbers.Length; i++) _numbers[i] = _out.Reserve();
        for (var i = 0; i < _numbers.Length; i++)
        {
            _out.Set(_numbers[i], Page(i, tree));
            CopyWaiting();
        }
        var kids = new ByteWriter(_numbers.Length * 8 + 64).Text("<</Type /Pages /Kids [");
        foreach (var number in _numbers) kids.Int(number).Text(" 0 R ");
        _out.Set(tree, kids.Text("] /Count ").Int(_numbers.Length).Text(">>").ToArray());
        var root = new StringBuilder($"<</Type /Catalog /Pages {tree} 0 R");
        if (_parts.Exists(part => part.Source.Modern)) root.Append(" /Version /2.0");
        if (Outlines() is > 0 and var outlines) root.Append($" /Outlines {outlines} 0 R");
        CopyWaiting();
        root.Append(Layers());
        CopyWaiting();
        if (_plan is not null) root.Append(_plan.Numbers()).Append(" /PageMode /UseOutlines");
        if (Metadata.Clean(options.Title) is { Length: > 0 } title) root.Append(" /ViewerPreferences <</DisplayDocTitle true>>");
        else title = "";
        foreach (var part in _parts) LookForLosses(part);
        var info = _out.Add($"<<{(title.Length > 0 ? $"/Title {PdfFile.TextString(title)}" : "")}/Producer ({Metadata.Producer})>>");
        var bytes = _out.Finish(_out.Add(root.Append(">>").ToString()), info);
        return new(bytes, _numbers.Length, [.. _parts.SelectMany(part => part.Lost).Distinct().Order()]);
    }

    // Pages

    private byte[] Page(int position, int tree)
    {
        var page = _pages[position];
        var (part, leaf) = (_partOf[page.Source], page.Leaf);
        var to = new ByteWriter(512).Text($"<</Type /Page /Parent {tree} 0 R /MediaBox ");
        Write(to, leaf.Media);
        if (leaf.Crop != leaf.Media) Write(to.Text(" /CropBox "), leaf.Crop);
        foreach (var name in Boxes) if (part.Source.Rectangle(leaf.Own[name], _work) is { } box) Write(to.Text($" /{name} "), box);
        if (page.Turn != 0) to.Text(" /Rotate ").Int(page.Turn);
        if (leaf.Unit != 1) Write(to.Text(" /UserUnit "), leaf.Unit);
        if (part.Source.Resolve(leaf.Own["Group"], _work).AsDictionary is not null) Write(to.Text(" /Group "), part, leaf.Own["Group"]);

        var notes = Notes(part, leaf);
        var (under, over) = Stamps(page, part, notes, keeps: true);
        var drawing = Draw(part, page.Index);
        var streams = new List<int>();
        List<(string, int)> names = [];
        if (under.Count + over.Count > 0)
        {
            var flow = Flowing(part, drawing);
            var (before, after) = Around(part, leaf, under, over, flow, names);
            streams.Add(Small(before));
            if (flow.Mended) streams.Add(drawing.Mended = drawing.Mended > 0 ? drawing.Mended : _out.AddStream("", flow.Data));
            else streams.AddRange(drawing.Streams.Select(stream => Number(part, stream)));
            streams.Add(Small(after));
        }
        else streams.AddRange(drawing.Streams.Select(stream => Number(part, stream)));
        Resources(to.Text(" /Resources "), part, page.Index, names);
        if (streams.Count > 0)
        {
            to.Text(" /Contents ");
            if (streams.Count > 1) to.Text("[");
            foreach (var stream in streams) to.Int(stream).Text(" 0 R ");
            if (streams.Count > 1) to.Text("]");
        }
        Annotations(to, part, page, notes, position);
        return to.Text(">>").ToArray();
    }

    /// <summary>What lies under and over a page: other pages, and the looks of fields and of other things that are not kept, which become part of it.</summary>
    private (List<Stamp> Under, List<Stamp> Over) Stamps(PdfPage page, Part part, List<Note> notes, bool keeps)
    {
        List<Stamp> under = [.. page.Under.Select(layer => new Stamp(Form(layer.Page), Way(page, layer)))], over = [];
        foreach (var note in notes)
            if ((!keeps || !Kept.Contains(note.Kind)) && Look(part, note, page.Leaf.Turn) is { } look) over.Add(look);
        over.AddRange(page.Over.Select(layer => new Stamp(Form(layer.Page), Way(page, layer))));
        return (under, over);
    }

    /// <summary>From the units of a page that lies on another to the units of that one. Their upper left corners come together.</summary>
    private static Matrix Way(PdfPage page, PdfPage.Layer layer)
    {
        var (crop, unit) = (page.Leaf.Crop, page.Leaf.Unit);
        var height = (layer.Turn % 180 == 0 ? crop.Height : crop.Width) * unit;
        return Matrix.Seen(layer.Page.Leaf.Crop, layer.Page.Turn, layer.Page.Leaf.Unit * layer.Scale).Then(Matrix.Move(0, height - layer.Page.Size.Height * layer.Scale)).Then(Matrix.Seen(crop, layer.Turn, unit).Back());
    }

    /// <summary>What to draw before the drawing of a page and after it.</summary>
    private (string Before, string After) Around(Part part, Leaf leaf, List<Stamp> under, List<Stamp> over, Flow flow, List<(string, int)> names)
    {
        var taken = Known(part, ResourcesOf(part, leaf)?["XObject"] ?? default);
        var next = 0;
        var text = new StringBuilder();
        Add(under);
        var before = text.Append("q\n").ToString();
        text.Clear().Append('\n').Append(flow.Closing).Append("Q\n");
        Add(over);
        return (before, text.ToString());

        void Add(List<Stamp> stamps)
        {
            foreach (var (form, way) in stamps)
            {
                string name;
                do name = $"Druk{next++}"; while (taken?.Has(name) ?? false);
                names.Add((name, form));
                text.Append("q ");
                foreach (var value in (ReadOnlySpan<double>)[way.A, way.B, way.C, way.D, way.E, way.F]) text.Append(Written(Rounding.To(value, 6))).Append(' ');
                text.Append("cm /").Append(name).Append(" Do Q\n");
            }
        }
    }

    /// <summary>A page as something to draw on another one (ISO 32000-1, 8.10).</summary>
    private int Form(PdfPage page)
    {
        var (part, leaf) = (_partOf[page.Source], page.Leaf);
        var plain = page.Under.Length + page.Over.Length == 0;
        if (plain ? part.Forms.TryGetValue(page.Index, out var known) : _forms.TryGetValue(page, out known)) return known;
        var (under, over) = Stamps(page, part, Notes(part, leaf), keeps: false);
        var drawing = Draw(part, page.Index);
        var flow = Flowing(part, drawing);
        var names = new List<(string, int)>();
        var (before, after) = under.Count + over.Count + flow.Closing.Length > 0 ? Around(part, leaf, under, over, flow, names) : ("", "");
        var to = new ByteWriter(512).Text("/Type /XObject /Subtype /Form /BBox ");
        Write(to, leaf.Crop);
        if (part.Source.Resolve(leaf.Own["Group"], _work).AsDictionary is not null) Write(to.Text(" /Group "), part, leaf.Own["Group"]);
        Resources(to.Text(" /Resources "), part, page.Index, names);
        var number = _out.Reserve();
        if (drawing.Streams.Count == 1 && before.Length == 0 && !flow.Mended)
        {
            var item = part.Source.Get(drawing.Streams[0], _work);
            var (data, isOpen) = Data(part, item);
            foreach (var key in (ReadOnlySpan<string>)["Filter", "DecodeParms", "DP"]) if (!isOpen && item.Stream!.Has(key)) Write(to.Text($" /{key} "), part, item.Stream[key]);
            _out.SetStream(number, Latin(to), data.Span, pack: isOpen);
        }
        else _out.SetStream(number, Latin(to), (byte[])[.. Encoding.Latin1.GetBytes(before), .. Flowing(part, drawing, withData: true).Data, .. Encoding.Latin1.GetBytes(after)]);
        if (plain) part.Forms[page.Index] = number;
        else _forms[page] = number;
        return number;
    }

    private Drawing Draw(Part part, int index)
    {
        if (part.Drawings.TryGetValue(index, out var known)) return known;
        var streams = new List<int>();
        var contents = part.Source.Pages[index].Own["Contents"];
        if (part.Source.Resolve(contents, _work).AsArray is { } several) foreach (var one in several) Add(one);
        else Add(contents);
        return part.Drawings[index] = new(streams);

        void Add(Value stream)
        {
            if (stream.Kind == Kind.Reference && part.Source.Get(stream.Target, _work).Stream is not null) streams.Add(stream.Target);
        }
    }

    /// <summary>Reads a drawing. Its data are kept only when they had to be mended; otherwise they are where they were.</summary>
    private Flow Flowing(Part part, Drawing drawing, bool withData = false)
    {
        if (drawing.Flow is { } known && (known.Mended || !withData)) return known;
        var all = new ByteWriter(4096);
        foreach (var stream in drawing.Streams)
        {
            if (all.Length > 0) all.Byte((byte)'\n');
            var mistakes = _work.Mistakes;
            var data = part.Source.Data(part.Source.Get(stream, _work), _work);
            drawing.IsWhole &= data is not null && _work.Mistakes == mistakes;
            all.Bytes(data);
        }
        var flow = Flow.Read(all.ToArray(), _work);
        drawing.Flow = flow.Mended ? flow : flow with { Data = [] };
        return flow;
    }

    /// <summary>A few operators, which often are the same for all pages.</summary>
    private int Small(string text)
    {
        if (!_small.TryGetValue(text, out var number)) _small[text] = number = _out.AddStream("", Encoding.Latin1.GetBytes(text), pack: text.Length > 200);
        return number;
    }

    /// <summary>
    /// What a page draws with. Many programs, Druk among them, give all pages of a file the same fonts and pictures. When only some of those pages come along,
    /// each takes what its drawing calls by name, or one page of a thousand would weigh as much as all.
    /// </summary>
    private void Resources(ByteWriter to, Part part, int index, List<(string Name, int Form)> names)
    {
        var resources = part.Source.Pages[index].Resources;
        if (ResourcesOf(part, part.Source.Pages[index]) is not { } all)
        {
            all = new();
            resources = default;
        }
        var called = resources.IsNull ? null : Called(part, index, all);
        if (names.Count == 0 && called is null && !resources.IsNull)
        {
            Write(to, part, resources);
            return;
        }
        to.Text("<<");
        for (var i = 0; i < all.Count; i++)
        {
            var (key, value) = all[i];
            if (key == "XObject") continue;
            if (called is not null && Known(part, value) is { } some)
            {
                Name(to, key);
                to.Text("<<");
                _work.Add(some.Count);
                for (var j = 0; j < some.Count; j++) if (called.Contains(some[j].Key) || some[j].Key.StartsWith("Default", StringComparison.Ordinal)) Entry(to, part, some[j]);
                to.Text(">>");
            }
            else Entry(to, part, all[i]);
        }
        if (names.Count > 0 || all.Has("XObject"))
        {
            to.Text("/XObject <<");
            if (Known(part, all["XObject"]) is { } drawn)
            {
                _work.Add(drawn.Count);
                for (var i = 0; i < drawn.Count; i++) if (called?.Contains(drawn[i].Key) ?? true) Entry(to, part, drawn[i]);
            }
            foreach (var (name, form) in names) to.Text($"/{name} {form} 0 R");
            to.Text(">>");
        }
        to.Text(">>");
    }

    /// <summary>What a page calls by name, when it shares its resources with pages that stay behind. Null when they may as well come along whole.</summary>
    private HashSet<string>? Called(Part part, int index, Entries resources)
    {
        // Of a file that may be only so long, nobody knows yet how many pages come along.
        var alone = _plan is { IsLimited: true };
        if (alone ? part.Source.Pages.Count == 1 : part.Used.Count == part.Source.Pages.Count) return null;
        if (part.Users is null)
        {
            part.Users = [];
            foreach (var page in part.Used) foreach (var one in part.Source.Shared(part.Source.Pages[page], _work)) part.Users[one] = part.Users.GetValueOrDefault(one) + 1;
        }
        var all = part.Source.Users(_work);
        if (part.Source.Shared(part.Source.Pages[index], _work).All(one => all[one] == (alone ? 1 : part.Users[one]))) return null;
        var drawing = Draw(part, index);
        var flow = Flowing(part, drawing);
        if (flow.Mended || !drawing.IsWhole) return null; // it may call for more than could be read
        // Drawing within the drawing that names nothing of its own calls for what the page has.
        foreach (var kind in (ReadOnlySpan<string>)["XObject", "Font"])
            if (Known(part, resources[kind]) is { } some)
            {
                _work.Add(some.Count);
                for (var i = 0; i < some.Count; i++)
                    if (flow.Names.Contains(some[i].Key) && Dictionary(part, some[i].Value) is { } one && (one["Subtype"].Is("Form") || one["Subtype"].Is("Type3")) && !one.Has("Resources")) return null;
            }
        return flow.Names;
    }

    /// <summary>What a page draws with.</summary>
    private Entries? ResourcesOf(Part part, Leaf leaf) => Known(part, leaf.Resources);

    /// <summary>A list of things to draw with, or of one kind of them. Each of a thousand pages may refer to the same long one, so that is read once.</summary>
    private Entries? Known(Part part, Value value)
    {
        if (value.Kind != Kind.Reference) return Dictionary(part, value);
        if (!part.Resources.TryGetValue(value.Target, out var known)) part.Resources[value.Target] = known = Dictionary(part, value);
        return known;
    }

    private Entries? Dictionary(Part part, Value value) => part.Source.Resolve(value, _work).AsDictionary;

    // Objects

    /// <summary>The number an object of another file has here. It is copied later. 0 when it does not come along.</summary>
    private int Number(Part part, int target)
    {
        if (part.Source.PageOf.TryGetValue(target, out var page)) return part.Places.TryGetValue(page, out var places) ? _numbers[places[0]] : 0;
        if (part.Numbers.TryGetValue(target, out var number)) return number;
        part.Numbers[target] = number = _out.Reserve();
        _waiting.Enqueue((part, target, number));
        return number;
    }

    private void CopyWaiting()
    {
        while (_waiting.TryDequeue(out var next))
        {
            var (part, number, to) = next;
            var item = part.Source.Get(number, _work);
            if (item.Stream is not null)
            {
                Stream(part, item, to, "");
                continue;
            }
            var body = new ByteWriter(256);
            if (item.Value.AsDictionary is { } dictionary)
            {
                // The trees of the other file stay there.
                if (dictionary["Type"].AsName is "Page" or "Pages" or "Catalog" or "StructTreeRoot" or "StructElem") item = default;
                else if (dictionary["Type"].Is("Annot") && dictionary["Subtype"].AsName is { } kind && !Kept.Contains(kind) && kind != "Widget") item = default; // something kept may name one that is not
                else if (dictionary["Type"].Is("OCG")) part.Layers.Add((number, to));
            }
            Write(body, part, item.Value);
            _out.Set(to, body.ToArray());
        }
    }

    /// <summary>Copies a stream. What is said here of it goes before what it says itself.</summary>
    private void Stream(Part part, Item item, int number, string said, Func<string, bool>? leaveOut = null)
    {
        var about = item.Stream!;
        var to = new ByteWriter(256).Text(said);
        var (data, isOpen) = Data(part, item);
        for (var i = 0; i < about.Count; i++)
        {
            var key = about[i].Key;
            if (key == "OnInstantiate") part.Lost.Add(PagesLoss.Actions); // the script of a model in three dimensions
            if (key is "Length" or "F" or "FFilter" or "FDecodeParms" or "OnInstantiate" || isOpen && key is "Filter" or "DecodeParms" or "DP" || (leaveOut?.Invoke(key) ?? false)) continue;
            Entry(to, part, about[i]);
        }
        _out.SetStream(number, Latin(to), data.Span, pack: isOpen);
    }

    /// <summary>
    /// What a stream has to be copied with, and whether it is unpacked. All of it is counted: objects may lie in one another, and then a file is copied over and
    /// over. A filter that says the data are not locked has no place in a file that is not, so without it they are unpacked.
    /// </summary>
    private (ReadOnlyMemory<byte> Data, bool IsOpen) Data(Part part, Item item)
    {
        var filter = part.Source.Resolve(item.Stream!["Filter"], _work);
        var open = filter.Is("Crypt") || filter.AsArray is { } filters && filters.Exists(one => part.Source.Resolve(one, _work).Is("Crypt")) ? part.Source.Data(item, _work) : null;
        var data = open ?? part.Source.Raw(item, _work);
        _work.Add(data.Length);
        return (data, open is not null);
    }

    private static string Latin(ByteWriter text) => Encoding.Latin1.GetString(text.Written);

    private void Entry(ByteWriter to, Part part, (string Key, Value Value) entry)
    {
        if (entry.Value.IsNull || entry.Key is "StructParent" or "StructParents") return;
        Name(to, entry.Key);
        to.Byte((byte)' ');
        Write(to, part, entry.Value);
    }

    private void Write(ByteWriter to, Part part, Value value)
    {
        _work.Add(4 + (value.AsName?.Length ?? value.AsText?.Length ?? 0));
        switch (value.Kind)
        {
            case Kind.Bool:
                to.Text(value.AsBool ? "true" : "false");
                break;
            case Kind.Integer:
                to.Int(value.AsInteger!.Value);
                break;
            case Kind.Real:
                Write(to, value.AsNumber);
                break;
            case Kind.Name:
                Name(to, value.AsName!);
                break;
            case Kind.Text:
                Text(to, value.AsText!);
                break;
            case Kind.Array:
                to.Byte((byte)'[');
                foreach (var one in value.AsArray!)
                {
                    Write(to, part, one);
                    to.Byte((byte)' ');
                }
                to.Byte((byte)']');
                break;
            case Kind.Dictionary:
                to.Text("<<");
                var entries = value.AsDictionary!;
                for (var i = 0; i < entries.Count; i++) Entry(to, part, entries[i]);
                to.Text(">>");
                break;
            case Kind.Reference when Number(part, value.Target) is > 0 and var number:
                to.Int(number).Text(" 0 R");
                break;
            default:
                to.Text("null");
                break;
        }
    }

    private static void Name(ByteWriter to, string name)
    {
        to.Byte((byte)'/');
        foreach (var letter in name)
        {
            var value = (byte)letter;
            if (value is > 32 and < 127 && value != '#' && !Reader.IsDelimiter(value)) to.Byte(value);
            else to.Byte((byte)'#').Byte((byte)"0123456789ABCDEF"[value >> 4]).Byte((byte)"0123456789ABCDEF"[value & 15]);
        }
    }

    private static void Text(ByteWriter to, ReadOnlySpan<byte> text)
    {
        to.Byte((byte)'(');
        foreach (var value in text)
        {
            if (value == '\r') to.Text("\\r");
            else if (value is (byte)'(' or (byte)')' or (byte)'\\') to.Byte((byte)'\\').Byte(value);
            else to.Byte(value);
        }
        to.Byte((byte)')');
    }

    private static void Write(ByteWriter to, double value) => to.Text(Written(value));

    /// <summary>A number as it was read, digit by digit; PDF knows no exponents.</summary>
    private static string Written(double value)
    {
        if (Math.Abs(value) < 1e15 && value == Math.Truncate(value)) return ((long)value).ToString(CultureInfo.InvariantCulture);
        var text = value.ToString("R", CultureInfo.InvariantCulture);
        return text.Contains('E') ? Math.Abs(value) < 1 ? value.ToString("0.###############", CultureInfo.InvariantCulture) : Math.Clamp(value, -1e15, 1e15).ToString("0", CultureInfo.InvariantCulture) : text;
    }

    private static void Write(ByteWriter to, Box box)
    {
        to.Byte((byte)'[');
        Write(to, box.Left);
        Write(to.Byte((byte)' '), box.Bottom);
        Write(to.Byte((byte)' '), box.Right);
        Write(to.Byte((byte)' '), box.Top);
        to.Byte((byte)']');
    }
}
