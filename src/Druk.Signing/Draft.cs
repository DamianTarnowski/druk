using System.Security.Cryptography;
using System.Text;
using Druk.Pdf;

namespace Druk.Signing;

/// <summary>
/// The file with a place for the signature: all that it was, and after it the objects that are new or changed (ISO 32000-1, 7.5.6 and 12.8). What was signed
/// before stays as it was, so older signatures stay good.
/// </summary>
internal sealed class Draft
{
    private const int MostFields = 1000, MostKept = 2000, MostStored = 100 << 20, Deepest = 50, Numeral = 10; // digits of the longest place in a file

    private readonly ReadOnlyMemory<byte> _pdf;
    private readonly SignatureOptions _options;
    private readonly Original _original;
    private readonly Dictionary<int, Entries> _open = [];
    private readonly Dictionary<int, byte[]> _lists = []; // the changed ones
    private readonly List<(int Number, string Dictionary, byte[] Data)> _streams = [];
    private int _free;

    private Draft(ReadOnlyMemory<byte> pdf, SignatureOptions options)
    {
        (_pdf, _options) = (pdf, options);
        _original = new(pdf, options.Password);
        _free = _original.Free;
    }

    /// <param name="pdf">The file.</param>
    /// <param name="options">What the signature says.</param>
    /// <param name="room">The most bytes the signature will have.</param>
    public static Unsigned Make(ReadOnlyMemory<byte> pdf, SignatureOptions options, int room)
    {
        var draft = new Draft(pdf, options);
        var number = draft.Change();
        var (file, hole) = draft.Write((number, draft.Signature(number)), room);
        return new(file, hole);
    }

    /// <summary>The same with a place for a time stamp of the whole file, which gets a field of its own (EN 319 142-1, 5.4.3). It is no change to what an author has certified.</summary>
    public static Unsigned MakeStamp(ReadOnlyMemory<byte> pdf, string? password, int room)
    {
        var draft = new Draft(pdf, new() { Password = password, Description = "Time stamp" });
        var number = draft.Change(isStamp: true);
        var (file, hole) = draft.Write((number, "<</Type /DocTimeStamp /Filter /Adobe.PPKLite /SubFilter /ETSI.RFC3161"), room);
        return new(file, hole);
    }

    /// <summary>What is in the signatures of a file, the oldest first, and the certificates and lists kept beside them (EN 319 142-1, 5.4.2).</summary>
    public static (List<byte[]> Signatures, List<byte[]> Certificates, List<byte[]> Lists) Read(ReadOnlyMemory<byte> pdf, string? password)
    {
        var draft = new Draft(pdf, new() { Password = password });
        var catalogue = draft.Catalogue();
        var signatures = new List<byte[]>();
        if (catalogue["AcroForm"] is { } form && Entries.Read(draft.Resolve(form), out _)["Fields"] is { } fields)
        {
            foreach (var one in Values.List(draft.Resolve(fields), MostFields))
            {
                var field = Entries.Read(draft.Resolve(one), out _);
                if (field["Kids"] is not null) throw NotSignedException.Unknown("it has a form");
                if (field["V"] is not { } value) continue;
                var text = Entries.Read(draft.Resolve(value), out _)["Contents"] is { Length: > 2 } known && known.Span[0] == '<' ? known.Span[1..^1] : throw NotSignedException.Damaged("a signature in it is empty");
                var bytes = new byte[text.Length / 2];
                if (Convert.FromHexString(text, bytes, out _, out _) != System.Buffers.OperationStatus.Done) throw NotSignedException.Damaged("a signature in it is no signature");
                signatures.Add(bytes);
            }
        }
        var store = catalogue["DSS"] is { } kept ? Entries.Read(draft.Resolve(kept), out _) : new();
        return (signatures, draft.Kept(store, "Certs").ConvertAll(one => one.Data), draft.Kept(store, "CRLs").ConvertAll(one => one.Data));
    }

