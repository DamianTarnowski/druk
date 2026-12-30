namespace Druk;

/// <summary>
/// A time that equals another one only with the same offset from UTC. .NET calls noon in Warsaw equal to eleven in London, but the file says which it was, and
/// equal documents have to give equal files.
/// </summary>
internal readonly record struct Moment(DateTime Clock, TimeSpan Offset)
{
    public DateTimeOffset Time => new(Clock, Offset);

    public static Moment? Of(DateTimeOffset? time) => time is { } known ? new(known.DateTime, known.Offset) : null;
}
