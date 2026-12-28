using System.Reflection;
using System.Runtime.InteropServices;
using G3MLib.Modding.Logging;

namespace G3MToolGUI.Services;

internal static class EmbeddedXDeltaPathProvider
{
    private static readonly Lazy<string> ExecutablePath = new(Extract);

    /// <summary>Extracts the bundled xdelta on first use. Throws <see cref="InvalidOperationException"/> when this build bundles none for the platform.</summary>
    public static string GetPath() => ExecutablePath.Value;

    /// <summary>An xdelta program chosen by the user, used instead of the bundled copy. Empty or null means the bundled one.</summary>
    public static string? Override { get; set; }

    // The path TryConfigure stored last, so it can tell its own value from one that something else set.
    private static string? s_configured;

    /// <summary>The xdelta to make and apply patches with: the chosen override, else the library default when one is set, else the bundled copy.</summary>
    public static string Resolve() => Chosen ?? Default();

    /// <summary>The same, for a run with the user's own arguments, which always needs a program.</summary>
    public static string ResolveProgram() => Chosen ?? GetPath();

#if MOBILE
    // G3MLib makes and applies patches itself on Android, where no program can be bundled.
    private static string Default() => string.Empty;
#else
    private static string Default() => GetPath();
#endif

    private static string? Chosen => Override is { Length: > 0 } chosen ? chosen : XDeltaService.DefaultExecutablePath is { Length: > 0 } configured && File.Exists(configured) ? configured : null;

    /// <summary>Points the library at the chosen or bundled xdelta for operations that may use it. A build without one only fails the operations that need it.</summary>
    public static void TryConfigure()
    {
        if (XDeltaService.DefaultExecutablePath is { Length: > 0 } current && current != s_configured) return;
        try { XDeltaService.DefaultExecutablePath = s_configured = Override is { Length: > 0 } chosen ? chosen : Default(); }
        catch (InvalidOperationException exception)
        {
            // No xdelta to use: the previous run's choice must not stay configured.
            XDeltaService.DefaultExecutablePath = s_configured = null;
            LogService.Warning(exception.Message);
        }
    }

    private static string Extract()
    {
        var platform = OperatingSystem.IsWindows() ? "win" : OperatingSystem.IsMacOS() ? (RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "mac_arm64" : "mac_x64") : "linux";
        var fileName = OperatingSystem.IsWindows() ? "xdelta.exe" : "xdelta";
        var resourceName = "G3MToolCLI.Assets.bin." + platform + "." + fileName;
        using var resource = Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException($"No xdelta is bundled for {RuntimeInformation.RuntimeIdentifier}. Use the Run a program operation with your own xdelta.");

        var directory = Directory.CreateTempSubdirectory("g3mtool-xdelta-").FullName;
        var path = Path.Combine(directory, fileName);
        using (var file = File.Create(path)) resource.CopyTo(file);
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        AppDomain.CurrentDomain.ProcessExit += (_, _) => TryDeleteDirectory(directory);
        return path;
    }

    private static void TryDeleteDirectory(string directory)
    {
        try { Directory.Delete(directory, recursive: true); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Best-effort cleanup of a temporary folder.
        }
    }
}
