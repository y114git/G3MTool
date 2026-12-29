using G3MLib.Modding.Logging;
using G3MToolCLI.Services.Application;

namespace G3MToolGUI.Services;

public enum ModdingOperation
{
    CreatePatch,
    ApplyPatch,
    ValidatePatch,
    MergePatches,
    Compare,
    Inspect,
    BatchCreate,
    BatchApply,
    BatchMerge,
    CreateXDelta,
    ApplyXDelta,
    RunXDelta,
    RunScript,
    RunProgram
}

public sealed class ModdingOperationRequest
{
    public required ModdingOperation Operation { get; init; }
    public string OriginalPath { get; init; } = string.Empty;
    public string PrimaryPath { get; init; } = string.Empty;
    public IReadOnlyList<string> InputPaths { get; init; } = [];
    /// <summary>The files of each merge set, filled from the set lines before a batch merge runs.</summary>
    public IReadOnlyList<IReadOnlyList<string>> MergeSets { get; init; } = [];
    public string OutputPath { get; init; } = string.Empty;
    public string CacheDirectory { get; init; } = string.Empty;
    public string XDeltaPath { get; init; } = string.Empty;
    public string TimeLimit { get; init; } = string.Empty;
    public string ReportPath { get; init; } = string.Empty;
    public string KeyPath { get; init; } = string.Empty;
    public string KeyAlias { get; init; } = string.Empty;
    public string KeyPassword { get; init; } = string.Empty;
    public bool UseCodeMerge { get; init; }
    public bool UsePropertyMerge { get; init; }
    public bool UseSequentialMerge { get; init; }
    public bool IncludeXDeltaFallback { get; init; }
    public bool CreateXDelta { get; init; }
    public bool ContinueOnError { get; init; }
    public bool FullReport { get; init; }
    public bool FullListing { get; init; }
    /// <summary>Takes a batch input out of its archive, when its job comes.</summary>
    internal ToolPaths? Paths { get; init; }
}

public sealed record ModdingOperationResult(bool Success, string Summary, IReadOnlyList<string> Outputs)
{
    public static ModdingOperationResult Failure(string message) => new(false, message, []);
}

public sealed partial class ModdingOperationService : IDisposable
{
    public event Action<ModdingLogMessage>? LogReceived;
    public event Action<ModdingProgress>? ProgressChanged;

    private readonly ScriptInteraction? _interaction;

    public ModdingOperationService(ScriptInteraction? interaction = null)
    {
        _interaction = interaction;
    }

    public async Task<ModdingOperationResult> RunAsync(ModdingOperationRequest request, CancellationToken cancellationToken = default)
    {
        using var logging = LogService.BeginScope(OnLogMessage, OnProgress, verbose: true);
        EmbeddedXDeltaPathProvider.Override = EmptyToNull(request.XDeltaPath);
        try
        {
            if (request.Operation is not (ModdingOperation.Inspect or ModdingOperation.ValidatePatch or ModdingOperation.Compare or ModdingOperation.RunProgram))
                EmbeddedXDeltaPathProvider.TryConfigure();
            using var paths = CreatePaths(request, cancellationToken);
            _shown = paths.Shown;
            request = Resolve(request, paths);
            var result = request.Operation switch
            {
                ModdingOperation.CreatePatch => await CreatePatchAsync(request, cancellationToken),
                ModdingOperation.ApplyPatch => await ApplyPatchAsync(request, cancellationToken),
                ModdingOperation.ValidatePatch => await ValidatePatchAsync(request, cancellationToken),
                ModdingOperation.MergePatches => await MergeAsync(request, cancellationToken),
                ModdingOperation.Compare => await CompareAsync(request, cancellationToken),
                ModdingOperation.Inspect => await InspectAsync(request, cancellationToken),
                ModdingOperation.BatchCreate => await BatchCreateAsync(request, cancellationToken),
                ModdingOperation.BatchApply => await BatchApplyAsync(request, cancellationToken),
                ModdingOperation.BatchMerge => await BatchMergeAsync(request, cancellationToken),
                ModdingOperation.CreateXDelta => await CreateXDeltaAsync(request, cancellationToken),
                ModdingOperation.ApplyXDelta => await ApplyXDeltaAsync(request, cancellationToken),
                ModdingOperation.RunXDelta => await RunXDeltaAsync(request, cancellationToken),
                ModdingOperation.RunScript => await RunScriptAsync(request, cancellationToken),
                ModdingOperation.RunProgram => await RunProgramAsync(request, cancellationToken),
                _ => ModdingOperationResult.Failure("Unsupported operation.")
            };
            // A batch keeps the jobs that succeeded.
            var batch = request.Operation is ModdingOperation.BatchCreate or ModdingOperation.BatchApply or ModdingOperation.BatchMerge;
            if (result.Success || result.Outputs.Count > 0) await paths.CommitAsync(batch ? CancellationToken.None : cancellationToken);
            return new(result.Success, Shown(result.Summary), [.. result.Outputs.Select(Shown)]);
        }
        catch (OperationCanceledException)
        {
            LogService.Warning("Cancelled.");
            return ModdingOperationResult.Failure("Cancelled.");
        }
        catch (Exception exception)
        {
            LogService.Error(exception.Message);
            return ModdingOperationResult.Failure(Shown(exception.Message));
        }
        finally
        {
            EmbeddedXDeltaPathProvider.Override = null;
            LogService.ProgressComplete();
            _shown = null;
        }
    }

    public void Dispose()
    {
        LogReceived = null;
        ProgressChanged = null;
    }

    private static G3MCacheOptions CacheOptions(ModdingOperationRequest request) => G3MCacheOptions.FromDirectory(EmptyToNull(request.CacheDirectory));

    private static string? ReportPath(string outputPath, string applyPath)
    {
        var path = EmptyToNull(outputPath) ?? EmptyToNull(applyPath);
        return path is null ? null : Path.ChangeExtension(path, ".merge.md");
    }

    private static void DeleteDirectory(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, recursive: true); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { LogService.Warning($"Could not delete the temporary folder {path}."); }
    }

    private static string? EmptyToNull(string value) => string.IsNullOrWhiteSpace(value) ? null : value;
    private static string? RequireFile(string path, string name) => File.Exists(path) ? null : $"{name} was not found.";
    private static string? RequireFiles(string original, string input) => RequireFile(original, "Original data file") ?? RequireFile(input, "Input file");
    private static string? RequireOutput(string path) => string.IsNullOrWhiteSpace(path) ? "Choose an output path." : null;
    private static string? RequireDirectory(string path) => string.IsNullOrWhiteSpace(path) ? "Choose an output directory." : null;
    private static string? RequireAtLeast(IReadOnlyList<string> paths, int count, string name) => paths.Count < count ? $"Choose at least {count} {name}." : paths.FirstOrDefault(path => !File.Exists(path)) is { } missing ? $"File was not found: {missing}" : null;
    private void OnLogMessage(ModdingLogMessage message) => LogReceived?.Invoke(new() { Level = message.Level, Message = Shown(message.Message) });
    private void OnProgress(ModdingProgress progress) => ProgressChanged?.Invoke(progress);
}