    /// <summary>The file with certificates and lists of revoked ones after it. What it has already is not added again.</summary>
    public static byte[] Keep(ReadOnlyMemory<byte> pdf, string? password, IEnumerable<byte[]> certificates, IEnumerable<byte[]> lists)
    {
        var draft = new Draft(pdf, new() { Password = password });
        var catalogue = draft.Catalogue();
        var store = catalogue["DSS"] is { } kept ? Entries.Read(draft.Resolve(kept), out _) : new();
        store.Set("Type", "/DSS");
        long size = 0;
        foreach (var (name, all) in new[] { ("Certs", certificates), ("CRLs", lists) })
        {
            var old = draft.Kept(store, name);
            var known = old.Select(one => Convert.ToHexString(SHA256.HashData(one.Data))).ToHashSet(StringComparer.Ordinal);
            var references = old.ConvertAll(one => $"{one.Number} 0 R");
            size += old.Sum(one => (long)one.Data.Length);
            foreach (var data in all)
            {
                if (!known.Add(Convert.ToHexString(SHA256.HashData(data)))) continue;
                references.Add($"{draft._free} 0 R");
                draft._streams.Add((draft._free++, "", data));
                size += data.Length;
            }
            if (references.Count > MostKept) throw new NotSignedException(SigningRejection.TooLarge, $"A file can have {MostKept} certificates and as many lists beside its signatures.");
            if (references.Count > 0) store.Set(name, $"[{string.Join(' ', references)}]");
        }
        if (draft._streams.Count == 0) return pdf.ToArray();
        // More could be written, but this package would not read it again.
        if (size > MostStored) throw new NotSignedException(SigningRejection.TooLarge, $"The certificates and lists beside the signatures would take over {MostStored >> 20} MB.");
        catalogue.Set("DSS", store.Write());
        return draft.Write(null, 0).File;
    }

    private List<(int Number, byte[] Data)> Kept(Entries store, string name) => store[name] is { } list
        ? Values.List(Resolve(list), MostKept).ConvertAll(one => Values.Reference(one) is { } number ? (number, _original.Data(number)) : throw NotSignedException.Damaged("there is something else where a certificate should be"))
        : [];

    private Entries Catalogue()
    {
        var catalogue = Open(Values.Reference(_original.Trailer["Root"]) ?? throw NotSignedException.Damaged("it does not say where the document is"));
        return catalogue.Is("Type", "/Catalog") ? catalogue : throw NotSignedException.Damaged("there is something else where the document should be");
    }

    /// <summary>Finds or makes the field of the signature and the empty ones for others, and returns the number the signature will have.</summary>
    private int Change(bool isStamp = false)
    {
        var catalogue = Catalogue();
        var signature = _free++;

        Entries form;
        if (catalogue["AcroForm"] is not { } known)
        {
            catalogue.Set("AcroForm", $"{_free} 0 R");
            _open[_free++] = form = new();
        }
        else form = Values.Reference(known) is { } number ? Open(number) : throw NotSignedException.Unknown("it has a form");
        var fields = form["Fields"] is { } list ? Values.List(Resolve(list), MostFields).ConvertAll(one => Open(Values.Reference(one) ?? throw NotSignedException.Unknown("it has a form"))) : [];
        var isCertified = !isStamp && Certify(catalogue, signature, fields.Exists(field => field["V"] is not null));

        var (page, area) = Place(catalogue, _options.Area);
        var names = fields.Select(field => field["T"] is { } known ? Encoding.Latin1.GetString(known.Span) : "").ToHashSet(StringComparer.Ordinal);
        var name = 1; // of the next signature
        // A place that was kept for a signature is taken before a new one is made: the one that is asked for, or without a wish the first.
        var own = isStamp ? null : fields.Find(field => field.Is("FT", "/Sig") && field["V"] is null && (area is null || field.Is("Rect", area.Value.Rectangle) && Values.Reference(field["P"]) == page));
        if (own is null)
        {
            if (isCertified) throw new NotSignedException(SigningRejection.NotAllowed, $"The author has certified the file and kept no place for this signature. That is what {nameof(SignatureOptions)}.{nameof(SignatureOptions.PlacesForOthers)} is for.");
            own = Field(page, area, Said(_options.Description) ?? Said(_options.Name) ?? "Signature");
        }
        own.Set("V", $"{signature} 0 R");
        if (_options.PlacesForOthers.Count == 0) return signature;
        if (isCertified || _options.Certify == Certification.NoChanges) throw new NotSignedException(SigningRejection.NotAllowed, "No places can be added for others once a file is certified, and none make sense in one that is certified as finished.");
        foreach (var other in _options.PlacesForOthers)
        {
            (page, area) = Place(catalogue, other);
            Field(page, area, "Signature");
        }
        return signature;

        Entries Field(int page, (string Rectangle, string Size)? area, string description)
        {
            if (fields.Count == MostFields) throw new NotSignedException(SigningRejection.TooLarge, $"A file can have {MostFields} signatures.");
            while (!names.Add($"(Signature{name})")) name++;
            var self = _free++;
            Append(form, "Fields", $"{self} 0 R");
            form.Set("SigFlags", "3"); // there are signatures, and only adding to the file leaves them good
            Append(Open(page), "Annots", $"{self} 0 R");
            var field = new Entries();
            field.Set("Type", "/Annot");
            field.Set("Subtype", "/Widget");
            field.Set("FT", "/Sig");
            field.Set("T", $"(Signature{name})");
            field.Set("TU", PdfFile.TextString(description));
            field.Set("F", "132"); // it is printed, and stays where it is
            field.Set("P", $"{page} 0 R");
            field.Set("Rect", area is null ? "[0 0 0 0]" : area.Value.Rectangle);
            if (area is { } seen)
            {
                _streams.Add((_free, $"/Type /XObject /Subtype /Form /BBox [0 0 {seen.Size}] /Resources <<>>", [])); // PDF/A wants one, even with nothing in it
                field.Set("AP", $"<</N {_free++} 0 R>>");
            }
            if (catalogue["StructTreeRoot"] is { } structure) field.Set("StructParent", Tag(structure, page, self));
            _open[self] = field;
            fields.Add(field);

            // The words that ETSI adds to PDF 1.7 are to be announced (EN 319 142-1, 5.6).
            var extensions = catalogue["Extensions"] is { } others ? Entries.Read(Resolve(others), out _) : new();
            if (extensions["ESIC"] is null)
            {
                extensions.Set("ESIC", "<</BaseVersion /1.7 /ExtensionLevel 2>>");
                catalogue.Set("Extensions", extensions.Write());
            }
            return field;
        }
    }

