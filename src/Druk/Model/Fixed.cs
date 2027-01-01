using System.Collections;

namespace Druk;

/// <summary>
/// A list of its own: it copies what it is given, nobody can change it, and it equals another one with equal contents. With it a document is a plain value,
/// however it was put together.
/// </summary>
internal sealed class Fixed<T> : IReadOnlyList<T>, IEquatable<Fixed<T>>
{
    private readonly T[] _items;
    private int _hash; // kept, because the same list may stand in a document very many times

    private Fixed(T[] items) => _items = items;

    public static Fixed<T> Empty { get; } = new([]);

    public ReadOnlySpan<T> Items => _items;

    public int Count => _items.Length;

    public T this[int index] => _items[index];

    public static Fixed<T> Of(IReadOnlyList<T> items, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(items))] string? name = null)
    {
        ArgumentNullException.ThrowIfNull(items, name);
        return items as Fixed<T> ?? (items.Count == 0 ? Empty : new([.. items]));
    }

    public static Fixed<T> Of(ReadOnlySpan<T> items) => items.IsEmpty ? Empty : new(items.ToArray());

    public bool Equals(Fixed<T>? other) => ReferenceEquals(this, other) || other is not null && GetHashCode() == other.GetHashCode() && _items.AsSpan().SequenceEqual(other._items);

    public override bool Equals(object? obj) => Equals(obj as Fixed<T>);

    public override int GetHashCode()
    {
        if (_hash != 0) return _hash;
        var hash = new HashCode();
        foreach (var item in _items) hash.Add(item);
        var value = hash.ToHashCode();
        return _hash = value == 0 ? 1 : value;
    }

    /// <summary>Only how many there are, because all that is in a document may be more than anybody can write down.</summary>
    public override string ToString() => $"[{_items.Length}]";

    public IEnumerator<T> GetEnumerator() => ((IEnumerable<T>)_items).GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => _items.GetEnumerator();
}
