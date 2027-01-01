using System.Buffers;

namespace Druk.Pages;

/// <summary>Addresses that say only what differs from another one (RFC 3986, 5.2).</summary>
internal static class WebAddress
{
    private static readonly SearchValues<char> InScheme = SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+-.");

    private sealed record Pieces(string? Scheme, string? Server, string Path, string? Query, string? Fragment);

    /// <summary>The whole address. One that is whole already stays as it is, also with steps in it that go back, and so does everything when the other one is not.</summary>
    /// <param name="at">The address that it is seen from.</param>
    /// <param name="address">The address.</param>
    public static string Whole(string at, string address)
    {
        var (its, own) = (Split(at), Split(address));
        if (own.Scheme is not null || its.Scheme is null) return address;
        var (server, path, query) = own switch
        {
            { Server: not null } => (own.Server, Even(own.Path), own.Query),
            { Path: "" } => (its.Server, its.Path, own.Query ?? its.Query),
            { Path: ['/', ..] } => (its.Server, Even(own.Path), own.Query),
            _ => (its.Server, Even(its is { Server: not null, Path: "" } ? "/" + own.Path : its.Path[..(its.Path.LastIndexOf('/') + 1)] + own.Path), own.Query),
        };
        return $"{its.Scheme}:{(server is null ? "" : "//" + server)}{path}{(query is null ? "" : "?" + query)}{(own.Fragment is null ? "" : "#" + own.Fragment)}";
    }

    private static Pieces Split(string text)
    {
        string? scheme = null, server = null, query = null, fragment = null;
        if (text.IndexOf('#') is >= 0 and var mark) (text, fragment) = (text[..mark], text[(mark + 1)..]);
        if (text.IndexOf('?') is >= 0 and var asks) (text, query) = (text[..asks], text[(asks + 1)..]);
        if (text.IndexOf(':') is > 0 and var ends && char.IsAsciiLetter(text[0]) && !text.AsSpan(0, ends).ContainsAnyExcept(InScheme)) (scheme, text) = (text[..ends], text[(ends + 1)..]);
        if (text.StartsWith("//", StringComparison.Ordinal))
        {
            var end = text.IndexOf('/', 2) is >= 0 and var found ? found : text.Length;
            (server, text) = (text[2..end], text[end..]);
        }
        return new(scheme, server, text, query, fragment);
    }

    /// <summary>The path without steps that stay where they are or go back.</summary>
    private static string Even(string path)
    {
        var (steps, all) = (new List<string>(), path.Split('/'));
        var first = path.StartsWith('/') ? 1 : 0;
        for (var i = 0; i < all.Length; i++)
        {
            if (all[i] is not ("." or ".."))
            {
                steps.Add(all[i]);
                continue;
            }
            if (all[i] == ".." && steps.Count > first)
            {
                steps.RemoveAt(steps.Count - 1);
                if (steps.Count == 0)
                {
                    steps.Add(""); // the stroke behind the step stays
                    first = 1;
                }
            }
            if (i == all.Length - 1) steps.Add("");
        }
        return string.Join('/', steps);
    }
}
