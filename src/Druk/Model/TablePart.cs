namespace Druk;

/// <summary>The part of a table that stands on one page, for its <see cref="Table.Footer"/>. A row divided between two pages counts for the first of them.</summary>
/// <param name="First">The place of the first row that starts on the page, among all <see cref="Table.Rows"/>.</param>
/// <param name="End">The place after the last row that starts on the page, which is how many rows there are down to here.</param>
/// <param name="IsLast">Whether the table ends on the page.</param>
public readonly record struct TablePart(int First, int End, bool IsLast)
{
    /// <summary>The rows on the page: <c>items[part.Rows]</c> are the things they show, when <c>items</c> is the array that the rows were made from.</summary>
    public Range Rows => First..End;

    /// <summary>The rows on the pages before.</summary>
    public Range Before => ..First;

    /// <summary>All rows from the first one down to the end of the page.</summary>
    public Range SoFar => ..End;
}
