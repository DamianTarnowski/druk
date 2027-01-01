using System.Collections.Concurrent;

namespace Druk.Pages;

/// <summary>An object of a file with a number of its own. A stream also has a place where its data lie.</summary>
internal readonly record struct Item(Value Value, int Number, int Generation, int Start, int Length, bool Locked)
{
    public Entries? Stream => Start > 0 ? Value.AsDictionary : null;
}

/// <summary>A rectangle in the units of a page.</summary>
internal readonly record struct Box(double Left, double Bottom, double Right, double Top)
{
    public double Width => Right - Left;

    public double Height => Top - Bottom;

    public static Box Letter => new(0, 0, 612, 792);

    public Box? Within(Box other)
    {
        var box = new Box(Math.Max(Left, other.Left), Math.Max(Bottom, other.Bottom), Math.Min(Right, other.Right), Math.Min(Top, other.Top));
        return box.Width > 0 && box.Height > 0 ? box : null;
    }
}

/// <summary>A page as the file has it, with what it takes over from the nodes above.</summary>
internal sealed record Leaf(int Number, Entries Own, Value Resources, Box Media, Box Crop, int Turn, double Unit);

/// <summary>
/// A PDF that somebody else made. It is looked into only as far as needed, and what is found is not kept, so that a file may be used by many at a time. The
/// table that says where objects are is believed as long as it is right; otherwise the file is walked through from its start.
/// </summary>
internal sealed class Source
{
    private const int MostPages = 200_000, MostInside = 8;

    private enum Place : byte { Free, Alone, Packed }

    private readonly record struct Entry(Place Place, int At, int Index);

    private sealed record Pack(byte[] Data, (int Number, int At)[] Objects)
    {
        private Dictionary<int, int>? _places; // two threads may both make one, and it comes out the same

        /// <summary>Where an object lies for which the table has the wrong place, or -1. Of several the last one counts.</summary>
        public int Find(int number, Work work)
        {
            if (_places is null)
            {
                work.Add(10L * Objects.Length);
                var places = new Dictionary<int, int>(Objects.Length);
                foreach (var (own, at) in Objects) places[own] = at;
                _places = places;
            }
            return _places.GetValueOrDefault(number, -1);
        }
    }

    private readonly ReadOnlyMemory<byte> _file;
    private readonly Lock _gate = new();
    private readonly Dictionary<int, Pack?> _packs = [];
    private readonly HashSet<int> _opening = []; // the streams of objects being read just now, which may not ask for themselves
    private readonly HashSet<int> _free = [];
    private Dictionary<int, Entry> _entries = [];
    private Dictionary<int, Entry>? _found; // by walking through the file
    private Cipher? _cipher;
    private int _lock = -1; // the object that says how the file is locked, itself in plain words
    private bool _torn; // some of the table could not be read

    private Source(ReadOnlyMemory<byte> file) => _file = file;

    public int Length => _file.Length;

    public Entries Trailer { get; private set; } = new();

    public Entries Root { get; private set; } = new();

    public List<Leaf> Pages { get; } = [];

    /// <summary>From the number of an object to the page it is.</summary>
    public Dictionary<int, int> PageOf { get; } = [];

    public bool IsLocked => _cipher is not null;

    public bool Restricted => _cipher?.Restricted ?? false;

    /// <summary>Whether the file was damaged, as far as anybody has noticed.</summary>
    public bool Repaired { get; private set; }

    /// <summary>Whether it says that it follows PDF 2.0.</summary>
    public bool Modern { get; private set; }

    public static Source Open(ReadOnlyMemory<byte> file, string? password, Work work)
    {
        var head = file.Span[..Math.Min(file.Length, 1024 + 5)].IndexOf("%PDF-"u8);
        var source = new Source(file[Math.Max(0, head)..]);
        if (!source.Follow(work) && head > 0) // places may be counted from the start of the file, junk and all
        {
            source = new(file);
            source.Follow(work);
        }
        var sound = !source._torn;
        try
        {
            sound = sound && source.Enter(password, work);
        }
        catch (StoppedException stopped) when (stopped.Reason is PagesRejection.Damaged or PagesRejection.UnknownEncryption)
        {
            sound = false; // perhaps only because the table is wrong
        }
        if (!sound && !source.Rebuild(password, work)) throw new StoppedException(head < 0 ? PagesRejection.NotPdf : PagesRejection.Damaged, head < 0 ? "This is not a PDF file." : "The file is damaged: no pages are left in it.");
        source.Modern = head >= 0 && file.Length > head + 6 && file.Span[head + 5] == '2' || source.Resolve(source.Root["Version"], work).AsName is ['2', ..];
        return source;
    }

