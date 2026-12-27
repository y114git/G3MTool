using XDeltaService = G3MLib.Modding.XDelta.XDeltaService;

namespace G3MToolCLI.Services.Execution;

/// <summary>Result of an xdelta run. <see cref="Output"/> is standard output and standard error together.</summary>
internal sealed record XDeltaRun(bool Success, string Output, string? Error);

/// <summary>
/// Runs xdelta as a child process that a token can kill with its children, which the library's service cannot do.
/// This file is shared by the CLI and the GUI project (linked), so both build the same arguments and apply the same checks and timeout.
/// </summary>
internal static class XDeltaProcess
{
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromMinutes(5);

    /// <summary>Whether the file starts with the VCDIFF header that xdelta writes, whatever its extension.</summary>
    public static bool IsVcdiff(string path)
    {
        Span<byte> header = stackalloc byte[3];
        try
        {
            using var stream = File.OpenRead(path);
            return stream.ReadAtLeast(header, 3, throwOnEndOfStream: false) == 3 && header is [0xD6, 0xC3, 0xC4];
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public static Task<XDeltaRun> CreateAsync(string executable, string originalPath, string modifiedPath, string outputPath, CancellationToken cancellationToken) =>
        RunFilesAsync(executable, create: true, originalPath, modifiedPath, outputPath, cancellationToken);

    public static Task<XDeltaRun> ApplyAsync(string executable, string originalPath, string patchPath, string outputPath, CancellationToken cancellationToken) =>
        RunFilesAsync(executable, create: false, originalPath, patchPath, outputPath, cancellationToken);

    private const string LibraryTemp = "G3MTOOL_XDELTA_TEMP";

    // G3MLib runs xdelta itself for conversions, merges and embedded fallbacks.
    // Route its two file commands through the same Windows path handling as xpatch.
    public static IDisposable? UseForLibrary(Func<string> bundled)
    {
        if (!OperatingSystem.IsWindows() || XDeltaService.DefaultExecutablePath is not { } configured || configured != bundled()) return null;
        var assembly = typeof(XDeltaProcess).Assembly;
        var host = Environment.ProcessPath;
        if (System.Reflection.Assembly.GetEntryAssembly() != assembly || string.Equals(Path.GetFileName(host), "dotnet.exe", StringComparison.OrdinalIgnoreCase))
            host = Path.Combine(AppContext.BaseDirectory, assembly.GetName().Name + ".exe");
        if (!File.Exists(host)) return null;
        // Cancelling kills the child before it cleans up, so it works inside the folder this process deletes on exit.
        Environment.SetEnvironmentVariable(LibraryTemp, Path.GetDirectoryName(configured));
        return XDeltaService.UseExecutable(host);
    }

    // Scripts can send arbitrary arguments to xdelta, including no arguments at all.
    public static IDisposable? UseForScript() => OperatingSystem.IsWindows() && XDeltaService.DefaultExecutablePath is { Length: > 0 } executable
        ? XDeltaService.UseExecutable(executable) : null;

    public static bool IsLibraryCommand(string[] args) => OperatingSystem.IsWindows() && args is ["-e" or "-d", "-s", _, _, _];

    public static async Task<int?> RunLibraryCommandAsync(string[] args, Func<string> bundled)
    {
        if (!IsLibraryCommand(args)) return null;
        if (Environment.GetEnvironmentVariable(LibraryTemp) is { } temp && Directory.Exists(temp)) Environment.SetEnvironmentVariable("TMP", temp);
        try
        {
            var result = await RunFilesAsync(bundled(), args[0] == "-e", args[2], args[3], args[4], CancellationToken.None);
            if (result.Success) return 0;
            await Console.Error.WriteLineAsync(result.Error);
        }
        catch (Exception exception)
        {
            await Console.Error.WriteLineAsync(exception.Message);
        }
        return 1;
    }

    /// <summary>Runs xdelta with the given arguments. Cancelling kills the process tree and throws <see cref="OperationCanceledException"/>.</summary>
    public static async Task<XDeltaRun> RunAsync(string executable, IReadOnlyList<string> arguments, CancellationToken cancellationToken, TimeSpan? timeout = null, string workingDirectory = "")
    {
        if (!File.Exists(executable)) return new(false, string.Empty, "xdelta executable not found: " + executable);
        var limit = timeout ?? DefaultTimeout;
        System.Diagnostics.ProcessStartInfo startInfo = new()
        {
            FileName = executable,
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        foreach (var argument in arguments) startInfo.ArgumentList.Add(argument);
        using var process = System.Diagnostics.Process.Start(startInfo);
        if (process is null) return new(false, string.Empty, "Failed to start xdelta process");
        var standardOutput = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
        var standardError = process.StandardError.ReadToEndAsync(CancellationToken.None);
        using var timeoutSource = new CancellationTokenSource(limit);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutSource.Token);
        try
        {
            await process.WaitForExitAsync(linked.Token);
        }
        catch (OperationCanceledException)
        {
            try
            {
                process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync(CancellationToken.None);
            }
            catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                // the process ended on its own right before the kill
            }
            try { await Task.WhenAll(standardOutput, standardError).WaitAsync(TimeSpan.FromSeconds(2), CancellationToken.None); }
            catch (TimeoutException)
            {
                // a grandchild still holds the pipes; the result below does not need their text
            }
            if (cancellationToken.IsCancellationRequested) throw;
            return new(false, string.Empty, $"xdelta timed out after {limit.TotalSeconds:F0}s and was terminated");
        }
        var output = await standardOutput;
        var error = await standardError;
        if (process.ExitCode == 0) return new(true, output + error, null);
        var exitMessage = $"xdelta exited with code {process.ExitCode}";
        return new(false, output, string.IsNullOrEmpty(error) ? exitMessage : error.TrimEnd() + Environment.NewLine + exitMessage);
    }

    private static async Task<XDeltaRun> RunFilesAsync(string executable, bool create, string originalPath, string inputPath, string outputPath, CancellationToken cancellationToken)
    {
        if (!File.Exists(originalPath)) return new(false, string.Empty, $"Original file not found: {originalPath}");
        if (!File.Exists(inputPath)) return new(false, string.Empty, $"{(create ? "Modified" : "Patch")} file not found: {inputPath}");
        var fullOutput = Path.GetFullPath(outputPath);
        var existedBefore = File.Exists(fullOutput);
        DirectoryInfo? work = null;
        try
        {
            if (Path.GetDirectoryName(fullOutput) is { Length: > 0 } outputDirectory) Directory.CreateDirectory(outputDirectory);
            var original = Path.GetFullPath(originalPath);
            var input = Path.GetFullPath(inputPath);
            // Some Windows builds of xdelta open files through the ANSI code page. Even the temp path can contain the user's name.
            if (OperatingSystem.IsWindows() && (NeedsAlias(original) || NeedsAlias(input) || NeedsAlias(fullOutput)))
            {
                work = Directory.CreateTempSubdirectory("g3mtool-xdelta-");
                original = await PrepareInputAsync(work.FullName, original, "original", cancellationToken);
                input = await PrepareInputAsync(work.FullName, input, "input", cancellationToken);
            }
            var output = work is null ? fullOutput : "result";
            var run = await RunAsync(executable, [create ? "-e" : "-d", "-s", original, input, output], cancellationToken, workingDirectory: work?.FullName ?? "");
            if (work is not null && run.Success)
            {
                cancellationToken.ThrowIfCancellationRequested();
                File.Move(Path.Combine(work.FullName, output), fullOutput);
            }
            else if (work is null && !run.Success) DeleteNewFile(fullOutput, existedBefore);
            return run;
        }
        catch (OperationCanceledException)
        {
            if (work is null) DeleteNewFile(fullOutput, existedBefore);
            throw;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return new(false, string.Empty, exception.Message);
        }
        finally
        {
            try { work?.Delete(recursive: true); }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                G3MLib.Modding.Logging.LogService.Warning(exception.Message);
            }
        }
    }

    private static bool NeedsAlias(string path) => path.Length >= 260 || !System.Text.Ascii.IsValid(path);

    private static async Task<string> PrepareInputAsync(string directory, string path, string name, CancellationToken cancellationToken)
    {
        if (!NeedsAlias(path)) return path;
        var relative = Path.GetRelativePath(directory, path);
        if (path.Length < 260 && !NeedsAlias(relative)) return relative;
        using var source = File.OpenRead(path);
        using var target = File.Create(Path.Combine(directory, name));
        await source.CopyToAsync(target, cancellationToken);
        return name;
    }

    // A half-written output that this run created is removed; a file that existed before is xdelta's to refuse or replace.
    private static void DeleteNewFile(string path, bool existedBefore)
    {
        try { if (!existedBefore && File.Exists(path)) File.Delete(path); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // best-effort cleanup of a partial output
        }
    }
}
