using System.Globalization;
using System.Text;
using Druk.Pdf;

namespace Druk.Pages;

/// <summary>What is on a page besides its drawing: links, notes and fields to fill in (ISO 32000-1, 12.5). And what belongs to the whole file: bookmarks and layers.</summary>
internal sealed partial class Binder
{
    private sealed record Note(Value Place, Entries About, string Kind)
    {
        public bool IsField => Kind == "Widget";
    }

    /// <summary>
    /// What may stay on a page as it is: marks, notes and links (ISO 32000-1, 12.5.6). Films, sounds, models in three dimensions and whatever comes after them can
    /// hold scripts in places of their own, so of them only the picture stays that is seen before anything moves.
    /// </summary>
    private static readonly HashSet<string> Kept =
    [
        "Link", "Text", "FreeText", "Line", "Square", "Circle", "Polygon", "PolyLine", "Highlight", "Underline", "Squiggly", "StrikeOut", "Stamp", "Caret", "Ink", "Popup",
        "FileAttachment", "Watermark", "Redact", "PrinterMark", "TrapNet",
    ];

    private List<Note> Notes(Part part, Leaf leaf)
    {
        var notes = new List<Note>();
        if (part.Source.Resolve(leaf.Own["Annots"], _work).AsArray is not { } places) return notes;
        foreach (var place in places)
            if (Dictionary(part, place) is { } about && part.Source.Resolve(about["Subtype"], _work).AsName is { } kind) notes.Add(new(place, about, kind));
        return notes;
    }

    /// <summary>What a field or a note looks like, as something to draw on its page (ISO 32000-1, 12.5.5), or null when there is nothing to see.</summary>
    private Stamp? Look(Part part, Note note, int turn)
    {
        if (note.Kind is "Link" or "Popup") return null;
        var about = note.About;
        var flags = part.Source.Resolve(about["F"], _work).AsInteger ?? 0;
        var hidden = (flags & (2 | 32)) != 0;
        if (note.IsField)
        {
            part.Lost.Add(PagesLoss.Fields);
            if (Handed(part, about, "FT").Is("Sig") && Handed(part, about, "V").AsDictionary is not null) part.Lost.Add(PagesLoss.Signatures);
        }
        else if (note.Kind == "FileAttachment") part.Lost.Add(PagesLoss.Attachments);
        if (about.Has("A") || about.Has("AA") || !note.IsField && !Kept.Contains(note.Kind)) part.Lost.Add(PagesLoss.Actions);
        if (hidden) return null;
        var place = Dictionary(part, about["AP"])?["N"] ?? default;
        var shown = Shown(place);
        // Many programs that fill in a field leave its old, empty look and ask the viewer to make a new one.
        if (note.IsField && (shown is null || IsSilent(shown.Value)) && Handed(part, about, "FT") is var field && (field.Is("Tx") || field.Is("Ch"))
            && Handed(part, about, "V") is { Kind: Kind.Text or Kind.Array or Kind.Name or Kind.Dictionary } said && said.AsText is not []) part.Lost.Add(PagesLoss.UnseenFields);
        if (shown is not { } look)
        {
            if (Kept.Contains(note.Kind)) part.Lost.Add(PagesLoss.UnseenNotes);
            return null;
        }
        if (part.Source.Rectangle(about["Rect"], _work) is not { } target || part.Source.Rectangle(look.Stream!["BBox"], _work) is not { } box) return null;
        var own = Move(part, look.Stream["Matrix"]);
        var drawn = own.Around(box);
        if (!(drawn.Width > 1e-9 && drawn.Height > 1e-9)) return null;
        var (across, up) = (target.Width / drawn.Width, target.Height / drawn.Height);
        var way = new Matrix(across, 0, 0, up, target.Left - drawn.Left * across, target.Bottom - drawn.Bottom * up);
        // Some stay upright on a page that is turned, and hang on their upper left corner. Notes that are but a sign always do.
        if (turn != 0 && ((flags & 16) != 0 || note.Kind == "Text"))
            way = way.Then(Matrix.Move(-target.Left, -target.Top)).Then(turn switch { 90 => new(0, 1, -1, 0, 0, 0), 180 => new(-1, 0, 0, -1, 0, 0), _ => new(0, -1, 1, 0, 0, 0) }).Then(Matrix.Move(target.Left, target.Top));
        var layer = about["OC"].Kind == Kind.Reference ? about["OC"].Target : 0;
        if (part.Looks.TryGetValue((look.Number, layer), out var number)) return new(number, way);
        part.Looks[(look.Number, layer)] = number = _out.Reserve();
        var said1 = new ByteWriter(64).Text("/Type /XObject /Subtype /Form");
        if (layer > 0) Write(said1.Text(" /OC "), part, about["OC"]);
        // Some looks lean on the fonts that the form as a whole has.
        if (!look.Stream.Has("Resources") && Dictionary(part, part.Source.Root["AcroForm"])?["DR"] is { IsNull: false } fonts) Write(said1.Text(" /Resources "), part, fonts);
        Stream(part, look, number, Latin(said1), key => key is "Type" or "Subtype" || layer > 0 && key == "OC");
        return new(number, way);

        // Neither writes text nor draws something that may.
        bool IsSilent(Item item) => part.Source.Data(item, _work) is { } data && data.AsSpan().IndexOf("Tj"u8) < 0 && data.AsSpan().IndexOf("TJ"u8) < 0 && data.AsSpan().IndexOf("Do"u8) < 0;

        // One look, or one for each state the field can be in.
        Item? Shown(Value value)
        {
            if (value.Kind == Kind.Reference && part.Source.Get(value.Target, _work) is { Stream: not null } item) return item;
            if (Dictionary(part, value) is not { } states || part.Source.Resolve(about["AS"], _work).AsName is not { } state) return null;
            return states[state] is { Kind: Kind.Reference } one && part.Source.Get(one.Target, _work) is { Stream: not null } chosen ? chosen : null;
        }
    }