    // The table

    /// <summary>Reads the tables from the last one back. False when not even the last one is there.</summary>
    private bool Follow(Work work)
    {
        var file = _file.Span;
        var last = file.LastIndexOf("startxref"u8);
        if (last < 0 || new Reader(file, last + 9, work).Next().AsInteger is not { } first) return !(_torn = true);
        var seen = new HashSet<long>();
        var next = new Stack<(long At, bool Beside)>([(first, false)]);
        while (next.TryPop(out var place))
        {
            var (at, beside) = place;
            if (!seen.Add(at)) continue;
            if (at < 0 || at >= file.Length || Section((int)at, beside, work) is not { } trailer)
            {
                _torn = true;
                if (seen.Count == 1) return false;
                continue;
            }
            if (seen.Count == 1 || !Trailer.Has("Root")) Trailer = trailer;
            if (trailer["Prev"].AsInteger is { } before) next.Push((before, false));
            if (trailer["XRefStm"].AsInteger is { } stream) next.Push((stream, true)); // before the older ones
        }
        return true;
    }

    private Entries? Section(int at, bool beside, Work work)
    {
        var reader = new Reader(_file.Span, at, work);
        reader.Skip();
        at = reader.At;
        var first = reader.Next();
        if (first.Kind == Kind.Integer) return Packed(at, beside, work);
        if (first.AsWord != "xref") return null;
        while (true)
        {
            var start = reader.Next();
            if (start.AsWord == "trailer") return reader.Next().AsDictionary;
            if (start.AsInteger is not (>= 0 and < int.MaxValue and var number) || reader.Next().AsInteger is not { } count) return null;
            for (; count > 0; count--, number++)
            {
                var before = reader.At;
                var (place, generation, kind) = (reader.Next(), reader.Next(), reader.Next().AsWord);
                if (place.AsInteger is not { } offset || generation.AsInteger is null || kind is not ("n" or "f"))
                {
                    // Fewer entries than promised. What follows may still be the trailer.
                    reader.At = before;
                    _torn = true;
                    break;
                }
                if (number == 1 && kind == "f" && offset == 0 && generation.AsInteger == 65535) number = 0; // the first entry of all is of object 0, whatever a careless program counts from
                if (kind == "n" && offset > 0) Learn(number, new(Place.Alone, (int)Math.Min(offset, int.MaxValue), 0));
                else if (kind == "f") Learn(number, default);
            }
        }
    }

    /// <summary>Notes where an object is, unless a later table has said it. In a file for old and new programs the table calls free what only the stream beside it tells.</summary>
    private void Learn(long number, Entry entry, bool beside = false)
    {
        if (number is < 0 or > int.MaxValue) return;
        if (entry.Place == Place.Free) _free.Add((int)number);
        else if (beside || !_free.Contains((int)number)) _entries.TryAdd((int)number, entry);
    }

    /// <summary>A table written as a stream (ISO 32000-1, 7.5.8).</summary>
    private Entries? Packed(int at, bool beside, Work work)
    {
        if (Alone(at, -1, work) is not { Stream: { } about } item || about["W"].AsArray is not { Count: >= 3 } widths) return null;
        if (Data(item with { Locked = false }, work) is not { } data) return null;
        Span<int> wide = stackalloc int[3];
        for (var i = 0; i < 3; i++)
        {
            if (widths[i].AsInteger is not (>= 0 and <= 8 and var width)) return null;
            wide[i] = (int)width;
        }
        var row = wide[0] + wide[1] + wide[2];
        if (row == 0) return null;
        var parts = about["Index"].AsArray ?? [Value.Of(0L), about["Size"]];
        var place = 0;
        for (var i = 0; i + 1 < parts.Count; i += 2)
        {
            if (parts[i].AsInteger is not { } number || parts[i + 1].AsInteger is not { } count) break;
            for (; count > 0 && place + row <= data.Length; count--, number++)
            {
                work.Add(20);
                var kind = wide[0] == 0 ? 1 : Field(data, place, wide[0]);
                var (second, third) = (Field(data, place + wide[0], wide[1]), Field(data, place + wide[0] + wide[1], wide[2]));
                place += row;
                if (kind == 0) Learn(number, default);
                else if (kind == 1) Learn(number, new(Place.Alone, (int)Math.Min((ulong)second, int.MaxValue), 0), beside);
                else if (kind == 2 && second is > 0 and < int.MaxValue) Learn(number, new(Place.Packed, (int)second, (int)Math.Min((ulong)third, int.MaxValue)), beside);
            }
        }
        return about;

        static long Field(byte[] data, int at, int width)
        {
            long value = 0;
            for (var i = 0; i < width; i++) value = value << 8 | data[at + i];
            return value;
        }
    }

