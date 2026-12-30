using Android;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Provider;
using Android.Views;
using AndroidX.Core.App;
using AndroidX.Core.Content;
using Environment = Android.OS.Environment;

namespace G3MToolGUI;

/// <summary>What the window needs from Android. Files stay in their own folders: the app asks once for access to all files (it is not sold through a store, so that is allowed).</summary>
internal static class AndroidDevice
{
    private const string ExternalStorage = "com.android.externalstorage.documents";
    private const string Downloads = "com.android.providers.downloads.documents";
    private const string Media = "com.android.providers.media.documents";

    /// <summary>The activity that shows the app now; Android can make it again at any time.</summary>
    public static Activity Activity { get => field ?? throw new InvalidOperationException("No activity is shown."); set; }

    public static bool HasFileAccess => OperatingSystem.IsAndroidVersionAtLeast(30)
        ? Environment.IsExternalStorageManager
        : ContextCompat.CheckSelfPermission(Activity, Manifest.Permission.WriteExternalStorage) == Permission.Granted;

    public static bool Install(string path)
    {
        try
        {
            using var file = new Java.IO.File(path);
            using var uri = FileProvider.GetUriForFile(Activity, Activity.PackageName + ".updates", file);
            using var intent = new Intent(Intent.ActionView);
            intent.SetDataAndType(uri, "application/vnd.android.package-archive");
            intent.AddFlags(ActivityFlags.GrantReadUriPermission);
            Activity.StartActivity(intent);
            return true;
        }
        catch (Exception e) when (e is ActivityNotFoundException or Java.Lang.IllegalArgumentException or Java.Lang.SecurityException)
        {
            return false;
        }
    }

    public static void RequestFileAccess()
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(30))
        {
            ActivityCompat.RequestPermissions(Activity, [Manifest.Permission.ReadExternalStorage, Manifest.Permission.WriteExternalStorage], 1);
            return;
        }

        using var app = global::Android.Net.Uri.Parse("package:" + Activity.PackageName);
        using var page = new Intent(Settings.ActionManageAppAllFilesAccessPermission, app);
        try
        {
            Activity.StartActivity(page);
        }
        catch (ActivityNotFoundException)
        {
            // Some builds (Android Go, TV) have no page for one app, only the list of all of them.
            using var list = new Intent(Settings.ActionManageAllFilesAccessPermission);
            Activity.StartActivity(list);
        }
    }

    /// <summary>Tells the system files or folders were written by their paths, so its file pickers show them.</summary>
    public static void Index(string[] paths) => global::Android.Media.MediaScannerConnection.ScanFile(Application.Context, paths, null, null);

    /// <summary>Goes to the background as the home button does, so a running operation and the filled fields stay.</summary>
    public static void Leave() => Activity.MoveTaskToBack(true);

    /// <summary>Android pauses an app soon after the screen turns off, and a merge can take minutes.</summary>
    public static void KeepScreenOn(bool on)
    {
        if (on) Activity.Window?.AddFlags(WindowManagerFlags.KeepScreenOn);
        else Activity.Window?.ClearFlags(WindowManagerFlags.KeepScreenOn);
    }

    /// <summary>The path of a picked file or folder in the device's own storage (internal or a memory card, and Downloads); null for cloud providers or without access to all files.</summary>
    public static string? LocalPath(Uri uri)
    {
        if (uri.IsFile) return uri.LocalPath;
        if (uri.Scheme != "content" || !HasFileAccess || global::Android.Net.Uri.Parse(uri.OriginalString) is not { } link) return null;
        var id = DocumentsContract.IsTreeUri(link)
            ? uri.OriginalString.Contains("/document/", StringComparison.Ordinal) ? DocumentsContract.GetDocumentId(link) : DocumentsContract.GetTreeDocumentId(link)
            : DocumentsContract.IsDocumentUri(Activity, link) ? DocumentsContract.GetDocumentId(link) : null;
        return link.Authority switch
        {
            ExternalStorage when id?.Split(':', 2) is [var volume, var rest] => Path.Combine(volume == "primary" ? Environment.ExternalStorageDirectory?.AbsolutePath ?? "/sdcard" : "/storage/" + volume, rest),
            Downloads when id?.StartsWith("raw:", StringComparison.Ordinal) == true => id[4..],
            // A file just made in the Downloads root has a number of the download list, which is no MediaStore row.
            Downloads when long.TryParse(id, out _) => OpenedPath(link),
            // Picks from the Downloads, Images, Audio and Documents roots name a MediaStore row ("msf:12", "document:34").
            Downloads or Media when id?.Split(':', 2) is [_, var number] && long.TryParse(number, out _) => MediaPath(number),
            _ => null,
        };
    }

    // The provider gives a number and a name, which a file in another folder can have too: the opened file itself tells its path.
    private static string? OpenedPath(global::Android.Net.Uri link)
    {
        try
        {
            using var opened = Activity.ContentResolver?.OpenFileDescriptor(link, "r");
            return opened is not null && File.ResolveLinkTarget("/proc/self/fd/" + opened.Fd, false)?.FullName is { } path && File.Exists(path) ? path : null;
        }
        catch (Exception e) when (e is Java.Lang.Exception or IOException or UnauthorizedAccessException)
        {
            return null; // the pick goes through a copy instead
        }
    }

    private static string? MediaPath(string id)
    {
        try
        {
            if (MediaStore.Files.GetContentUri("external") is not { } files) return null;
            using var cursor = Activity.ContentResolver?.Query(files, ["_data"], "_id=?", [id], null);
            return cursor?.MoveToFirst() == true && cursor.GetString(0) is { Length: > 0 } path ? path : null;
        }
        catch (Java.Lang.Exception)
        {
            return null; // a provider that refuses the query
        }
    }
}