    private Matrix Move(Part part, Value value)
    {
        if (part.Source.Resolve(value, _work).AsArray is not { Count: >= 6 } numbers) return Matrix.Move(0, 0);
        double At(int i) => part.Source.Resolve(numbers[i], _work).AsNumber;
        return new(At(0), At(1), At(2), At(3), At(4), At(5));
    }

    /// <summary>What a field says itself or a field above it does.</summary>
    private Value Handed(Part part, Entries field, string key)
    {
        for (var i = 0; i < 32; i++)
        {
            if (part.Source.Resolve(field[key], _work) is { IsNull: false } value) return value;
            if (Dictionary(part, field["Parent"]) is not { } above) break;
            field = above;
        }
        return default;
    }

    private void Annotations(ByteWriter to, Part part, PdfPage page, List<Note> notes, int position)
    {
        var kept = new List<(Note Note, int Number, string Action)>();
        var here = new Dictionary<int, int>(); // notes that name one another
        foreach (var note in notes)
        {
            if (!Kept.Contains(note.Kind)) continue;
            var action = "";
            if (note.Kind == "Link")
            {
                if (note.About.Has("AA")) part.Lost.Add(PagesLoss.Actions);
                if (Follow(part, note.About, position, page.Index) is not { } found) continue;
                action = found;
            }
            else if (note.About.Has("A") || note.About.Has("AA")) part.Lost.Add(PagesLoss.Actions);
            var number = _out.Reserve();
            if (note.Place.Kind == Kind.Reference) here.TryAdd(note.Place.Target, number);
            kept.Add((note, number, action));
        }
        var links = new List<(Box Area, int Flags, string Body)>();
        Below(page, Matrix.Move(0, 0));
        if (kept.Count + links.Count == 0) return;
        to.Text(" /Annots [");
        foreach (var (note, number, action) in kept)
        {
            var body = new ByteWriter(256).Text($"<</P {_numbers[position]} 0 R{action}");
            for (var i = 0; i < note.About.Count; i++)
            {
                var (key, value) = note.About[i];
                if (key is "P" or "A" or "AA" or "PA" or "Dest") continue;
                if (key is "Popup" or "IRT" or "Parent")
                {
                    if (value.Kind == Kind.Reference && here.TryGetValue(value.Target, out var other)) body.Text($"/{key} {other} 0 R");
                    continue;
                }
                Entry(body, part, (key, value));
            }
            _out.Set(number, body.Text(">>").ToArray());
            to.Int(number).Text(" 0 R ");
        }
        foreach (var (area, flags, body) in links)
        {
            var link = new ByteWriter(256).Text($"<</Type /Annot /Subtype /Link /F {flags} /P {_numbers[position]} 0 R /Rect ");
            Write(link, new Box(Rounding.To(area.Left, 4), Rounding.To(area.Bottom, 4), Rounding.To(area.Right, 4), Rounding.To(area.Top, 4)));
            to.Int(_out.Add(Latin(link.Text(body).Text(">>")))).Text(" 0 R ");
        }
        to.Text("]");

        // Links of the pages that lie on this one or under it.
        void Below(PdfPage holder, Matrix way)
        {
            foreach (var layer in (IEnumerable<PdfPage.Layer>)[.. holder.Under, .. holder.Over])
            {
                _work.Add(100); // thirty pages, each twice on the next, are a thousand million
                var (other, own) = (_partOf[layer.Page.Source], Way(holder, layer).Then(way));
                foreach (var note in Notes(other, layer.Page.Leaf))
                {
                    if (note.Kind != "Link" || other.Source.Rectangle(note.About["Rect"], _work) is not { } area) continue;
                    if (note.About.Has("AA")) other.Lost.Add(PagesLoss.Actions);
                    if (Follow(other, note.About, position, layer.Page.Index) is not { } action) continue;
                    if (action.EndsWith(OnMap, StringComparison.Ordinal) && own is not { A: 1, B: 0, C: 0, D: 1 })
                    {
                        // Turned or in another size, every place on it would be told wrongly.
                        other.Lost.Add(PagesLoss.Actions);
                        action = action[..^OnMap.Length] + ">>";
                    }
                    var body = new ByteWriter(64).Text(action);
                    foreach (var key in (ReadOnlySpan<string>)["Border", "BS", "C", "H"]) if (note.About.Has(key)) Entry(body, other, (key, note.About[key]));
                    // One that nobody sees there is not seen here either (ISO 32000-1, 12.5.3).
                    var flags = other.Source.Resolve(note.About["F"], _work);
                    links.Add((own.Around(area), flags.IsNumber ? (int)Math.Clamp(flags.AsNumber, 0, 1023) : 4, Latin(body)));
                }
                Below(layer.Page, own);
            }
        }
    }

