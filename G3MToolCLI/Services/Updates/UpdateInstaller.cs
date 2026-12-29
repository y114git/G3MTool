using System.Diagnostics;
using System.IO.Compression;

namespace G3MToolCLI.Services.Updates;

internal static class UpdateInstaller
{
    private static string Target()
    {
        var self = Environment.ProcessPath ?? throw new InvalidOperationException("The running program has no path.");
        if (Path.GetFileNameWithoutExtension(self).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("A program running through dotnet cannot replace itself.");
        if (self.Contains("/AppTranslocation/", StringComparison.Ordinal))
            throw new UpdateException(UpdateError.Translocated, "Move the app to Applications before updating. macOS opened a read-only copy.");
        const string Suffix = "/Contents/MacOS/G3MToolGUI";
        return self.EndsWith(".app" + Suffix, StringComparison.Ordinal) ? self[..^Suffix.Length] : self;
    }

    public static void CleanUp()
    {
        if (!OperatingSystem.IsWindows()) return;
        try
        {
            var target = Target();
            var folder = Path.GetDirectoryName(target) ?? throw new InvalidOperationException("The program has no folder.");
            foreach (var file in Directory.EnumerateFiles(folder, Path.GetFileName(target) + ".old-*"))
                if (Guid.TryParseExact(file[(target.Length + 5)..], "N", out _)) File.Delete(file);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or UpdateException)
        {
            // Another window can still hold the previous executable open.
        }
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

    public static async Task InstallAsync(HttpClient http, UpdateOffer offer, bool gui, CancellationToken cancellationToken = default)
    {
        var target = Target();
        var folder = Path.GetDirectoryName(target) ?? throw new InvalidOperationException("The program has no folder.");
        EnsureWritable(folder);
        var work = Path.Combine(folder, gui ? ".g3mtoolgui-update" : ".g3mtool-update");
        var zip = await UpdateDownloader.DownloadAsync(http, offer, work, cancellationToken);
        var staging = Directory.CreateDirectory(Path.Combine(work, Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            var bundle = Directory.Exists(target);
            var name = gui ? "G3MToolGUI" : "G3MTool";
            if (OperatingSystem.IsWindows()) name += ".exe";
            var staged = Path.Combine(staging, bundle ? "G3MToolGUI.app" : name);
            var executable = bundle ? Path.Combine(staged, "Contents", "MacOS", name) : staged;
            await using (var archive = await ZipFile.OpenReadAsync(zip, cancellationToken))
            {
                if (bundle) await archive.ExtractToDirectoryAsync(staging, cancellationToken);
                else if (archive.GetEntry(name) is { } entry) await entry.ExtractToFileAsync(staged, cancellationToken);
            }
            if (!File.Exists(executable)) throw new UpdateException(UpdateError.BadArchive, "The update is missing the program.");
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(executable, File.GetUnixFileMode(executable) | UnixFileMode.UserExecute);
            cancellationToken.ThrowIfCancellationRequested();
            Replace(target, staged, gui ? Restart : null);
        }
        finally
        {
            try
            {
                Directory.Delete(staging, true);
                File.Delete(zip);
                Directory.Delete(work);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Another download may still be using the folder.
            }
        }
    }

    private static void Restart(string target)
    {
        var start = Directory.Exists(target) ? new ProcessStartInfo("/usr/bin/open", ["-n", target]) : new ProcessStartInfo(target);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Could not restart G3MTool.");
    }

    internal static void Replace(string target, string staged, Action<string>? restart)
    {
        var backup = target + ".old-" + Guid.NewGuid().ToString("N");
        var bundle = Directory.Exists(target);
        void Move(string from, string to)
        {
            if (bundle) Directory.Move(from, to);
            else File.Move(from, to);
        }

        Move(target, backup);
        try
        {
            Move(staged, target);
            restart?.Invoke(target);
        }
        catch
        {
            if (File.Exists(target) || Directory.Exists(target)) Move(target, staged);
            Move(backup, target);
            throw;
        }
        try
        {
            if (bundle) Directory.Delete(backup, true);
            else File.Delete(backup);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Windows keeps the renamed file locked until this process exits.
        }
    }
}
