using G3MLib.Modding.Logging;
using G3MToolCLI.Services.Patching;

namespace G3MToolGUI.Services;

// Batches run on the CLI's batch service (linked into this project), so both get the same job naming and the same reuse of identical patch jobs.
public sealed partial class ModdingOperationService
{
    private async Task<ModdingOperationResult> BatchCreateAsync(ModdingOperationRequest request, CancellationToken cancellationToken)
    {
        var error = RequireFile(request.OriginalPath, "Original data file") ?? RequireAtLeast(request.InputPaths, 1, "inputs") ?? RequireDirectory(request.OutputPath) ?? string.Empty;
        if (error.Length != 0) return ModdingOperationResult.Failure(error);
        if (request.IncludeXDeltaFallback && request.CreateXDelta) return ModdingOperationResult.Failure("XDelta output cannot include an XDelta fallback.");
        LogService.SetOperation("Creating patch batch");
        return Describe(await BatchPatchService.CreateBatchAsync(request.InputPaths, BatchOptions(request, request.OutputPath, null, cancellationToken)));
    }

    private async Task<ModdingOperationResult> BatchApplyAsync(ModdingOperationRequest request, CancellationToken cancellationToken)
    {
        var error = RequireFile(request.OriginalPath, "Original data file") ?? RequireAtLeast(request.InputPaths, 1, "patches") ?? RequireDirectory(request.OutputPath) ?? string.Empty;
        if (error.Length != 0) return ModdingOperationResult.Failure(error);
        LogService.SetOperation("Applying patch batch");
        return Describe(await BatchPatchService.ApplyBatchAsync(request.InputPaths, BatchOptions(request, request.OutputPath, null, cancellationToken)));
    }

    private async Task<ModdingOperationResult> BatchMergeAsync(ModdingOperationRequest request, CancellationToken cancellationToken)
    {
        var error = RequireFile(request.OriginalPath, "Original data file") ?? (request.InputPaths.Count == 0 ? "Enter at least one merge set." : null) ?? RequireDirectory(request.PrimaryPath) ?? string.Empty;
        if (error.Length != 0) return ModdingOperationResult.Failure(error);
        LogService.SetOperation("Merging patch batches");
        // A trailing comma or blank entry in a set line is not a patch; the CLI keeps its stricter parsing.
        string[] sets = [.. request.InputPaths.Select(line => string.Join(',', line.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))).Where(line => line.Length != 0)];
        return Describe(await BatchPatchService.MergeBatchAsync(sets, BatchOptions(request, EmptyToNull(request.OutputPath), request.PrimaryPath, cancellationToken)));
    }

    private BatchOptions BatchOptions(ModdingOperationRequest request, string? outDir, string? applyDir, CancellationToken cancellationToken) => new()
    {
        OriginalPath = request.OriginalPath,
        OutDir = outDir,
        ApplyDir = applyDir,
        CacheOptions = CacheOptions(request),
        ContinueOnError = request.ContinueOnError,
        XdeltaFallback = request.IncludeXDeltaFallback,
        IncludeXdeltaFallback = request.IncludeXDeltaFallback,
        CreateXdelta = request.CreateXDelta,
        UseCodeMerge = request.UseCodeMerge,
        UsePropertyMerge = request.UsePropertyMerge,
        WriteReports = request.FullReport,
        CancellationToken = cancellationToken,
        ReturnOnCancel = true,
        ItemFinished = item => { if (!item.Success) LogService.Error(item.Error ?? "A batch job failed."); },
        Progress = LogService.Progress,
        Host = new BatchHost(
            (original, input, temporaryDirectory) => MaterializeInputAsync(original, input, temporaryDirectory, cancellationToken),
            MergeInputsAsync,
            EmbeddedXDeltaPathProvider.Resolve)
    };

    private static ModdingOperationResult Describe(BatchResult result)
    {
        List<string> outputs = [.. result.Items.Where(item => item.Success).SelectMany(item => item.Outputs)];
        if (result.Cancelled) return new(false, result.Failed == 0 ? $"Cancelled; {result.Completed}/{result.Total} completed." : $"Cancelled; {result.Completed}/{result.Total} completed; {result.Failed} failed.", outputs);
        var deduplicated = result.Deduplicated == 0 ? string.Empty : $"; {result.Deduplicated} reused";
        return new(result.Failed == 0 && result.Completed == result.Total, $"{result.Completed}/{result.Total} completed; {result.Failed} failed{deduplicated}.", outputs);
    }
}
