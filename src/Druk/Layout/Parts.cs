namespace Druk.Layout;

/// <summary>
/// Some neighbours out of a list, where the first and the last may be what was left when a page ended in the middle of one. Taking a page off a long list
/// costs the same however long the list is, because nothing is copied.
/// </summary>
internal readonly struct Parts<T>(T[] all, int start, int end, T? first = null, T? last = null) where T : class
{
    private int Lead => first is null ? 0 : 1;

    public int Count => Lead + end - start + (last is null ? 0 : 1);

    public T this[int index] => index < Lead ? first! : index < Lead + end - start ? all[start + index - Lead] : last!;

    public T[] All => all;

    /// <summary>The whole ones: from the first of these places up to the second.</summary>
    public (int Start, int End) Whole => (start, end);

    public T? First => first;

    public T? Last => last;

    /// <summary>The first few, and after them the beginning of the next one.</summary>
    public Parts<T> Before(int count, T? cut = null) =>
        new(all, start, start + Math.Clamp(count - Lead, 0, end - start), count > 0 ? first : null, count > Lead + end - start ? last : cut);

    /// <summary>What is left after the first few, with the rest of one that was cut in front.</summary>
    public Parts<T> After(int count, T? rest = null) =>
        new(all, start + Math.Clamp(count - Lead, 0, end - start), end, count == 0 ? first : rest, count > Lead + end - start ? null : last);
}