    // Objects

    /// <summary>The object with a number, or nothing when the file has none.</summary>
    public Item Get(int number, Work work)
    {
        if (_entries.TryGetValue(number, out var entry))
        {
            if (Read(number, entry, work) is { } item) return item;
        }
        else if (!_torn || _free.Contains(number)) return default;
        lock (_gate)
        {
            if (_found is null)
            {
                Repaired = true;
                var walk = Walk(work);
                _found = walk.Found;
                Spread(walk, work);
            }
            return _found!.TryGetValue(number, out entry) && Read(number, entry, work) is { } item ? item : default;
        }
    }

    /// <summary>The value itself, or what it refers to.</summary>
    public Value Resolve(Value value, Work work)
    {
        for (var i = 0; value.Kind == Kind.Reference; i++) value = i < 16 ? Get(value.Target, work).Value : default;
        return value;
    }

    private Item? Read(int number, Entry entry, Work work)
    {
        work.Add(20);
        if (entry.Place == Place.Alone) return Alone(entry.At, number, work);
        if (Unpack(entry.At, work) is not { } pack) return null;
        var at = entry.Index < pack.Objects.Length && pack.Objects[entry.Index].Number == number ? pack.Objects[entry.Index].At : pack.Find(number, work);
        return at < 0 ? null : new(new Reader(pack.Data, at, work).Next(), number, 0, 0, -1, false);
    }

    /// <summary>The object at a place, when there is one and it has this number. With a number of -1 any will do.</summary>
    private Item? Alone(int at, int number, Work work)
    {
        if (at >= _file.Length) return null;
        var reader = new Reader(_file.Span, at, work);
        if (reader.Next().AsInteger is not (> 0 and <= int.MaxValue and var own) || number >= 0 && own != number) return null;
        if (reader.Next().AsInteger is not { } generation || reader.Next().AsWord != "obj") return null;
        return Body(ref reader, (int)own, (int)(generation & 0xFFFF), work);
    }

    private Item Body(ref Reader reader, int number, int generation, Work work, bool walking = false)
    {
        var file = _file.Span;
        var value = reader.Next();
        var end = reader.At;
        if (value.AsWord is not null) value = default; // an empty object
        var locked = !walking && _cipher is not null && number != _lock;
        if (value.AsDictionary is { } about && reader.Next().AsWord == "stream")
        {
            var start = reader.At;
            var line = start;
            while (line < file.Length && file[line] is (byte)' ' or (byte)'\t') line++;
            work.Add(line - start);
            if (line < file.Length && file[line] is (byte)'\r' or (byte)'\n') start = line;
            if (start < file.Length && file[start] == '\r') start++;
            if (start < file.Length && file[start] == '\n') start++;
            var length = End(start, walking && about["Length"].Kind == Kind.Reference ? null : LengthOf(about["Length"], work), work) - start;
            reader.At = start + length;
            if (locked) Unlock(value, number, generation);
            return new(value, number, generation, start, length, locked && !about["Type"].Is("XRef") && !(_cipher!.LeavesMetadata && about["Type"].Is("Metadata")));
        }
        reader.At = end;
        if (locked) value = Unlock(value, number, generation);
        return new(value, number, generation, 0, -1, locked);
    }

