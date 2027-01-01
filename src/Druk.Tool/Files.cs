namespace Druk.Tool;

/// <summary>What came of a command: whether it was done, and what to say about it.</summary>
/// <param name="Done">Whether it was.</param>
/// <param name="Text">What to say.</param>
internal readonly record struct Outcome(bool Done, string Text)
{
    /// <summary>PNG files to look at, if any were asked for.</summary>
    public IReadOnlyList<byte[]> Pictures { get => field ?? []; init; }
}

/// <summary>The only way to the disk. For a language model everything outside one folder is as if it were not there.</summary>
/// <param name="folder">Where names without a folder belong.</param>
/// <param name="confined">Whether nothing outside may be read or written.</param>
internal sealed class Files(string folder, bool confined)
{
    private const int Most = 64 * 1024 * 1024;

    private readonly string _folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));

    /// <summary>The same rules for names that belong to another folder, as pictures belong to that of their text.</summary>
    public Files Beside(string file) => Place(file, out _) is { } place && Path.GetDirectoryName(place) is { } other ? new(other, confined) { Root = Root } : this;

    private string Root { get => field ?? _folder; init; }

    public byte[]? Read(string name, out string problem)
    {
        if (Place(name, out problem) is not { } place) return null;
        try
        {
            var file = new FileInfo(place);
            if (!file.Exists) problem = $"There is no file '{name}'.";
            else if (file.Length == 0) problem = $"The file '{name}' is empty."; // or it is a pipe, and reading it would never end
            else if (file.Length > Most) problem = $"The file '{name}' is larger than 64 MB.";
            else
            {
                using var stream = new FileStream(place, FileMode.Open, FileAccess.Read, FileShare.Read);
                var bytes = new byte[Math.Min(stream.Length, Most)];
                stream.ReadExactly(bytes);
                return bytes;
            }
        }
        catch (Exception failed) when (failed is IOException or UnauthorizedAccessException)
        {
            problem = $"The file '{name}' cannot be read: {Plain(failed)}";
        }
        return null;
    }

    /// <summary>Why a file of this name cannot be written, or null when it can. Asked before the work is done.</summary>
    public string? Refuses(string name, bool replace) =>
        Place(name, out var problem) is not { } place ? problem : Directory.Exists(place) ? $"'{name}' is a folder." : !replace && File.Exists(place) ? There(name) : null;

    /// <summary>Writes a file, or says why not. It is there whole or not at all, and one that other names lead to is left alone under those.</summary>
    public string? Write(string name, byte[] bytes, bool replace)
    {
        if (Place(name, out var problem) is not { } place) return problem;
        string? made = null;
        try
        {
            var above = Path.GetDirectoryName(place) ?? _folder;
            Directory.CreateDirectory(above);
            var part = Path.Combine(above, $".{Path.GetRandomFileName()}.part");
            using (var file = new FileStream(part, FileMode.CreateNew, FileAccess.Write))
            {
                made = part;
                file.Write(bytes);
            }
            File.Move(part, place, replace);
            made = null;
            return null;
        }
        catch (Exception failed) when (failed is IOException or UnauthorizedAccessException)
        {
            return !replace && File.Exists(place) ? There(name) : $"The file '{name}' cannot be written: {Plain(failed)}";
        }
        finally
        {
            if (made is not null)
                try
                {
                    File.Delete(made);
                }
                catch (Exception failed) when (failed is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>The same for all names of one file.</summary>
    public string Key(string name) => Place(name, out _) ?? name;

    /// <summary>Whether two names mean one file. Where large and small letters are mostly the same, they are here as well.</summary>
    public bool AreOne(string name, string other) => string.Equals(Key(name), Key(other), OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    /// <summary>The files that are there, with their sizes, by names that can be used here. Links and hidden files are passed over.</summary>
    public Outcome List(string? under)
    {
        const int MostFiles = 500;
        var start = _folder;
        if (under is not null)
        {
            if (IsFolder(under)) { }
            else if (Place(under, out var problem) is { } place) start = place;
            else return new(false, problem);
        }
        if (!Directory.Exists(start)) return new(false, $"There is no folder '{under}'.");
        try
        {
            var options = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 8, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.Hidden | FileAttributes.System };
            var found = new DirectoryInfo(start).EnumerateFiles("*", options).Take(MostFiles + 1).Select(file => (Name: Path.GetRelativePath(_folder, file.FullName).Replace('\\', '/'), file.Length)).OrderBy(file => file.Name, StringComparer.Ordinal).ToList();
            if (found.Count == 0) return new(true, "There are no files yet.");
            var said = string.Join('\n', found.Take(MostFiles).Select(file => FormattableString.Invariant($"{file.Name} ({file.Length:N0} bytes)")));
            return new(true, found.Count > MostFiles ? said + "\nand more; ask for a folder by its name" : said);
        }
        catch (Exception failed) when (failed is IOException or UnauthorizedAccessException)
        {
            return new(false, $"The folder cannot be read: {Plain(failed)}");
        }
    }

    /// <summary>Whether a name is that of the folder itself, in whichever way it is said.</summary>
    private bool IsFolder(string name)
    {
        try { return Path.TrimEndingDirectorySeparator(Path.GetFullPath(name, _folder)).Equals(_folder, OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal); }
        catch (Exception failed) when (failed is ArgumentException or IOException or NotSupportedException) { return false; }
    }

    /// <summary>What the system says of a failure, for a model without the name of the folder: that often has the name of a person in it.</summary>
    private string Plain(Exception failed) => confined ? failed.Message.Replace(Root + Path.DirectorySeparatorChar, "", StringComparison.OrdinalIgnoreCase).Replace(Root, "the folder", StringComparison.OrdinalIgnoreCase) : failed.Message;

    private static string There(string name) => $"There is already a file '{name}'. Choose another name, or say that it may be replaced.";

    /// <summary>The full name of a file, or null when it is out of bounds.</summary>
    private string? Place(string name, out string problem)
    {
        problem = "";
        try
        {
            var place = Path.GetFullPath(name, _folder);
            if (!confined) return place;
            var root = Path.EndsInDirectorySeparator(Root) ? Root : Root + Path.DirectorySeparatorChar;
            // Where large and small letters are mostly the same, the folder may be spelt otherwise. Its own spelling is used, so this can lead nowhere else.
            var ignoring = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            if (!place.StartsWith(root, ignoring) || OperatingSystem.IsWindows() && place.AsSpan(root.Length).Contains(':')) // the second is a stream beside a file
            {
                problem = $"'{name}' is outside the folder that may be used. Names are as list_files says them.";
                return null;
            }
            place = root + place[root.Length..];
            // A link inside the folder may lead out of it, also to where there is nothing yet.
            for (var part = place; part.Length > root.Length; part = Path.GetDirectoryName(part)!)
                if (new FileInfo(part) is var file && (file.LinkTarget is not null || (file.Exists || Directory.Exists(part)) && (File.GetAttributes(part) & FileAttributes.ReparsePoint) != 0))
                {
                    problem = $"'{name}' goes through a link, and only files that are in the folder themselves can be used.";
                    return null;
                }
            return place;
        }
        catch (Exception failed) when (failed is ArgumentException or IOException or NotSupportedException or UnauthorizedAccessException)
        {
            problem = $"'{name}' is not the name of a file.";
            return null;
        }
    }
}
