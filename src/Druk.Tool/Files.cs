namespace Druk.Tool;

/// <summary>What came of a command: whether it was done, and what to say about it.</summary>
internal readonly record struct Outcome(bool Done, string Text);

/// <summary>The only way to the disk. For a language model everything outside one folder is as if it were not there.</summary>
/// <param name="folder">Where names without a folder belong.</param>
/// <param name="confined">Whether nothing outside may be read or written, and nothing replaced unless asked to.</param>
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
            else if (file.Length > Most) problem = $"The file '{name}' is larger than 64 MB.";
            else return File.ReadAllBytes(place);
        }
        catch (Exception failed) when (failed is IOException or UnauthorizedAccessException)
        {
            problem = $"The file '{name}' cannot be read: {failed.Message}";
        }
        return null;
    }

    /// <summary>Writes a file, or says why not.</summary>
    public string? Write(string name, byte[] bytes, bool replace)
    {
        if (Place(name, out var problem) is not { } place) return problem;
        try
        {
            if (Path.GetDirectoryName(place) is { } above) Directory.CreateDirectory(above);
            using var file = new FileStream(place, confined && !replace ? FileMode.CreateNew : FileMode.Create, FileAccess.Write);
            file.Write(bytes);
            return null;
        }
        catch (Exception failed) when (failed is IOException or UnauthorizedAccessException)
        {
            return confined && !replace && File.Exists(place) ? $"There is already a file '{name}'. Choose another name, or say that it may be replaced." : $"The file '{name}' cannot be written: {failed.Message}";
        }
    }

    /// <summary>The full name of a file, or null when it is out of bounds.</summary>
    private string? Place(string name, out string problem)
    {
        problem = "";
        try
        {
            var place = Path.GetFullPath(name, _folder);
            if (!confined) return place;
            var root = Path.EndsInDirectorySeparator(Root) ? Root : Root + Path.DirectorySeparatorChar;
            var ignoring = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            if (!place.StartsWith(root, ignoring) || place.AsSpan(root.Length).Contains(':'))
            {
                problem = $"'{name}' is outside the folder {Root}, and only files in it can be used.";
                return null;
            }
            // A link inside the folder may lead out of it.
            for (var part = place; part.Length > root.Length; part = Path.GetDirectoryName(part)!)
                if ((File.Exists(part) || Directory.Exists(part)) && new FileInfo(part).LinkTarget is not null)
                {
                    problem = $"'{name}' goes through a link, and only files that are in the folder {Root} themselves can be used.";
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