    /// <summary>An address as it is without the file that it stood in, which may say from where all of them are seen (ISO 32000-1, 12.6.4.7).</summary>
    private byte[] Whole(Part part, byte[] address)
    {
        part.Address ??= Dictionary(part, part.Source.Root["URI"]) is { } about && part.Source.Resolve(about["Base"], _work).AsText is { } from ? Encoding.Latin1.GetString(from) : "";
        if (part.Address.Length == 0) return address;
        _work.Add(part.Address.Length + address.Length);
        return Encoding.Latin1.GetBytes(WebAddress.Whole(part.Address, Encoding.Latin1.GetString(address)));
    }

    /// <summary>The end of a link that also tells the other side where on it somebody clicked.</summary>
    private const string OnMap = " /IsMap true>>";

    /// <summary>What a link does, written for this file, or null when it does nothing here. Only what leads somewhere stays: no scripts, no programs to start.</summary>
    private string? Follow(Part part, Entries link, int position, int index)
    {
        if (link.Has("Dest")) return Lead(link["Dest"]);
        if (Dictionary(part, link["A"]) is not { } action) return null;
        if (action.Has("Next")) part.Lost.Add(PagesLoss.Actions); // what was to happen after it
        switch (part.Source.Resolve(action["S"], _work).AsName)
        {
            case "GoTo":
                return Lead(action["D"]);
            case "URI" when part.Source == _plan?.Contents && part.Source.Resolve(action["URI"], _work).AsText is { } own && Encoding.Latin1.GetString(own) is var enclosure && enclosure.StartsWith(BundlePlan.Address, StringComparison.Ordinal):
                return _plan.Targets.TryGetValue(enclosure, out var first) ? $" /Dest [{_numbers[first]} 0 R /Fit]" : null;
            case "URI" when part.Source.Resolve(action["URI"], _work).AsText is { } address:
                var whole = Whole(part, address);
                var to = new ByteWriter(whole.Length + 40).Text(" /A <</S /URI /URI ");
                Text(to, whole);
                return Latin(to.Text(part.Source.Resolve(action["IsMap"], _work).AsBool ? OnMap : ">>"));
            case "Named" or "GoToR":
                var body = new ByteWriter(64).Text(" /A <<");
                for (var i = 0; i < action.Count; i++) if (action[i].Key != "Next") Entry(body, part, action[i]);
                return Latin(body.Text(">>"));
            case null:
                return null;
            default:
                part.Lost.Add(PagesLoss.Actions);
                return null;
        }

        string? Lead(Value target)
        {
            if (Destination(part, target) is not var (page, rest)) return null;
            if (!part.Places.TryGetValue(page, out var places))
            {
                part.Lost.Add(PagesLoss.Links);
                return null;
            }
            // Of several copies the one that is as far from here as it was in the file this comes from.
            var (wanted, best) = ((long)position + page - index, places[0]);
            foreach (var place in places) if (Math.Abs(place - wanted) < Math.Abs(best - wanted)) best = place;
            return $" /Dest [{_numbers[best]} 0 R{rest}]";
        }
    }

