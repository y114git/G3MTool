using System.Globalization;
using System.Text.Json;
using G3MLib.Packages;

namespace G3MToolCLI.Services.Application;

/// <summary>
/// The archive and APK paths of one operation: picks which argument is opened how, and shows the path the user typed,
/// with its password masked, instead of the temporary one. Shared by the CLI and the GUI project (linked).
/// </summary>
internal sealed class ToolPaths(Func<string, string?> password, Func<string> signingKey,
    Func<IReadOnlyList<string>, string>? choose, CancellationToken cancellationToken) : IDisposable
{
    private readonly ArchivePaths archives = new(cancellationToken) { Password = password, SigningKey = signingKey, Choose = choose };
    private readonly List<(string Temporary, string Shown)> _shown = [];

    public const string LocalKeyWarning = "The APK is signed with a local key. Uninstall an installed app with another signature before installing it.";

    /// <summary>The key made once for this user, kept with the program's data.</summary>
    public static string LocalSigningKey() => ApkPackage.SigningPem(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create), "G3MTool", "apk-signing.pem"));

    /// <summary>A data file: an archive or APK named alone stands for the data file inside.</summary>
    public string Data(string path) => Resolve(path, () => archives.Input(path));

    /// <summary>A patch or other input: a .zip patch stays as it is.</summary>
    public string Patch(string path) => ArchivePaths.IsG3MPatchZip(path) ? path : Data(path);

    /// <summary>Any file: a file that exists as written stays as it is, even an archive.</summary>
    public string Raw(string path) => File.Exists(path) ? path : Data(path);

    public string Folder(string path) => Resolve(path, () => archives.Input(path, directory: true));

    public string DataOutput(string path) => Resolve(path, () => archives.Output(path));

    /// <summary>A patch or report to write: a name that ends like an archive is that file itself.</summary>
    public string FileOutput(string path) => ArchivePaths.IsArchive(path) ? path : DataOutput(path);

    public string FolderOutput(string path) => Resolve(path, () => archives.Output(path, directory: true));

    /// <summary>
    /// For a result that would go next to <paramref name="input"/>: the file <paramref name="name"/> beside its archive,
    /// as the folder of an extracted file is temporary. Null for a plain path.
    /// </summary>
    public static string? BesideArchive(string input, string name)
    {
        if (!ArchivePaths.IsArchivePath(input)) return null;
        var folder = Path.GetFullPath(input);
        do folder = Path.GetDirectoryName(folder);
        while (!Directory.Exists(folder));
        return Path.Combine(folder, name);
    }

    public static string? MergeBesideArchive(string original) =>
        BesideArchive(original, "merged_" + DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture) + ".g3mpatch");

    public Task CommitAsync() => archives.CommitAsync();

    public string Shown(string text)
    {
        foreach (var (temporary, shown) in _shown.OrderByDescending(pair => pair.Temporary.Length))
        {
            text = text.Replace(temporary, shown, StringComparison.Ordinal)
                .Replace(JsonEncodedText.Encode(temporary).ToString(), JsonEncodedText.Encode(shown).ToString(), StringComparison.Ordinal);
        }
        return text;
    }

    public void Dispose() => archives.Dispose();

    private string Resolve(string path, Func<string> resolve)
    {
        string resolved;
        try
        {
            resolved = resolve();
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException)
        {
            // FileInfo puts the folder in front of what was typed, so the whole text is masked.
            var hint = exception.Message == "Archive password required." ? " Write it after the archive name: archive.zip(password)/file." : "";
            throw new InvalidDataException($"{ArchivePaths.Mask(path)}: {exception.Message}{hint}", exception);
        }
        if (resolved == path) return path;
        resolved = Path.GetFullPath(resolved);
        _shown.Add((Path.TrimEndingDirectorySeparator(resolved), Path.TrimEndingDirectorySeparator(ArchivePaths.Mask(path))));
        return resolved;
    }
}
