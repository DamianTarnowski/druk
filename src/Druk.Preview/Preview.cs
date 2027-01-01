using System.Reflection.Metadata;
using Druk.Live;

[assembly: MetadataUpdateHandler(typeof(Changes))]

namespace Druk;

/// <summary>
/// Shows a document in the browser while you write its template. Under <c>dotnet watch</c> the pages follow every change of the code and stay where you were. A tool for
/// the desk and not for a server: it answers this computer alone, and shows whoever sits at it what went wrong, with the names of your files.
/// </summary>
public static class Preview
{
    /// <summary>
    /// Shows the document in the browser until the program ends or is told to stop. It is made anew after every change of the code; when it is refused or its template throws
    /// an exception, the page says why.
    /// </summary>
    /// <param name="make">Makes the document. Called anew each time, so read files and data inside it.</param>
    /// <param name="options">Where to show it and how.</param>
    /// <param name="ct">Ends the preview, and with it the task, without an exception.</param>
    /// <exception cref="System.Net.Sockets.SocketException">Another program has the <see cref="PreviewOptions.Port"/>.</exception>
    public static Task ShowAsync(Func<Document> make, PreviewOptions? options = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(make);
        return new Server(make, options ?? new()).Run(ct);
    }
}

/// <summary>How to show a preview.</summary>
public sealed record PreviewOptions
{
    /// <summary>
    /// The port on this computer, or 0 for any that is free. Unless set it is 5350, or one of the next twenty when that is taken. It has to stay the same for an open page to
    /// find the program again after it was started anew.
    /// </summary>
    public int? Port { get; init; }

    /// <summary>Whether to open the browser. When <c>dotnet watch</c> has started the program anew and the page is still open, it is not opened again.</summary>
    public bool OpenBrowser { get; init; } = true;

    /// <summary>What the document will be printed with, so that the preview refuses what that would.</summary>
    public PdfOptions Pdf { get; init; } = new();

    /// <summary>Told the address once the preview is there. Unless set, it is written to the console.</summary>
    public Action<Uri>? Started { get; init; }
}