    private static string? Said(string? text) => string.IsNullOrWhiteSpace(text) ? null : Metadata.Clean(text);

    /// <summary>A dictionary that will be written anew when somebody changes it.</summary>
    private Entries Open(int number)
    {
        if (!_open.TryGetValue(number, out var entries)) _open[number] = entries = Entries.Read(_original.Object(number), out _);
        return entries;
    }

    /// <summary>The value itself or what it points to, as it is by now.</summary>
    private ReadOnlyMemory<byte> Resolve(ReadOnlyMemory<byte> value) => Values.Reference(value) is { } number && _lists.TryGetValue(number, out var list) ? list : _original.Resolve(value);

    /// <summary>Puts one more value into a list, which may be missing, stand right here or be an object of its own.</summary>
    /// <param name="owner">What has the list.</param>
    /// <param name="name">Its name there.</param>
    /// <param name="item">The value.</param>
    /// <param name="alone">Whether a list of one may be written without a list, as in the structure.</param>
    private void Append(Entries owner, string name, string item, bool alone = false)
    {
        if (owner[name] is not { } value)
        {
            owner.Set(name, $"[{item}]");
            return;
        }
        var list = Resolve(value);
        if (alone && (list.Length == 0 || list.Span[0] != '[')) owner.Set(name, $"[{Encoding.Latin1.GetString(value.Span)} {item}]");
        else if (Values.Reference(value) is { } number) _lists[number] = Values.Longer(list, item);
        else owner.Set(name, Values.Longer(list, item));
    }