    /// <summary>The page of its own file that something leads to, and the place on it.</summary>
    private (int Page, string Place)? Destination(Part part, Value target)
    {
        for (var i = 0; i < 4; i++)
        {
            target = part.Source.Resolve(target, _work);
            if (target.AsDictionary is { } holder) target = holder["D"];
            else if (target.AsName is { } name) target = Named(name);
            else if (target.AsText is { } text) target = Named(Encoding.Latin1.GetString(text));
            else break;
        }
        if (part.Source.Resolve(target, _work).AsArray is not { Count: > 0 } way) return null;
        int page;
        if (way[0].Kind == Kind.Reference && part.Source.PageOf.TryGetValue(way[0].Target, out var known)) page = known;
        else if (part.Source.Resolve(way[0], _work).AsInteger is >= 0 and var count && count < part.Source.Pages.Count) page = (int)count; // against the rules, but understood
        else return null;
        var rest = new ByteWriter(32);
        for (var i = 1; i < way.Count && i < 6; i++)
        {
            var one = part.Source.Resolve(way[i], _work);
            Write(rest.Byte((byte)' '), part, one.IsNumber || one.Kind == Kind.Name ? one : default);
        }
        if (way.Count == 1) rest.Text(" /Fit");
        return (page, Latin(rest));

        Value Named(string name) => (part.Destinations ??= Destinations(part)).GetValueOrDefault(name);
    }

    /// <summary>Places that have a name, from the dictionary of old files and the tree of newer ones.</summary>
    private Dictionary<string, Value> Destinations(Part part)
    {
        var all = new Dictionary<string, Value>();
        if (Dictionary(part, part.Source.Root["Dests"]) is { } old) for (var i = 0; i < old.Count; i++) all.TryAdd(old[i].Key, old[i].Value);
        var next = new Stack<Value>([Dictionary(part, part.Source.Root["Names"])?["Dests"] ?? default]);
        var met = new HashSet<int>();
        while (next.TryPop(out var place))
        {
            if (place.Kind == Kind.Reference && !met.Add(place.Target) || Dictionary(part, place) is not { } node) continue;
            if (part.Source.Resolve(node["Names"], _work).AsArray is { } pairs)
                for (var i = 0; i + 1 < pairs.Count; i += 2) if (part.Source.Resolve(pairs[i], _work).AsText is { } name) all.TryAdd(Encoding.Latin1.GetString(name), pairs[i + 1]);
            if (part.Source.Resolve(node["Kids"], _work).AsArray is { } kids) foreach (var kid in kids) next.Push(kid);
        }
        return all;
    }

    // Bookmarks

    private const int DeepestMark = 60;

    private sealed record Mark(Part? Part, Entries About, string Lead, List<Mark> Kids)
    {
        /// <summary>What it says when it comes from no file.</summary>
        public string Title { get; init; } = "";

        public bool IsOpen { get; init; }

        /// <summary>How many can be seen below it when it is open.</summary>
        public int Seen => Kids.Sum(kid => 1 + (kid.IsOpen ? kid.Seen : 0));
    }

    /// <summary>The bookmarks of all files, one after another in the order of their first pages here. One that leads to no page here, and to no address either, stays only when others below it do.</summary>
    private int Outlines()
    {
        var all = new List<Mark>();
        if (_plan is not null) all.AddRange(_plan.Marks.Select(Planned));
        else foreach (var part in _parts.Where(part => part.Places.Count > 0).OrderBy(part => part.Places.Values.Min(places => places[0])))
            if (Dictionary(part, part.Source.Root["Outlines"]) is { } top) all.AddRange(Marks(part, top, [], 0, 0, _pages.Length));
        if (all.Count == 0) return 0;
        var root = _out.Reserve();
        var (first, last) = Put(all, root);
        _out.Set(root, $"<</Type /Outlines /First {first} 0 R /Last {last} 0 R /Count {all.Sum(mark => 1 + (mark.IsOpen ? mark.Seen : 0))}>>");
        return root;
    }

