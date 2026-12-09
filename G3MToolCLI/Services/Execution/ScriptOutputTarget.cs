namespace G3MToolCLI.Services.Execution;

/// <summary>
/// Tells a script's output path apart: a folder receives the script's exports, any other path is the data file to save.
/// This file is shared by the CLI and the GUI project (linked), so both read the output the same way.
/// </summary>
internal static class ScriptOutputTarget
{
    // A path is a folder when it exists as one, ends with a separator, or has no extension (and is not an existing file).
    public static bool IsFolder(string path) =>
        Directory.Exists(path) || path.EndsWith('/') || path.EndsWith(Path.DirectorySeparatorChar) || (!Path.HasExtension(path) && !File.Exists(path));

    /// <summary>Splits an output path into the data file to save and the folder for exports; each is null when not set.</summary>
    public static (string? SavePath, string? ExportDirectory) Resolve(string? output)
    {
        if (string.IsNullOrWhiteSpace(output)) return (null, null);
        return IsFolder(output) ? (null, Path.GetFullPath(output)) : (Path.GetFullPath(output), null);
    }
}