    /// <summary>What an earlier certification allows, and the one that is asked for (ISO 32000-1, 12.8.2.2).</summary>
    /// <returns>Whether the author has certified it before, so that nothing may be added but a signature in a place that was kept for it.</returns>
    private bool Certify(Entries catalogue, int signature, bool isSigned)
    {
        var isCertified = false;
        if (catalogue["Perms"] is { } allowed && Entries.Read(_original.Resolve(allowed), out _)["DocMDP"] is { } author)
        {
            var references = Entries.Read(_original.Resolve(author), out _)["Reference"] is { } list ? Values.List(_original.Resolve(list), 10) : [];
            var strict = references.ConvertAll(one => Entries.Read(_original.Resolve(one), out _)).Find(one => one.Is("TransformMethod", "/DocMDP")) is not { } limits || limits["TransformParams"] is { } parameters && Entries.Read(_original.Resolve(parameters), out _).Is("P", "1");
            isCertified = true;
            if (strict) throw new NotSignedException(SigningRejection.NotAllowed, "The author has certified the file as finished, so one more signature would break that one.");
        }
        if (_options.Certify is not { } certification) return isCertified;
        if (!Enum.IsDefined(certification)) throw new NotSignedException(SigningRejection.NotAllowed, $"There is no certification {certification}.");
        if (isSigned || isCertified) throw new NotSignedException(SigningRejection.NotAllowed, "Only the first signature can certify a file, and this one is signed already.");
        var rights = catalogue["Perms"] is { } some ? Entries.Read(_original.Resolve(some), out _) : new();
        rights.Set("DocMDP", $"{signature} 0 R");
        catalogue.Set("Perms", rights.Write());
        return false;
    }

    /// <summary>The page of a signature, and where it stands there. One that is not to be seen still belongs to a page, the first one.</summary>
    private (int Page, (string Rectangle, string Size)? Area) Place(Entries catalogue, Area? place)
    {
        var wanted = place?.Page ?? 1;
        var before = 0;
        ReadOnlyMemory<byte>? paper = null, turn = null;
        var number = Values.Reference(catalogue["Pages"]) ?? throw NotSignedException.Damaged("its pages are missing");
        for (var depth = 0; ; depth++)
        {
            if (depth == Deepest) throw NotSignedException.Damaged("its pages stand in one another too deep");
            var entries = Entries.Read(_original.Object(number), out _);
            (paper, turn) = (entries["MediaBox"] ?? paper, entries["Rotate"] ?? turn);
            if (entries.Is("Type", "/Page")) break;
            if (!entries.Is("Type", "/Pages") || entries["Kids"] is not { } list) throw NotSignedException.Damaged("its pages are missing");
            var count = entries.Int("Count");
            if (depth == 0 && (wanted < 1 || wanted > count)) throw new NotSignedException(SigningRejection.WrongPlace, $"There is no page {wanted}. The file has {count}.");
            var kids = Values.List(_original.Resolve(list), count);
            number = 0;
            if (kids.Count == count && wanted - (long)before - 1 is var at && at >= 0 && at < count) (number, before) = (Known(kids[(int)at]), wanted - 1); // all of them pages
            else
                foreach (var kid in kids)
                {
                    var here = Known(kid);
                    var part = Entries.Read(_original.Object(here), out _);
                    var pages = part.Is("Type", "/Page") ? 1 : part.Int("Count");
                    if (wanted <= (long)before + pages)
                    {
                        number = here;
                        break;
                    }
                    before += pages;
                }
            if (number == 0) throw NotSignedException.Damaged("some of its pages are missing");
        }
        if (place is not { } area) return (number, null);
        var sides = paper is { } given ? Values.List(_original.Resolve(given), 4).ConvertAll(Values.Number) : [];
        if (sides.Count != 4) throw NotSignedException.Damaged("the size of a page is missing");
        if (turn is { } turned && !_original.Resolve(turned).Span.SequenceEqual("0"u8)) throw NotSignedException.Unknown($"page {wanted} is turned");
        var (left, top, right, bottom) = (sides[0] + area.Left, sides[3] - area.Top, sides[0] + area.Left + area.Width, sides[3] - area.Top - area.Height);
        const double Off = 0.01;
        if (!(area.Width > 0 && area.Height > 0 && left >= sides[0] - Off && bottom >= sides[1] - Off && right <= sides[2] + Off && top <= sides[3] + Off))
            throw new NotSignedException(SigningRejection.WrongPlace, FormattableString.Invariant($"The place of the signature, {area.Width} by {area.Height} points at {area.Left} from the left and {area.Top} from the top, does not lie on page {wanted}."));
        return (number, ($"[{PdfFile.Number(left)} {PdfFile.Number(bottom)} {PdfFile.Number(right)} {PdfFile.Number(top)}]", $"{PdfFile.Number(area.Width)} {PdfFile.Number(area.Height)}"));

        static int Known(ReadOnlyMemory<byte> kid) => Values.Reference(kid) ?? throw NotSignedException.Damaged("some of its pages are missing");
    }

