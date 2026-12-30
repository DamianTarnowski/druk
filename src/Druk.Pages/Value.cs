namespace Druk.Pages;

internal enum Kind : byte { Null, Bool, Integer, Real, Name, Text, Array, Dictionary, Reference, Word }

/// <summary>
/// Any object of a PDF (ISO 32000-1, 7.3). A structure, so that the long lists of numbers in fonts are one piece of memory. <see cref="Kind.Word"/> is what no
/// object starts with, such as <c>endobj</c> or an operator.
/// </summary>
internal readonly struct Value
{
    private readonly long _number;
    private readonly object? _held;

    private Value(Kind kind, long number, object? held) => (Kind, _number, _held) = (kind, number, held);

    public Kind Kind { get; }

    public static Value Of(bool value) => new(Kind.Bool, value ? 1 : 0, null);

    public static Value Of(long value) => new(Kind.Integer, value, null);

    public static Value Of(double value) => new(Kind.Real, BitConverter.DoubleToInt64Bits(value), null);

    /// <summary>A name without its slash; every character stands for one byte.</summary>
    public static Value Name(string name) => new(Kind.Name, 0, name);

    public static Value Word(string word) => new(Kind.Word, 0, word);

    public static Value Of(byte[] text) => new(Kind.Text, 0, text);

    public static Value Of(List<Value> array) => new(Kind.Array, 0, array);

    public static Value Of(Entries dictionary) => new(Kind.Dictionary, 0, dictionary);

    public static Value To(int number) => new(Kind.Reference, number, null);

    public bool IsNull => Kind == Kind.Null;

    public bool IsNumber => Kind is Kind.Integer or Kind.Real;

    public bool AsBool => Kind == Kind.Bool && _number != 0;

    /// <summary>A whole number, also when it was written as 12.0.</summary>
    public long? AsInteger => Kind switch { Kind.Integer => _number, Kind.Real when Math.Abs(AsNumber) < 1e15 => (long)AsNumber, _ => null };

    public double AsNumber => Kind switch { Kind.Integer => _number, Kind.Real => BitConverter.Int64BitsToDouble(_number), _ => 0 };

    public string? AsName => Kind == Kind.Name ? (string)_held! : null;

    public string? AsWord => Kind == Kind.Word ? (string)_held! : null;

    public byte[]? AsText => Kind == Kind.Text ? (byte[])_held! : null;

    public List<Value>? AsArray => Kind == Kind.Array ? (List<Value>)_held! : null;

    public Entries? AsDictionary => Kind == Kind.Dictionary ? (Entries)_held! : null;

    /// <summary>The number of the object this refers to, or -1.</summary>
    public int Target => Kind == Kind.Reference ? (int)_number : -1;

    public bool Is(string name) => Kind == Kind.Name && (string)_held! == name;
}

/// <summary>A dictionary in the order it was written in. Of two entries with one key the later counts.</summary>
internal sealed class Entries
{
    private const int Few = 12;

    private readonly List<(string Key, Value Value)> _entries = [];
    private Dictionary<string, int>? _places;

    public int Count => _entries.Count;

    public (string Key, Value Value) this[int index] => _entries[index];

    public Value this[string key] => Find(key) is >= 0 and var at ? _entries[at].Value : default;

    public bool Has(string key) => Find(key) >= 0;

    public void Set(string key, Value value)
    {
        if (Find(key) is >= 0 and var at)
        {
            _entries[at] = (key, value);
            return;
        }
        _places?.Add(key, _entries.Count);
        _entries.Add((key, value));
        if (_entries.Count != Few) return;
        _places = new(StringComparer.Ordinal);
        for (var i = 0; i < Few; i++) _places.Add(_entries[i].Key, i);
    }

    public void Put(int index, Value value) => _entries[index] = (_entries[index].Key, value);

    private int Find(string key)
    {
        if (_places is not null) return _places.TryGetValue(key, out var at) ? at : -1;
        for (var i = 0; i < _entries.Count; i++) if (_entries[i].Key == key) return i;
        return -1;
    }
}
