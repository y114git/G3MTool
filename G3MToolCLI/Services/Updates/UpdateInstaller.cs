using System.Diagnostics;
using System.IO.Compression;

namespace G3MToolCLI.Services.Updates;

/// <summary>
/// Replaces the program, and nothing else beside it, with the one of a verified zip: staged in a folder of its own run, swapped in by one
/// operation, started and watched, and the old one put back when the new one fails at once.
/// Names beside the program: .g3mtool-update/ (download and staging), &lt;program&gt;.old-&lt;id&gt; (the old program until the new one proved itself),
/// &lt;program&gt;.done-&lt;id&gt; (an old program that only waits to be deleted), &lt;program&gt;.update-lock.
/// </summary>
internal static class UpdateInstaller
{
    /// <summary>How long the new program must keep running before the old one is deleted.</summary>
    private static readonly TimeSpan Watch = TimeSpan.FromSeconds(5);

    // Read when the program starts to look for updates: when it differs later, another process installed something in between.
    private static (long, DateTime) _installed;

    private static string Running()
    {
        var self = Environment.ProcessPath ?? throw new InvalidOperationException("The running program has no path.");
        if (Path.GetFileNameWithoutExtension(self).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("A program running through dotnet cannot replace itself.");
        if (self.Contains("/AppTranslocation/", StringComparison.Ordinal))
            throw new UpdateException(UpdateError.Translocated, "Move the app to Applications before updating. macOS opened a read-only copy.");
        return Target(self);
    }

    /// <summary>The program file at the path it really runs from, or the whole app bundle on macOS.</summary>
    internal static string Target(string processPath)
    {
        var exeFolder = Path.GetDirectoryName(processPath);
        var contents = Path.GetDirectoryName(exeFolder);
        var bundle = Path.GetDirectoryName(contents);
        return Path.GetFileName(exeFolder) == "MacOS" && Path.GetFileName(contents) == "Contents" && bundle is not null && Path.GetFileName(bundle).Contains(".app", StringComparison.Ordinal) ? bundle : processPath;
    }

    /// <summary>The file that starts the program: the target itself, or the executable inside the bundle.</summary>
    internal static string Executable(string target) => Directory.Exists(target) ? Path.Combine(target, "Contents", "MacOS", "G3MToolGUI") : target;

    /// <summary>Tells one installed program from another: size and time of its executable.</summary>
    internal static (long Length, DateTime Written) Stamp(string target)
    {
        var file = new FileInfo(Executable(target));
        return file.Exists ? (file.Length, file.LastWriteTimeUtc) : default;
    }

    public static void CleanUp()
    {
        try
        {
            var target = Running();
            _installed = Stamp(target);
            CleanUp(target);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or UpdateException)
        {
            // Not a program that updates itself, or an installation is running.
        }
    }

    /// <summary>Deletes old programs that are only waiting for it. An old program that was never proven replaced stays.</summary>
    internal static void CleanUp(string target)
    {
        if (Path.GetDirectoryName(target) is not { Length: > 0 } folder) return;
        // Most starts have nothing to clean, and then no lock file appears beside the program.
        var done = Directory.GetFileSystemEntries(folder, Path.GetFileName(target) + ".done-*");
        if (done.Length == 0) return;
        using var held = Lock(target);
        foreach (var old in done) TryDelete(old);
    }

    public static void EnsureWritable(string folder)
    {
        var probe = Path.Combine(folder, $".write-test-{Guid.NewGuid():N}");
        try
        {
            File.WriteAllBytes(probe, []);
            File.Delete(probe);
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException)
        {
            throw new UpdateException(UpdateError.NotWritable, $"Cannot write to {folder}. Move the program to a writable folder.");
        }
    }

    /// <summary>Downloads and installs the offer. swapping runs right before the program is replaced and the new one is watched.</summary>
    public static async Task InstallAsync(HttpClient http, UpdateOffer offer, bool gui, Action? swapping = null, CancellationToken cancellationToken = default)
    {
        var target = Running();
        var folder = Path.GetDirectoryName(target) ?? throw new InvalidOperationException("The program has no folder.");
        EnsureWritable(folder);
        var work = Path.Combine(folder, gui ? ".g3mtoolgui-update" : ".g3mtool-update");
        var zip = await UpdateDownloader.DownloadAsync(http, offer, work, cancellationToken);
        var staging = Path.Combine(work, Guid.NewGuid().ToString("N"));
        try
        {
            var staged = await StageAsync(zip, target, gui, staging, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            swapping?.Invoke();
            await Task.Run(() => Install(staged, target, _installed, gui ? Start : StartForVersion, Watch), CancellationToken.None);
        }
        finally
        {
            try
            {
                if (Directory.Exists(staging)) Directory.Delete(staging, true);
                File.Delete(zip);
                Directory.Delete(work);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Another download may still be using the folder.
            }
        }
    }

    /// <summary>Extracts the program of the zip into staging and returns its path. Other files of the zip are left out.</summary>
    internal static async Task<string> StageAsync(string zipPath, string target, bool gui, string staging, CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(staging);
        var bundle = Directory.Exists(target);
        var name = gui ? "G3MToolGUI" : "G3MTool";
        if (OperatingSystem.IsWindows()) name += ".exe";
        var staged = Path.Combine(staging, bundle ? "G3MToolGUI.app" : name);
        try
        {
            await using (var archive = await ZipFile.OpenReadAsync(zipPath, cancellationToken))
            {
                if (bundle) await archive.ExtractToDirectoryAsync(staging, cancellationToken);
                else if (archive.GetEntry(name) is { } entry) await entry.ExtractToFileAsync(staged, cancellationToken);
            }
            var executable = Executable(staged);
            if (!File.Exists(executable)) throw new InvalidDataException("The program is missing.");
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(executable, File.GetUnixFileMode(executable) | UnixFileMode.UserExecute);
            return staged;
        }
        catch (Exception e) when (e is InvalidDataException or IOException)
        {
            throw new UpdateException(UpdateError.BadArchive, "The update file could not be unpacked.", zipPath);
        }
    }

    /// <summary>
    /// Swaps the staged program in, starts it and watches it. The old program is deleted only after the new one kept running for the
    /// watch time or ended without an error; otherwise it is put back and StartFailed is thrown, or BackupKept naming the old program
    /// when it could not be put back. Changed when the installed program is no longer the one this process saw.
    /// </summary>
    internal static void Install(string staged, string target, (long, DateTime) installed, Func<string, Process> start, TimeSpan watch)
    {
        using var held = Lock(target);
        if (Stamp(target) != installed) throw new UpdateException(UpdateError.Changed, "G3MTool changed since it started. Restart it and check again.", target);
        var id = Guid.NewGuid().ToString("N");
        var backup = target + ".old-" + id;
        Swap(staged, target, backup);
        try
        {
            using var process = start(target);
            if (process.WaitForExit(watch) && process.ExitCode != 0) throw new InvalidOperationException($"The new version ended with code {process.ExitCode}.");
        }
        catch (Exception failure)
        {
            PutBack(backup, target, staged);
            throw new UpdateException(UpdateError.StartFailed, $"The new version did not start, so the previous one was restored. {failure.Message}", target);
        }

        try { Delete(backup); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Windows cannot delete the program this process runs from, but it can rename it for the next start to delete.
            try { File.Move(backup, target + ".done-" + id); }
            catch (Exception locked) when (locked is IOException or UnauthorizedAccessException) { } // held by someone else: the old program stays as it is
        }
    }

    private static Process Start(string target) =>
        Process.Start(new ProcessStartInfo(Executable(target)) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(target) }) ?? throw new InvalidOperationException("Could not start G3MTool.");

    // The command line has nothing to restart: the new one proves itself by printing its version.
    private static Process StartForVersion(string target) =>
        Process.Start(new ProcessStartInfo(target, ["--version"]) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true }) ?? throw new InvalidOperationException("Could not start G3MTool.");

