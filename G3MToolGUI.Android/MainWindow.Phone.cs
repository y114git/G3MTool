using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using G3MLib.Modding.Logging;
using G3MLib.Packages;

namespace G3MToolGUI;

// The window on a phone or tablet: larger targets for fingers, one column on a narrow screen, and file access.
public sealed partial class MainWindow
{
    private static readonly string PickedFiles = Path.Combine(Path.GetTempPath(), "picked");

    partial void PreparePhone()
    {
        PhoneLayout();
        try
        {
            Directory.Delete(PickedFiles, recursive: true); // copies of earlier runs
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // none, or the system cleans its cache itself
        }

        CancelButton.PropertyChanged += (_, e) =>
        {
            if (e.Property != IsVisibleProperty) return;
            AndroidDevice.KeepScreenOn(CancelButton.IsVisible);
            Dispatcher.UIThread.Post(() => ActivityCard.BringIntoView(), DispatcherPriority.Loaded);
        };
        Loaded += (_, _) => Observe(AskFileAccessAsync());
    }

    // A file moved into place is not in the system's file pickers until it is reported.
    static partial void IndexOutputs(IReadOnlyList<string> outputs) =>
        AndroidDevice.Index([.. outputs.Select(output => ArchivePaths.OuterArchive(output, output: true) ?? output)]);

    // Files are used where they are, so the app asks at start until it has the access.
    private async Task AskFileAccessAsync()
    {
        if (AndroidDevice.HasFileAccess) return;
        var answer = await ShowScriptInputAsync("File access", "G3MTool reads and writes data files and patches in their own folders. Allow access to all files on the next page?", "", false, true);
        if (answer is not null) AndroidDevice.RequestFileAccess();
    }

    /// <summary>The path of a picked file. A file without one (a cloud drive) is copied to the app's cache.</summary>
    private static async Task<string?> OpenedPathAsync(IStorageFile file)
    {
        if (AndroidDevice.LocalPath(file.Path) is { } path) return path;
        var folder = Directory.CreateDirectory(Path.Combine(PickedFiles, Guid.NewGuid().ToString("N")[..8])).FullName;
        var copy = Path.Combine(folder, string.Concat(file.Name.Split(Path.GetInvalidFileNameChars())));
        await using var from = await file.OpenReadAsync();
        await using var to = File.Create(copy);
        await from.CopyToAsync(to);
        return copy;
    }

    private string? SavedPath(IStorageFile? file)
    {
        if (file is null || PickedPath(file) is not { } path) return null;
        // Android makes the file at once, and xdelta never writes over an existing one
        if (new FileInfo(path) is { Exists: true, Length: 0 }) File.Delete(path);
        return path;
    }

    private string? PickedFolder(IStorageFolder folder) => PickedPath(folder);

    private string? PickedPath(IStorageItem item)
    {
        if (AndroidDevice.LocalPath(item.Path) is { } path) return path;
        AddLog(new ModdingLogMessage { Level = ModdingLogLevel.Error, Message = "This place gives no file path. Choose a folder of the device." });
        return null;
    }
}
