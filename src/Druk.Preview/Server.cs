using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Druk.Live;

/// <summary>Told by .NET that the code of the program has changed.</summary>
internal static class Changes
{
    public static event Action? Changed;

    /// <summary>Called by .NET after a hot reload, found by its name.</summary>
    internal static void UpdateApplication(Type[]? types) => Changed?.Invoke();
}

/// <summary>
/// As much of HTTP/1.1 as a browser on the same computer needs to show a document: requests for a few files, answered one to a connection, and a stream of events
/// that says when there is something new. Web pages from elsewhere get nothing: only an address of this computer is answered, whatever name led here.
/// </summary>
internal sealed class Server(Func<Document> make, PreviewOptions options)
{
    private const int FirstPort = 5350, Ports = 20, MostRequest = 16 * 1024, MostConnections = 64;

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10), Beat = TimeSpan.FromSeconds(15);

    private readonly SemaphoreSlim _connections = new(MostConnections);
    private readonly Lock _gate = new();
    private readonly string _run = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8)); // so that a page knows a program that was started anew
    private readonly TaskCompletionSource _visited = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private TaskCompletionSource _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private View? _view;
    private int _version;
    private int _port;

    public async Task Run(CancellationToken ct)
    {
        using var listener = Listen();
        _port = ((IPEndPoint)listener.LocalEndpoint).Port;
        Changes.Changed += Renew;
        try
        {
            var address = new Uri($"http://127.0.0.1:{_port.ToString(CultureInfo.InvariantCulture)}/");
            if (options.Started is { } started) started(address);
            else Console.WriteLine($"Preview: {address}");
            if (options.OpenBrowser) _ = Open(address, ct);
            while (true)
            {
                await _connections.WaitAsync(ct).ConfigureAwait(false);
                TcpClient client;
                try
                {
                    client = await listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
                }
                catch (SocketException) // one that was gone before it was there
                {
                    _connections.Release();
                    continue;
                }
                _ = Task.Run(() => Serve(client, ct), CancellationToken.None);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        finally
        {
            Changes.Changed -= Renew;
        }
    }

    private TcpListener Listen()
    {
        for (var port = options.Port ?? FirstPort; ; port++)
        {
            var listener = new TcpListener(IPAddress.Loopback, port);
            try
            {
                listener.Start();
                return listener;
            }
            catch (SocketException) when (options.Port is null && port < FirstPort + Ports)
            {
                listener.Dispose();
            }
            catch
            {
                listener.Dispose();
                throw;
            }
        }
    }

    /// <summary>Opens the browser, unless a page from before the program was started anew comes back by itself.</summary>
    private async Task Open(Uri address, CancellationToken ct)
    {
        try
        {
            if (int.TryParse(Environment.GetEnvironmentVariable("DOTNET_WATCH_ITERATION"), CultureInfo.InvariantCulture, out var time) && time > 1 &&
                await Task.WhenAny(_visited.Task, Task.Delay(TimeSpan.FromSeconds(3), ct)).ConfigureAwait(false) == _visited.Task) return;
            ct.ThrowIfCancellationRequested();
            Process.Start(new ProcessStartInfo(address.AbsoluteUri) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception problem) when (problem is OperationCanceledException or System.ComponentModel.Win32Exception or InvalidOperationException or PlatformNotSupportedException) { } // the address was told, so it can be opened by hand
    }

    // What is shown

    /// <summary>Lets go of what was made with the code from before, and tells every page.</summary>
    private void Renew()
    {
        TaskCompletionSource told;
        lock (_gate)
        {
            _view = null;
            _version++;
            (told, _changed) = (_changed, new(TaskCreationOptions.RunContinuationsAsynchronously));
        }
        told.TrySetResult();
    }

    /// <summary>What there is to see now. Made when somebody asks, and by one at a time.</summary>
    private T Look<T>(Func<View, T> see)
    {
        lock (_gate) return see(_view ??= View.Of(make, options.Pdf, Version));
    }

    private string Version => $"{_run}-{_version.ToString(CultureInfo.InvariantCulture)}";

    // Answers

    private async Task Serve(TcpClient client, CancellationToken ct)
    {
        try
        {
            using (client)
            {
                client.NoDelay = true;
                var stream = client.GetStream();
                await using (stream.ConfigureAwait(false))
                {
                    using var patience = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    patience.CancelAfter(Patience);
                    if (await Read(stream, patience.Token).ConfigureAwait(false) is not { } request) return;
                    if (Refuse(request) is { } refusal) await Send(stream, refusal, "text/plain; charset=utf-8", Encoding.UTF8.GetBytes(refusal), "", request.IsHead, patience.Token).ConfigureAwait(false);
                    else if (request.Path == "/events") await Tell(stream, ct).ConfigureAwait(false);
                    else
                    {
                        var (status, type, body, policy) = Answer(request, ct);
                        using var sending = CancellationTokenSource.CreateLinkedTokenSource(ct); // a long document may have taken all the patience there was
                        sending.CancelAfter(Patience + Patience);
                        await Send(stream, status, type, body, policy, request.IsHead, sending.Token).ConfigureAwait(false);
                    }
                }
            }
        }
        catch (Exception problem) when (problem is IOException or SocketException or OperationCanceledException or ObjectDisposedException) { } // the browser went away
        finally
        {
            _connections.Release();
        }
    }

    private sealed record Request(string Method, string Path, string Query, IReadOnlyList<string> Hosts)
    {
        public bool IsHead => Method == "HEAD";
    }

    private static async Task<Request?> Read(NetworkStream stream, CancellationToken ct)
    {
        var bytes = new byte[MostRequest];
        for (var length = 0; length < bytes.Length;)
        {
            var read = await stream.ReadAsync(bytes.AsMemory(length), ct).ConfigureAwait(false);
            if (read == 0) return null;
            length += read;
            var end = bytes.AsSpan(0, length).IndexOf("\r\n\r\n"u8);
            if (end < 0) continue;
            var lines = Encoding.Latin1.GetString(bytes, 0, end).Split("\r\n");
            if (lines[0].Split(' ') is not [var method, var target, "HTTP/1.1" or "HTTP/1.0"]) return null;
            var question = target.IndexOf('?');
            return new(method, question < 0 ? target : target[..question], question < 0 ? "" : target[(question + 1)..],
                [.. lines.Skip(1).Where(line => line.StartsWith("Host:", StringComparison.OrdinalIgnoreCase)).Select(line => line[5..].Trim())]);
        }
        return null;
    }

    /// <summary>
    /// A web page from elsewhere may have its own name lead to this computer and then read what is here, as its own. The browser still says the name, and that is
    /// how such a request is known.
    /// </summary>
    private string? Refuse(Request request)
    {
        if (request.Hosts is not [var host] || !IsOurs(host)) return "403 Forbidden";
        return request.Method is "GET" or "HEAD" ? null : "405 Method Not Allowed";

        bool IsOurs(string host)
        {
            foreach (var name in (ReadOnlySpan<string>)["127.0.0.1", "localhost"])
                if (host.Equals($"{name}:{_port.ToString(CultureInfo.InvariantCulture)}", StringComparison.OrdinalIgnoreCase) || _port == 80 && host.Equals(name, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }
    }

    private (string Status, string Type, byte[] Body, string Policy) Answer(Request request, CancellationToken ct)
    {
        const string Fine = "200 OK", Picture = "default-src 'none'; img-src data:";
        var blocks = request.Query.Split('&').Contains("blocks=1");
        switch (request.Path)
        {
            case "/":
                var once = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16)); // only the script that came with the page may run
                return (Fine, "text/html; charset=utf-8", Encoding.UTF8.GetBytes(Html.Replace("{once}", once)),
                    $"default-src 'none'; script-src 'nonce-{once}'; style-src 'nonce-{once}'; img-src data:; connect-src 'self'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'");
            case "/state":
                return (Fine, "application/json", Look(view => view.Describe(blocks)), "default-src 'none'");
            case "/document.pdf":
                return Look(view => view.Pdf(ct)) is { } pdf ? (Fine, "application/pdf", pdf, "") : Missing();
            case var path when path.StartsWith("/pages/", StringComparison.Ordinal) && path.EndsWith(".svg", StringComparison.Ordinal) && int.TryParse(path.AsSpan(7, path.Length - 11), NumberStyles.None, CultureInfo.InvariantCulture, out var page):
                return Look(view => view.Page(page, blocks, ct)) is { } picture ? (Fine, "image/svg+xml", picture, Picture) : Missing();
            default:
                return Missing();
        }

        static (string, string, byte[], string) Missing() => ("404 Not Found", "text/plain; charset=utf-8", "There is no such page."u8.ToArray(), "default-src 'none'");
    }

    private static string Html => field ??= ReadHtml();

    private static string ReadHtml()
    {
        using var reader = new StreamReader(typeof(Server).Assembly.GetManifestResourceStream("Preview.html")!);
        return reader.ReadToEnd();
    }

    private static async Task Send(NetworkStream stream, string status, string type, byte[] body, string policy, bool onlyHead, CancellationToken ct)
    {
        var length = body.Length.ToString(CultureInfo.InvariantCulture);
        await stream.WriteAsync(Encoding.ASCII.GetBytes(Head(status, type, policy) + $"Content-Length: {length}\r\nConnection: close\r\n\r\n"), ct).ConfigureAwait(false);
        if (!onlyHead) await stream.WriteAsync(body, ct).ConfigureAwait(false);
    }

    private static string Head(string status, string type, string policy) =>
        $"HTTP/1.1 {status}\r\nContent-Type: {type}\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\nReferrer-Policy: no-referrer\r\nCross-Origin-Resource-Policy: same-origin\r\n" +
        (policy.Length > 0 ? $"Content-Security-Policy: {policy}\r\n" : "");

    /// <summary>Says which version there is, and again with every new one (Server-Sent Events).</summary>
    private async Task Tell(NetworkStream stream, CancellationToken ct)
    {
        await stream.WriteAsync(Encoding.ASCII.GetBytes(Head("200 OK", "text/event-stream", "") + "Connection: close\r\n\r\nretry: 400\n\n"), ct).ConfigureAwait(false);
        _visited.TrySetResult();
        while (true)
        {
            Task changed;
            string version;
            lock (_gate) (changed, version) = (_changed.Task, Version);
            await stream.WriteAsync(Encoding.ASCII.GetBytes($"data: {version}\n\n"), ct).ConfigureAwait(false);
            while (await Task.WhenAny(changed, Task.Delay(Beat, ct)).ConfigureAwait(false) != changed)
            {
                ct.ThrowIfCancellationRequested();
                await stream.WriteAsync(":\n\n"u8.ToArray(), ct).ConfigureAwait(false); // fails when nobody listens any more
            }
        }
    }
}