    /// <summary>A bookmark of a bundle, and below it the bookmarks that the files of its pages had, as far as they lead to these very pages.</summary>
    private Mark Planned(BundlePlan.Mark mark)
    {
        var kids = new List<Mark>();
        foreach (var source in _pages[mark.Start..mark.End].Select(page => page.Source).Distinct())
            if (source != _plan!.Contents && Dictionary(_partOf[source], source.Root["Outlines"]) is { } top) kids.AddRange(Marks(_partOf[source], top, [], 0, mark.Start, mark.End));
        return new(null, new(), $" /Dest [{_numbers[mark.Start]} 0 R /Fit]", kids) { Title = mark.Title };
    }

    /// <summary>The bookmarks below another one that lead to pages from start to end, or out of the file.</summary>
    private List<Mark> Marks(Part part, Entries above, HashSet<int> met, int depth, int start, int end)
    {
        var marks = new List<Mark>();
        for (var place = above["First"]; Dictionary(part, place) is { } about; place = about["Next"])
        {
            if (place.Kind != Kind.Reference || !met.Add(place.Target)) break;
            var kids = depth < DeepestMark ? Marks(part, about, met, depth + 1, start, end) : [];
            if (depth == DeepestMark && Dictionary(part, about["First"]) is not null) part.Lost.Add(PagesLoss.Bookmarks);
            var action = about.Has("Dest") ? null : Dictionary(part, about["A"]);
            if (action?.Has("Next") == true && action["S"].Is("GoTo")) part.Lost.Add(PagesLoss.Actions); // what was to happen after it
            var target = action is null ? about["Dest"] : action["S"].Is("GoTo") ? action["D"] : default;
            var lead = "";
            if (action is not null && !action["S"].Is("GoTo")) lead = Follow(part, about, 0, 0) ?? ""; // an address, as in a link
            else if (Destination(part, target) is var (page, rest))
            {
                var places = part.Places.GetValueOrDefault(page) ?? [];
                var at = places.BinarySearch(start) is var found && found < 0 ? ~found : found;
                if (at < places.Count && places[at] < end) lead = $" /Dest [{_numbers[places[at]]} 0 R{rest}]";
                else if (_plan is null || !_plan.All.Contains((part.Source, page))) part.Lost.Add(PagesLoss.Bookmarks);
            }
            if (lead.Length > 0 || kids.Count > 0) marks.Add(new(part, about, lead, kids) { IsOpen = part.Source.Resolve(about["Count"], _work).AsInteger > 0 });
        }
        return marks;
    }

    private (int First, int Last) Put(List<Mark> marks, int parent)
    {
        var numbers = marks.Select(_ => _out.Reserve()).ToArray();
        for (var i = 0; i < marks.Count; i++)
        {
            var mark = marks[i];
            var to = new ByteWriter(128).Text($"<</Parent {parent} 0 R{mark.Lead}");
            if (i > 0) to.Text($" /Prev {numbers[i - 1]} 0 R");
            if (i + 1 < marks.Count) to.Text($" /Next {numbers[i + 1]} 0 R");
            if (mark.Kids.Count > 0)
            {
                var (first, last) = Put(mark.Kids, numbers[i]);
                to.Text($" /First {first} 0 R /Last {last} 0 R /Count ").Int(mark.IsOpen ? mark.Seen : -mark.Seen); // some languages write a minus of their own
            }
            if (mark.Part is null)
            {
                _out.Set(numbers[i], to.Text(" /Title ").Text(PdfFile.TextString(mark.Title)).Text(">>").ToArray());
                continue;
            }
            Write(to.Text(" /Title "), mark.Part, mark.Part.Source.Resolve(mark.About["Title"], _work) is { Kind: Kind.Text } title ? title : Value.Of(Array.Empty<byte>()));
            foreach (var key in (ReadOnlySpan<string>)["C", "F"]) if (mark.About.Has(key)) Entry(to, mark.Part, (key, mark.About[key]));
            _out.Set(numbers[i], to.Text(">>").ToArray());
        }
        return (numbers[0], numbers[^1]);
    }

    // Layers