    /// <summary>Gives the field an element at the end of the document, so that it is read aloud, and returns its number in the common list.</summary>
    private string Tag(ReadOnlyMemory<byte> structure, int page, int field)
    {
        var root = Open(Values.Reference(structure) ?? throw NotSignedException.Damaged("its structure is missing"));
        var whole = Values.Reference(root["K"]) ?? throw NotSignedException.Unknown("its structure starts with something else than one element");
        var element = _free++;
        Append(Open(whole), "K", $"{element} 0 R", alone: true);
        var next = root.Int("ParentTreeNextKey");
        if (next == int.MaxValue) throw NotSignedException.Damaged("its structure is broken");
        var parents = Open(Values.Reference(root["ParentTree"]) ?? throw NotSignedException.Damaged("its structure is broken"));
        if (parents["Kids"] is not null) throw NotSignedException.Unknown("its structure is divided in a way Druk does not use");
        Append(parents, "Nums", $"{next} {element} 0 R");
        root.Set("ParentTreeNextKey", PdfFile.Number(next + 1.0, 0));
        var entries = new Entries();
        entries.Set("S", "/Form");
        entries.Set("P", $"{whole} 0 R");
        entries.Set("Pg", $"{page} 0 R");
        entries.Set("K", $"<</Type /OBJR /Pg {page} 0 R /Obj {field} 0 R>>");
        _open[element] = entries;
        return PdfFile.Number(next, 0);
    }

    /// <summary>What the signature says in words.</summary>
    private string Signature(int number)
    {
        var text = new StringBuilder("<</Type /Sig /Filter /Adobe.PPKLite /SubFilter /ETSI.CAdES.detached");
        var count = 0;
        Say("Name", Said(_options.Name));
        Say("Reason", Said(_options.Reason));
        Say("Location", Said(_options.Location));
        Say("ContactInfo", Said(_options.Contact));
        Say("M", _options.Time is { } time ? Metadata.Stamp(time) : null);
        if (_options.Certify is { } certification) text.Append(" /Reference [<</Type /SigRef /TransformMethod /DocMDP /TransformParams <</Type /TransformParams /P ").Append((int)certification).Append(" /V /1.2>>>>]");
        return text.ToString();

        void Say(string name, string? value)
        {
            if (value is null) return;
            var written = PdfFile.TextString(value);
            if (_original.Encryption is { } encryption)
            {
                // This object may not stand among the packed ones, which are encrypted as a whole, so its texts are encrypted one by one.
                var plain = written[0] == '<' ? Convert.FromHexString(written.AsSpan(1, written.Length - 2)) : Encoding.Latin1.GetBytes(value);
                written = $"<{Convert.ToHexString(encryption.Encrypt(~(number * 8 + count++), plain))}>"; // two that are equal must not look equal
            }
            text.Append(" /").Append(name).Append(' ').Append(written);
        }
    }