    /// <summary>A length may stand apart. It is read without looking for a stream there, which would have a length again.</summary>
    private long? LengthOf(Value length, Work work)
    {
        if (length.Kind != Kind.Reference) return length.AsInteger;
        if (!_entries.TryGetValue(length.Target, out var entry)) return null;
        if (entry.Place == Place.Packed) return Read(length.Target, entry, work)?.Value.AsInteger;
        if (entry.Place != Place.Alone || entry.At >= _file.Length) return null;
        var reader = new Reader(_file.Span, entry.At, work);
        return reader.Next().AsInteger == length.Target && reader.Next().AsInteger is not null && reader.Next().AsWord == "obj" ? reader.Next().AsInteger : null;
    }

    /// <summary>Where the data of a stream end: where its length says, if it says so and the word for the end is there.</summary>
    private int End(int start, long? length, Work work)
    {
        var file = _file.Span;
        if (length is >= 0 && length <= file.Length - start)
        {
            var at = start + (int)length;
            var after = at;
            while (after < file.Length && after < at + 8 && Reader.IsSpace(file[after])) after++;
            if (file[after..].StartsWith("endstream"u8) || file[after..].StartsWith("endobj"u8)) return at;
        }
        var found = file[start..].IndexOf("endstream"u8);
        if (found < 0)
        {
            work.Add((file.Length - start) / 8);
            found = file[start..].IndexOf("endobj"u8);
        }
        if (found < 0) found = file.Length - start;
        work.Add(found / 8 + 10);
        if (found > 0 && file[start + found - 1] == '\n') found--;
        if (found > 0 && file[start + found - 1] == '\r') found--;
        return start + found;
    }

    private Value Unlock(Value value, int number, int generation)
    {
        if (value.AsText is { } text) return Value.Of(_cipher!.Text(text, number, generation));
        if (value.AsArray is { } array) for (var i = 0; i < array.Count; i++) array[i] = Unlock(array[i], number, generation);
        else if (value.AsDictionary is { } dictionary) for (var i = 0; i < dictionary.Count; i++) dictionary.Put(i, Unlock(dictionary[i].Value, number, generation));
        return value;
    }

    /// <summary>A stream full of objects (ISO 32000-1, 7.5.7). It is opened once.</summary>
    private Pack? Unpack(int number, Work work)
    {
        lock (_gate)
        {
            if (_packs.TryGetValue(number, out var known)) return known;
            // One may need another for its length. A long row of them would use up the stack, which nothing can catch.
            if (_opening.Count >= MostInside || !_opening.Add(number)) return null;
            try
            {
                return _packs[number] = Open();
            }
            finally
            {
                _opening.Remove(number);
            }
        }

        Pack? Open()
        {
            var item = _entries.TryGetValue(number, out var entry) && entry.Place == Place.Alone ? Alone(entry.At, number, work) : null;
            if (item?.Stream is null && _found is not null && _found.TryGetValue(number, out entry) && entry.Place == Place.Alone) item = Alone(entry.At, number, work);
            if (item?.Stream is not { } about || Data(item.Value, work) is not { } data) return null;
            if (Resolve(about["N"], work).AsInteger is not (> 0 and var count) || Resolve(about["First"], work).AsInteger is not (>= 0 and var first)) return null;
            var objects = new List<(int, int)>();
            var reader = new Reader(data, 0, work);
            for (; count > 0 && reader.At < first; count--)
            {
                if (reader.Next().AsInteger is not (>= 0 and <= int.MaxValue and var own) || reader.Next().AsInteger is not { } at) break;
                if (first + at < data.Length && at >= 0) objects.Add(((int)own, (int)(first + at)));
                else objects.Add((-1, 0));
            }
            return new(data, [.. objects]);
        }
    }

    // Streams

    /// <summary>The data as they stand in the file, or as they are once unlocked.</summary>
    public ReadOnlyMemory<byte> Raw(Item item, Work work)
    {
        var data = _file.Slice(item.Start, item.Length);
        if (!item.Locked || Filter(item, 0, work) is { Name: "Crypt" } crypt && (crypt.Parameters?["Name"].Is("Identity") ?? true)) return data;
        work.Add(item.Length);
        return _cipher!.Stream(data.Span, item.Number, item.Generation);
    }

