using System.Globalization;
using System.Text.Json;
using G3MLib.Packages;

namespace G3MToolCLI.Services.Application;

/// <summary>
/// The archive and APK paths of one operation: picks which argument is opened how, and shows the path the user typed,
/// with its password masked, instead of the temporary one. Shared by the CLI and the GUI project (linked).
/// </summary>
internal sealed class ToolPaths : IDisposable
{
    private readonly ArchivePaths archives;
    private readonly HashSet<string> _stagedFolders = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<(string Temporary, string Shown)> _shown = [];

    public ToolPaths(Func<string, string?> password, Func<ToolPaths, string> signingKey,
        Func<IReadOnlyList<string>, string>? choose, CancellationToken cancellationToken) =>
        archives = new(cancellationToken) { Password = password, SigningKey = () => signingKey(this), Choose = choose };

    public const string LocalKeyWarning = "The APK is signed with a local key. Uninstall an installed app with another signature before installing it.";

    /// <summary>The key made once for this user, kept with the program's data.</summary>
    public static string LocalSigningKey() => ApkPackage.SigningPem(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create), "G3MTool", "apk-signing.pem"));

    /// <summary>A data file: an archive or APK named alone stands for the data file inside.</summary>
    public string Data(string path) => Resolve(path, () => archives.Input(path));

    /// <summary>A patch or other input: a patch .zip stays a file, also inside another archive; any other archive stands for its data file.</summary>
    public string Patch(string path)
    {
        if (ArchivePaths.IsG3MPatchZip(path)) return path;
        var file = Raw(path);
        if (file == path && !File.Exists(path)) return path;
        return ArchivePaths.IsArchive(file) && !ArchivePaths.IsG3MPatchZip(file) && HoldsData(file) ? Data(file) : file;
    }

    /// <summary>Any file: an archive that is named stays that file.</summary>
    public string Raw(string path) => File.Exists(path) ? path : Resolve(path, () => archives.Input(path, asFile: true));

    public string Folder(string path) => Resolve(path, () => archives.Input(path, directory: true));

    public string DataOutput(string path) => Resolve(path, () => archives.Output(path));

    /// <summary>A patch or report to write: a name that ends like an archive is that file itself.</summary>
    public string FileOutput(string path) => Resolve(path, () => archives.Output(path, asFile: true));

    public string FolderOutput(string path)
    {
        var folder = Resolve(path, () => archives.Output(path, directory: true));
        if (folder != path) _stagedFolders.Add(Path.TrimEndingDirectorySeparator(folder));
        return folder;
    }

    /// <summary>
    /// For a result that would go next to <paramref name="input"/>: the file <paramref name="name"/> beside its archive,
    /// as the folder of an extracted file is temporary. Null for a plain path.
    /// </summary>
    public static string? BesideArchive(string input, string name)
    {
        if (ArchivePaths.OuterArchive(input) is not { } archive) return null;
        var folder = Path.GetDirectoryName(Path.GetFullPath(archive));
        // Nothing is left of the path when its drive went away meanwhile.
        return Path.Combine(folder ?? throw new DirectoryNotFoundException($"The folder of {ArchivePaths.Mask(input)} is gone."), name);
    }

    public static string? MergeBesideArchive(string original) =>
        BesideArchive(original, "merged_" + DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture) + ".g3mpatch");

    /// <summary>The signing key in <paramref name="keyFile"/>, which may be inside an archive. A key with a password of its own is asked for.</summary>
    public string KeyPem(string keyFile, string? password, string alias, string? entryPassword, Func<string, string?> askEntryPassword)
    {
        var file = Raw(keyFile);
        try
        {
            return ApkPackage.KeyPem(file, password, alias, entryPassword);
        }
        catch (KeyPasswordException exception) when (entryPassword is null)
        {
            if (askEntryPassword(exception.Alias) is not { } answer) throw;
            return ApkPackage.KeyPem(file, password, alias, answer);
        }
    }

    /// <summary>For a file that is used where it is named, such as a log or a cache folder: refuses a place inside an archive.</summary>
    public static void RequireDiskPath(string? path, string name)
    {
        if (string.IsNullOrEmpty(path)) return;
        if (ArchivePaths.IsArchivePath(Path.GetDirectoryName(path) ?? "", output: true)
            || ArchivePaths.IsArchivePath(path, output: true) && !ArchivePaths.IsArchive(path))
            throw new InvalidDataException($"{name} cannot be inside an archive: {ArchivePaths.Mask(path)}");
    }

    /// <summary>
    /// The arguments of xdelta with the paths into archives replaced by files: what it reads is extracted, and what it writes is put in
    /// its archive by <see cref="CommitAsync()"/>.
    /// </summary>
    public string[] XDeltaArguments(string[] args)
    {
        string[] result = [.. args];
        List<int> files = [];
        List<int> values = [];
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i] is "-s" or "-m" && i + 1 < args.Length) values.Add(++i);
            else if (args[i].Length > 2 && args[i][..2] is "-s" or "-m")
            {
                var source = args[i][(args[i][2] == '=' ? 3 : 2)..];
                if (ArchivePaths.IsArchivePath(source)) result[i] = args[i][..2] + Raw(source);
            }
            else if (!args[i].StartsWith('-')) files.Add(i);
        }

        // xdelta takes "input output": a single file is what it reads.
        var output = files.Count > 1 ? files[^1] : -1;
        foreach (var i in values.Concat(files))
            result[i] = !ArchivePaths.IsArchivePath(args[i], output: i == output) ? args[i] : i == output ? FileOutput(args[i]) : Raw(args[i]);
        return result;
    }

    public IEnumerable<string> ExistingOutputs()
    {
        foreach (var folder in _stagedFolders)
        {
            var prefix = folder + Path.DirectorySeparatorChar;
            foreach (var path in archives.ExistingOutputs())
            {
                if (!path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
                var end = path.IndexOf(Path.DirectorySeparatorChar, prefix.Length);
                yield return end < 0 ? path : path[..end];
            }
        }
    }

    public bool IsStaged(string output) =>
        Path.GetDirectoryName(output) is { } folder && _stagedFolders.Contains(folder);

    public Task CommitAsync() => archives.CommitAsync();

    public Task CommitAsync(CancellationToken cancellationToken) => archives.CommitAsync(cancellationToken);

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

    private bool HoldsData(string archive)
    {
        try
        {
            return archives.ListEntries(archive, dataFilesOnly: true).Count > 0;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return false; // a damaged patch stays the file it is, and reading it says what is wrong
        }
    }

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
            var hint = exception.Message == "Archive password required." ? " A terminal or the window asks for it; in a script write it after the archive name: archive.zip(password)/file." : "";
            throw new InvalidDataException($"{ArchivePaths.Mask(Shown(path))}: {exception.Message}{hint}", exception);
        }
        if (resolved == path) return path;
        resolved = Path.GetFullPath(resolved);
        _shown.Add((Path.TrimEndingDirectorySeparator(resolved), Path.TrimEndingDirectorySeparator(ArchivePaths.Mask(Shown(path)))));
        return resolved;
    }
}