    /// <param name="signature">The number of the signature, and what it says up to its bytes. Without one the file only gets longer.</param>
    /// <param name="room">The most bytes the signature will have.</param>
    private (byte[] File, Range Hole) Write((int Number, string Said)? signature, int room)
    {
        var file = new ByteWriter((int)Math.Min(Array.MaxLength, _pdf.Length + 2L * room + 8192)).Bytes(_pdf.Span);
        if (_pdf.Span[^1] is not ((byte)'\n' or (byte)'\r')) file.Byte((byte)'\n');
        var places = new SortedDictionary<int, (byte Kind, int Place, int Index)>();
        var from = file.Length;

        var heads = new ByteWriter();
        var bodies = new ByteWriter(4096);
        int packed = _free++, count = 0;
        foreach (var (number, body) in _open.Where(one => one.Value.IsChanged).Select(one => (one.Key, one.Value.Write())).Concat(_lists.Select(one => (one.Key, one.Value))).OrderBy(one => one.Key))
        {
            heads.Int(number).Byte((byte)' ').Int(bodies.Length).Byte((byte)' ');
            bodies.Bytes(body).Byte((byte)'\n');
            places[number] = (2, packed, count++);
        }
        Stream(packed, $"/Type /ObjStm /N {count} /First {heads.Length}", [.. heads.Written, .. bodies.Written]);
        foreach (var (number, dictionary, data) in _streams) Stream(number, dictionary, data);

        var (range, start, end) = (0, file.Length, file.Length);
        if (signature is { } wanted)
        {
            places[wanted.Number] = (1, file.Length, 0);
            file.Int(wanted.Number).Text(" 0 obj\n").Text(wanted.Said).Text(" /ByteRange [0 ");
            range = file.Length;
            file.Text(new(' ', 3 * Numeral + 2)).Text("] /Contents ");
            start = file.Length;
            file.Byte((byte)'<');
            file.Take(checked(2 * room)).Fill((byte)'0');
            file.Byte((byte)'>');
            end = file.Length;
            file.Text(">>\nendobj\n");
        }

        // The second half of the identifier tells one state of the file from another. Here it comes from what was and what is new.
        var id = _original.Trailer["ID"] is { } known ? Values.List(_original.Resolve(known), 2) : [];
        var mark = Convert.ToHexString(SHA256.HashData([.. id.Count > 1 ? id[1].Span : [], .. file.Written[from..start]]).AsSpan(0, 16));
        var first = id.Count > 0 ? Encoding.Latin1.GetString(id[0].Span) : $"<{mark}>";

        var self = _free++;
        var table = file.Length;
        places[self] = (1, table, 0);
        var rows = new ByteWriter(places.Count * 7);
        var index = new StringBuilder();
        var (run, last) = (0, -1);
        foreach (var (number, (kind, place, at)) in places)
        {
            if (number != last + 1 || run == 0)
            {
                if (run > 0) index.Append(run).Append(' ');
                index.Append(number).Append(' ');
                run = 0;
            }
            (run, last) = (run + 1, number);
            rows.Byte(kind).U32((uint)place).U16(at);
        }
        index.Append(run);
        file.Int(self).Text($" 0 obj\n<</Type /XRef /Size {_free} /W [1 4 2] /Index [{index}] /Prev {_original.Start} /Root {Same("Root")}");
        if (_original.Trailer["Info"] is not null) file.Text($" /Info {Same("Info")}");
        if (_original.Trailer["Encrypt"] is not null) file.Text($" /Encrypt {Same("Encrypt")}");
        file.Text($" /ID [{first} <{mark}>] /Length {rows.Length}>>\nstream\n").Bytes(rows.Written).Text($"\nendstream\nendobj\nstartxref\n{table}\n%%EOF\n");

        var whole = file.ToArray();
        if (signature is not null) Encoding.ASCII.GetBytes(FormattableString.Invariant($"{start} {end} {whole.Length - end}").PadRight(3 * Numeral + 2), whole.AsSpan(range));
        return (whole, start..end);

        string Same(string name) => Encoding.Latin1.GetString(_original.Trailer[name]!.Value.Span);

        void Stream(int number, string dictionary, byte[] data)
        {
            places[number] = (1, file.Length, 0);
            var small = Deflate.Zlib(data);
            if (small.Length < data.Length) (data, dictionary) = (small, dictionary + " /Filter /FlateDecode");
            if (_original.Encryption is { } encryption) data = encryption.Encrypt(number, data);
            file.Int(number).Text($" 0 obj\n<<{dictionary} /Length {data.Length}>>\nstream\n").Bytes(data).Text("\nendstream\nendobj\n");
        }
    }

}

/// <summary>A file that is finished but for the signature. It holds nothing else, because somebody may have to be waited for before that comes.</summary>
/// <param name="bytes">The whole file.</param>
/// <param name="hole">Where the signature goes, with the marks around it. All before and after is signed.</param>
internal sealed class Unsigned(byte[] bytes, Range hole)
{
    public byte[] Bytes => bytes;

    /// <summary>The most bytes the signature may have.</summary>
    public int Room { get; } = (hole.End.Value - hole.Start.Value - 2) / 2;

    /// <summary>The hash of all but the signature.</summary>
    public byte[] Hash(HashAlgorithmName name)
    {
        using var hash = IncrementalHash.CreateHash(name);
        hash.AppendData(bytes.AsSpan(..hole.Start));
        hash.AppendData(bytes.AsSpan(hole.End..));
        return hash.GetHashAndReset();
    }

    /// <summary>Puts the signature in its place. What is left there stays zeros.</summary>
    public byte[] Fill(byte[] signature)
    {
        if (!Convert.TryToHexString(signature, bytes.AsSpan(hole)[1..^1], out _)) throw new ArgumentException("The signature is longer than its place.");
        return bytes;
    }
}