    /// <summary>What a stream holds, or null when it is packed as pictures are.</summary>
    public byte[]? Data(Item item, Work work)
    {
        var raw = Raw(item, work);
        byte[]? data = null;
        for (var i = 0; Filter(item, i, work) is { } filter; i++)
        {
            if (filter.Name == "Crypt") continue;
            data = Filters.Open(filter.Name, data ?? raw.ToArray(), filter.Parameters, work);
            if (data is null) return null;
        }
        if (data is not null) return data;
        work.Add(raw.Length);
        return raw.ToArray();
    }

    private sealed record Step(string Name, Entries? Parameters);

    private Step? Filter(Item item, int index, Work work)
    {
        var about = item.Stream!;
        var (filter, parameters) = (Resolve(about["Filter"], work), Resolve(about.Has("DecodeParms") ? about["DecodeParms"] : about["DP"], work));
        if (filter.AsArray is { } filters)
        {
            if (index >= filters.Count) return null;
            (filter, parameters) = (Resolve(filters[index], work), parameters.AsArray is { } each ? index < each.Count ? Resolve(each[index], work) : default : index == 0 ? parameters : default);
        }
        else if (index > 0) return null;
        else if (parameters.AsArray is { Count: > 0 } one) parameters = Resolve(one[0], work);
        if (filter.AsName is not { } name) return null;
        if (parameters.AsDictionary is not { } plain) return new(name, null);
        for (var i = 0; i < plain.Count; i++) if (plain[i].Value.Kind == Kind.Reference) plain.Put(i, Resolve(plain[i].Value, work));
        return new(name, plain);
    }

    // The way in

    /// <summary>From the trailer to the pages. False when something on this way is not what it should be.</summary>
    private bool Enter(string? password, Work work)
    {
        if (!Unlock(Trailer, password, work)) return false;
        if (Resolve(Trailer["Root"], work).AsDictionary is not { } root || Resolve(root["Pages"], work).AsDictionary is null) return false;
        Root = root;
        Climb(root["Pages"], work);
        return Pages.Count > 0;
    }

    /// <summary>Makes what opens the file. False when the file says that it is locked but not how.</summary>
    private bool Unlock(Entries trailer, string? password, Work work)
    {
        (_cipher, _lock) = (null, -1);
        if (!trailer.Has("Encrypt")) return true;
        var place = trailer["Encrypt"];
        if (Resolve(place, work).IsNull) return true;
        if (Whole(place, 0).AsDictionary is not { } about) return false;
        var id = Resolve(trailer["ID"], work).AsArray is { Count: > 0 } parts ? Resolve(parts[0], work).AsText ?? [] : [];
        (_cipher, _lock) = (Cipher.Make(about, id, password), place.Target);
        _packs.Clear(); // what was read until now was still locked
        return true;

        // With what it refers to put in its place.
        Value Whole(Value value, int depth)
        {
            value = Resolve(value, work);
            if (depth < 4 && value.AsDictionary is { } dictionary) for (var i = 0; i < dictionary.Count; i++) dictionary.Put(i, Whole(dictionary[i].Value, depth + 1));
            return value;
        }
    }

    private sealed record Node(int Number, List<Value> Kids, Entries Given)
    {
        public int Next { get; set; }
    }

    private static readonly string[] Handed = ["Resources", "MediaBox", "CropBox", "Rotate"];

    private void Climb(Value top, Work work)
    {
        Pages.Clear();
        PageOf.Clear();
        var way = new Stack<Node>();
        var above = new HashSet<int>();
        var known = new Dictionary<int, bool>(); // whether there is anything where many pages may look
        way.Push(new(-1, [top], new()));
        while (way.TryPeek(out var node))
        {
            if (node.Next >= node.Kids.Count)
            {
                way.Pop();
                above.Remove(node.Number);
                continue;
            }
            work.Add(100);
            var place = node.Kids[node.Next++];
            if (place.Kind == Kind.Reference && above.Contains(place.Target) || Resolve(place, work).AsDictionary is not { } own)
            {
                Repaired = true;
                continue;
            }
            var given = new Entries();
            foreach (var key in Handed)
            {
                var value = own[key];
                if (IsNothing(value)) value = node.Given[key];
                if (!value.IsNull) given.Set(key, value);
            }
            if (Resolve(own["Kids"], work).AsArray is { } kids && !own["Type"].Is("Page"))
            {
                if (place.Kind == Kind.Reference) above.Add(place.Target);
                way.Push(new(place.Target, kids, given));
                continue;
            }
            if (own["Type"].Is("Pages")) continue; // a node without anything below it
            Add(place.Target, own, given, work);
        }

        bool IsNothing(Value value)
        {
            if (value.Kind != Kind.Reference) return value.IsNull;
            if (!known.TryGetValue(value.Target, out var isNothing)) known[value.Target] = isNothing = Resolve(value, work).IsNull;
            return isNothing;
        }
    }