    // A file is replaced by one operation, so the program is never missing from its path.
    // shortcut: a macOS bundle takes two renames and is missing between them, renamex_np(RENAME_SWAP) would close that gap.
    private static void Swap(string staged, string target, string backup)
    {
        if (Directory.Exists(target))
        {
            Directory.Move(target, backup);
            try { Directory.Move(staged, target); }
            catch
            {
                PutBack(backup, target);
                throw;
            }
        }
        else if (OperatingSystem.IsWindows())
        {
            try { File.Replace(staged, target, backup); }
            catch when (!File.Exists(target) && File.Exists(backup))
            {
                PutBack(backup, target); // Windows can fail between its two renames
                throw;
            }
        }
        else
        {
            try
            {
                File.Copy(target, backup);
                File.Move(staged, target, true);
            }
            catch
            {
                File.Delete(backup); // the program was not touched, and a partial copy is no backup
                throw;
            }
        }
    }

    // aside takes the new bundle out of the way; a file is simply renamed over.
    private static void PutBack(string backup, string target, string? aside = null)
    {
        try
        {
            if (!Directory.Exists(backup)) File.Move(backup, target, true);
            else
            {
                if (aside is not null) Directory.Move(target, aside);
                Directory.Move(backup, target);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new UpdateException(UpdateError.BackupKept, $"The update failed and the old version could not be put back. It is here: {backup}", backup);
        }
    }

    private static FileStream Lock(string target) => new(target + ".update-lock", FileMode.OpenOrCreate, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);

    // Another window may still run from an old program; a later start gets it.
    private static void TryDelete(string path)
    {
        try { Delete(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private static void Delete(string path)
    {
        if (Directory.Exists(path)) Directory.Delete(path, true);
        else File.Delete(path);
    }
}