    /// <summary>What the catalogue says of parts of the drawing that can be switched on and off (ISO 32000-1, 8.11.4), so that what was hidden stays hidden.</summary>
    private string Layers()
    {
        var (all, off, rules) = (new StringBuilder(), new StringBuilder(), new StringBuilder());
        foreach (var part in _parts)
        {
            if (part.Layers.Count == 0 || Dictionary(part, part.Source.Root["OCProperties"]) is not { } about) continue;
            var usual = Dictionary(part, about["D"]) ?? new();
            var hidden = Targets(usual["OFF"]);
            if (part.Source.Resolve(usual["BaseState"], _work).Is("OFF"))
            {
                hidden.UnionWith(part.Layers.Select(layer => layer.Old));
                hidden.ExceptWith(Targets(usual["ON"]));
            }
            foreach (var (old, own) in part.Layers)
            {
                all.Append(CultureInfo.InvariantCulture, $"{own} 0 R ");
                if (hidden.Contains(old)) off.Append(CultureInfo.InvariantCulture, $"{own} 0 R ");
            }
            if (part.Source.Resolve(usual["AS"], _work).AsArray is not { } events) continue;
            foreach (var one in events)
            {
                if (Dictionary(part, one) is not { } rule || part.Source.Resolve(rule["Event"], _work).AsName is not { } name || name is not ("View" or "Print" or "Export") || part.Source.Resolve(rule["Category"], _work).AsArray is not { } kinds) continue;
                _work.Add(part.Layers.Count);
                var those = Targets(rule["OCGs"]);
                var to = new ByteWriter(64);
                foreach (var kind in kinds) if (part.Source.Resolve(kind, _work) is { Kind: Kind.Name } said) Write(to, part, said);
                rules.Append($"<</Event /{name} /Category [{Latin(to)}] /OCGs [");
                foreach (var (old, own) in part.Layers) if (those.Contains(old)) rules.Append(CultureInfo.InvariantCulture, $"{own} 0 R ");
                rules.Append("]>>");
            }

            HashSet<int> Targets(Value list) => part.Source.Resolve(list, _work).AsArray is { } places ? [.. places.Where(place => place.Kind == Kind.Reference).Select(place => place.Target)] : [];
        }
        return all.Length == 0 ? "" : $" /OCProperties <</OCGs [{all}] /D <</Name (Layers) /Order [{all}] /OFF [{off}] /AS [{rules}]>>>>";
    }

    // What stays behind

    private void LookForLosses(Part part)
    {
        var root = part.Source.Root;
        var names = Dictionary(part, root["Names"]);
        var pages = part.Used.Select(index => part.Source.Pages[index].Own).ToList();
        if ((names?.Has("EmbeddedFiles") ?? false) || part.Source.Resolve(root["AF"], _work).AsArray is { Count: > 0 } || pages.Exists(page => page.Has("AF"))) part.Lost.Add(PagesLoss.Attachments);
        if (Dictionary(part, root["StructTreeRoot"]) is not null) part.Lost.Add(PagesLoss.Structure);
        if ((names?.Has("JavaScript") ?? false) || root.Has("AA") || pages.Exists(page => page.Has("AA")) || Dictionary(part, root["OpenAction"]) is not null) part.Lost.Add(PagesLoss.Actions);
        if (Dictionary(part, root["PageLabels"]) is { } labels && !IsPlain(labels)) part.Lost.Add(PagesLoss.PageNumbers);
        if (((part.Source.Resolve(Dictionary(part, root["AcroForm"])?["SigFlags"] ?? default, _work).AsInteger ?? 0) & 1) != 0 || Dictionary(part, root["Perms"]) is not null) part.Lost.Add(PagesLoss.Signatures);
        if (root["Metadata"].Kind == Kind.Reference && part.Source.Get(root["Metadata"].Target, _work) is { Stream: not null } about && part.Source.Data(about, _work) is { } said
            && (said.AsSpan().IndexOf("pdfaid:part"u8) >= 0 || said.AsSpan().IndexOf("pdfuaid:part"u8) >= 0 || said.AsSpan().IndexOf("pdfxid:"u8) >= 0 || said.AsSpan().IndexOf("pdfx:GTS_PDFX"u8) >= 0)) part.Lost.Add(PagesLoss.Standard);

        // From 1 on, as a file without them counts as well.
        bool IsPlain(Entries labels) => part.Source.Resolve(labels["Nums"], _work).AsArray is [_, var only] && Dictionary(part, only) is { } way && part.Source.Resolve(way["S"], _work).Is("D") && !way.Has("P") && (!way.Has("St") || way["St"].AsInteger == 1);
    }
}