    private void Add(int number, Entries own, Entries given, Work work)
    {
        if (Pages.Count >= MostPages) throw new StoppedException(PagesRejection.TooMuchWork, $"The file has over {MostPages} pages.");
        var media = Rectangle(given["MediaBox"], work) ?? Box.Letter;
        var crop = Rectangle(given["CropBox"], work)?.Within(media) ?? media;
        var turn = (int)((Resolve(given["Rotate"], work).AsInteger ?? 0) / 90 % 4 + 4) % 4 * 90;
        var unit = Resolve(own["UserUnit"], work).AsNumber is > 0 and <= 1e6 and var given1 ? given1 : 1;
        if (number > 0) PageOf.TryAdd(number, Pages.Count);
        Pages.Add(new(number, own, given["Resources"], media, crop, turn, unit));
    }

    private Dictionary<object, int>? _users;

    /// <summary>For what pages may have in common - their resources and the pictures in them - how many pages use it.</summary>
    public Dictionary<object, int> Users(Work work)
    {
        lock (_gate)
        {
            if (_users is not null) return _users;
            var users = new Dictionary<object, int>();
            foreach (var page in Pages) foreach (var one in Shared(page, work)) users[one] = users.GetValueOrDefault(one) + 1;
            return _users = users;
        }
    }

    private readonly ConcurrentDictionary<int, object[]> _shared = [];

    public object[] Shared(Leaf page, Work work)
    {
        if (page.Resources.Kind != Kind.Reference) return Resolve(page.Resources, work).AsDictionary is { } own ? Of(own, own) : [];
        // Each of a thousand pages may refer to the same long list.
        if (_shared.TryGetValue(page.Resources.Target, out var known)) return known;
        return _shared[page.Resources.Target] = Resolve(page.Resources, work).AsDictionary is { } resources ? Of(resources, page.Resources.Target) : [];

        static object[] Of(Entries resources, object name) => resources["XObject"].Kind == Kind.Reference ? [name, resources["XObject"].Target] : [name];
    }

    /// <summary>A rectangle from any two of its corners, or null when it is none or has no room.</summary>
    public Box? Rectangle(Value value, Work work)
    {
        if (Resolve(value, work).AsArray is not { Count: >= 4 } sides) return null;
        Span<double> numbers = stackalloc double[4];
        for (var i = 0; i < 4; i++)
        {
            var side = Resolve(sides[i], work);
            if (!side.IsNumber || Math.Abs(side.AsNumber) > 1e7) return null;
            numbers[i] = side.AsNumber;
        }
        var box = new Box(Math.Min(numbers[0], numbers[2]), Math.Min(numbers[1], numbers[3]), Math.Max(numbers[0], numbers[2]), Math.Max(numbers[1], numbers[3]));
        return box.Width > 0 && box.Height > 0 ? box : null;
    }

    // Without the table

    private bool Rebuild(string? password, Work work)
    {
        Repaired = _torn = true;
        _free.Clear();
        _packs.Clear();
        var walk = Walk(work);
        _entries = _found = walk.Found;
        var key = walk.Trailers.Find(trailer => trailer.Has("Encrypt")) ?? new();
        if (Unlock(key, password, work)) Spread(walk, work); // streams with objects can be read only once it is clear how they are locked
        // The last trailer that leads to pages; without any, whatever looks like the way in.
        foreach (var trailer in walk.Trailers)
        {
            if (!trailer.Has("Root")) continue;
            Trailer = trailer;
            if (!trailer.Has("Encrypt")) Lend(trailer);
            if (Enter(password, work)) return true;
        }
        var left = new List<Value>();
        foreach (var number in _entries.Keys.Order())
        {
            if (Get(number, work).Value.AsDictionary is not { } one) continue;
            if (one["Type"].Is("Page")) left.Add(Value.To(number));
            else if (one["Type"].Is("Catalog"))
            {
                Trailer = new();
                Trailer.Set("Root", Value.To(number));
                Lend(Trailer);
                if (Enter(password, work)) return true;
            }
        }
        if (left.Count == 0) return false;
        // Pages whose way in is lost, in the order of their numbers.
        Root = new();
        var tree = new Entries();
        tree.Set("Kids", Value.Of(left));
        Climb(Value.Of(tree), work);
        return Pages.Count > 0;

        void Lend(Entries trailer)
        {
            foreach (var name in (ReadOnlySpan<string>)["Encrypt", "ID"]) if (key.Has(name)) trailer.Set(name, key[name]);
        }
    }

    /// <summary>What a walk through the file has met: objects, in which order, which of them hold others, and the trailers, the last one first.</summary>
    private sealed record Walked(Dictionary<int, Entry> Found, Dictionary<int, int> Order, List<(int Number, int Order)> Holders, List<Entries> Trailers);

    /// <summary>Goes through the whole file for everything that begins as an object does. Of two with one number the later counts.</summary>
    private Walked Walk(Work work)
    {
        var file = _file.Span;
        var (found, order) = (new Dictionary<int, Entry>(), new Dictionary<int, int>());
        var holders = new List<(int, int)>();
        var trailers = new List<(int At, Entries Trailer)>();
        var count = 0;
        for (var at = 0; at < file.Length;)
        {
            var next = file[at..].IndexOf("obj"u8);
            work.Add((next < 0 ? file.Length - at : next) / 8 + 4);
            if (next < 0) break;
            var word = at + next;
            at = word + 3;
            if (Before(file, word, out var generation) is not (> 0 and var before) || Before(file, before, out var number) is not (>= 0 and var start) || number is <= 0 or > int.MaxValue) continue;
            var reader = new Reader(file, word + 3, work);
            var item = Body(ref reader, (int)number, (int)(generation & 0xFFFF), work, walking: true);
            if (item.Stream is not null) at = Math.Max(at, item.Start + item.Length);
            else
            {
                // An object that never ends must not take the ones after it along.
                var end = file[at..Math.Max(at, reader.At)].IndexOf("endobj"u8);
                at = end < 0 ? Math.Max(at, reader.At) : at + end;
            }
            found[(int)number] = new(Place.Alone, start, 0);
            order[(int)number] = count;
            if (item.Stream is { } about)
            {
                if (about["Type"].Is("ObjStm")) holders.Add(((int)number, count));
                else if (about["Type"].Is("XRef")) trailers.Add((start, about));
            }
            count++;
        }
        for (var at = 0; ;)
        {
            var next = file[at..].IndexOf("trailer"u8);
            work.Add((next < 0 ? file.Length - at : next) / 8 + 4);
            if (next < 0) break;
            at += next + 7;
            if (new Reader(file, at, work).Next().AsDictionary is { } trailer) trailers.Add((at, trailer));
        }
        return new(found, order, holders, [.. trailers.OrderByDescending(one => one.At).Select(one => one.Trailer)]);
    }

    /// <summary>Adds the objects that lie in others.</summary>
    private void Spread(Walked walk, Work work)
    {
        foreach (var lost in _packs.Where(pack => pack.Value is null).Select(pack => pack.Key).ToArray()) _packs.Remove(lost);
        foreach (var (holder, place) in walk.Holders)
        {
            if (walk.Order[holder] != place || Unpack(holder, work) is not { } pack) continue;
            for (var i = 0; i < pack.Objects.Length; i++)
            {
                var number = pack.Objects[i].Number;
                if (number <= 0 || walk.Order.TryGetValue(number, out var known) && known > place) continue;
                (walk.Found[number], walk.Order[number]) = (new(Place.Packed, holder, i), place);
            }
        }
    }

    /// <summary>The number that stands before a place, and where it starts; -1 when there is none.</summary>
    private static int Before(ReadOnlySpan<byte> file, int at, out long number)
    {
        number = 0;
        var end = at;
        while (end > 0 && Reader.IsSpace(file[end - 1])) end--;
        var start = end;
        while (start > 0 && end - start < 11 && Reader.IsDigit(file[start - 1])) start--;
        if (start == end) return -1;
        foreach (var digit in file[start..end]) number = number * 10 + digit - '0';
        return start;
    }
}
