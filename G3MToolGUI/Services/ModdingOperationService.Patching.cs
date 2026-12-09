using G3MLib.DataFile;
using G3MLib.Modding.Diffing;
using G3MLib.Modding.Logging;
using G3MToolCLI.Commands;
using G3MToolCLI.Services.Execution;

namespace G3MToolGUI.Services;

public sealed partial class ModdingOperationService
{
    private async Task<ModdingOperationResult> CreatePatchAsync(ModdingOperationRequest request, CancellationToken cancellationToken)
    {
        var error = RequireFiles(request.OriginalPath, request.PrimaryPath) ?? RequireOutput(request.OutputPath) ?? string.Empty;
        if (error.Length != 0) return ModdingOperationResult.Failure(error);

        LogService.SetOperation("Creating patch");
        return await CreatePatchFileAsync(request, request.PrimaryPath, request.OutputPath, cancellationToken);
    }

    private async Task<ModdingOperationResult> ApplyPatchAsync(ModdingOperationRequest request, CancellationToken cancellationToken)
    {
        var error = RequireFiles(request.OriginalPath, request.PrimaryPath) ?? RequireOutput(request.OutputPath) ?? string.Empty;
        if (error.Length != 0) return ModdingOperationResult.Failure(error);

        LogService.SetOperation("Applying patch");
        var temporaryDirectory = Path.Combine(Path.GetTempPath(), "g3mtool-gui", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temporaryDirectory);
        try
        {
            if (PatchInputService.IsXDelta(request.PrimaryPath) || Path.GetExtension(request.PrimaryPath).Equals(".csx", StringComparison.OrdinalIgnoreCase))
            {
                var materialized = await MaterializeInputAsync(request.OriginalPath, request.PrimaryPath, temporaryDirectory, cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                PatchInputService.CopyDataFile(materialized, request.OutputPath);
                return new(true, "Patch applied.", [request.OutputPath]);
            }
            var patchPath = await PatchService.EnsureG3MPatchAsync(request.OriginalPath, request.PrimaryPath, temporaryDirectory, cacheOptions: CacheOptions(request));
            var result = await PatchService.ApplyPatchAsync(request.OriginalPath, patchPath, request.OutputPath, request.IncludeXDeltaFallback, cancellationToken: cancellationToken);
            return result.Success
                ? new(true, "Patch applied.", [request.OutputPath])
                : ModdingOperationResult.Failure(result.Error ?? "Patch application failed.");
        }
        finally
        {
            DeleteDirectory(temporaryDirectory);
        }
    }

    private static async Task<ModdingOperationResult> ValidatePatchAsync(ModdingOperationRequest request, CancellationToken cancellationToken)
    {
        var error = RequireFile(request.PrimaryPath, "Patch") ?? string.Empty;
        if (error.Length != 0) return ModdingOperationResult.Failure(error);
        if (!string.IsNullOrWhiteSpace(request.OriginalPath) && !File.Exists(request.OriginalPath))
            return ModdingOperationResult.Failure("Original data file was not found.");

        if (XDeltaProcess.IsVcdiff(request.PrimaryPath)) return ModdingOperationResult.Failure(Path.GetFileName(request.PrimaryPath) + " is an XDelta patch. Validate checks .g3mpatch files only.");

        LogService.SetOperation("Validating patch");
        var result = await PatchService.ValidatePatchAsync(request.PrimaryPath, EmptyToNull(request.OriginalPath), CacheOptions(request), cancellationToken);
        if (!result.Success) return ModdingOperationResult.Failure(result.Error ?? "Patch validation failed.");

        var statistics = result.Manifest?.Statistics;
        var summary = statistics is null
            ? "Patch is valid."
            : $"Patch is valid: {statistics.TotalChanged} changed, {statistics.TotalNew} new, {statistics.TotalDeleted} deleted.";
        return new(true, summary, []);
    }

    private async Task<ModdingOperationResult> MergeAsync(ModdingOperationRequest request, CancellationToken cancellationToken)
    {
        var error = RequireFile(request.OriginalPath, "Original data file") ?? RequireAtLeast(request.InputPaths, 2, "patches") ?? string.Empty;
        if (error.Length != 0) return ModdingOperationResult.Failure(error);

        LogService.SetOperation("Merging patches");
        var result = await MergeInputsAsync(request.OriginalPath, request.InputPaths, new MergeOptions
        {
            OutputPath = EmptyToNull(request.OutputPath),
            ApplyPath = EmptyToNull(request.PrimaryPath),
            UseCodeMerge = request.UseCodeMerge,
            UsePropertyMerge = request.UsePropertyMerge,
            UseSequentialMerge = request.UseSequentialMerge,
            ReportPath = request.FullReport ? ChosenReportPath(request) ?? ReportPath(request.OutputPath, request.PrimaryPath) : null,
            CacheOptions = CacheOptions(request)
        }, cancellationToken);
        if (!result.Success) return ModdingOperationResult.Failure(result.Error ?? "Patch merge failed.");

        List<string> outputs = [.. new[] { result.OutputPath, EmptyToNull(request.PrimaryPath) }.OfType<string>()];
        var summary = result.TotalConflicts == 0
            ? "Patches merged without conflicts."
            : $"Patches merged with {result.TotalConflicts} conflict(s); {result.AutoMerged} resolved automatically.";
        return new(true, summary, outputs);
    }

    // A relative report path is read against the folder of the merge output, not the working directory.
    private static string? ChosenReportPath(ModdingOperationRequest request)
    {
        var chosen = EmptyToNull(request.ReportPath);
        if (chosen is null || Path.IsPathRooted(chosen)) return chosen;
        var folder = Path.GetDirectoryName(Path.GetFullPath(EmptyToNull(request.OutputPath) ?? EmptyToNull(request.PrimaryPath) ?? chosen));
        return folder is null ? chosen : Path.Combine(folder, chosen);
    }

    // Script inputs become data files first; the merge itself is the library's.
    private async Task<MergeResult> MergeInputsAsync(string originalPath, IReadOnlyList<string> inputPaths, MergeOptions options, CancellationToken cancellationToken)
    {
        var temporaryDirectory = Path.Combine(Path.GetTempPath(), "g3mtool-gui", Guid.NewGuid().ToString("N"));
        List<string> inputs = [];
        try
        {
            foreach (var input in inputPaths)
                inputs.Add(Path.GetExtension(input).Equals(".csx", StringComparison.OrdinalIgnoreCase)
                    ? await MaterializeInputAsync(originalPath, input, Path.Combine(temporaryDirectory, Guid.NewGuid().ToString("N")), cancellationToken)
                    : input);
            return await MergeService.MergePatchesAsync(originalPath, inputs, options, cancellationToken);
        }
        finally
        {
            DeleteDirectory(temporaryDirectory);
        }
    }

    private static async Task<ModdingOperationResult> CompareAsync(ModdingOperationRequest request, CancellationToken cancellationToken)
    {
        var error = RequireFiles(request.OriginalPath, request.PrimaryPath) ?? RequireOutput(request.OutputPath) ?? string.Empty;
        if (error.Length != 0) return ModdingOperationResult.Failure(error);

        LogService.SetOperation("Comparing files");
        var result = await DiffService.CompareAsync(
            request.OriginalPath, request.PrimaryPath, request.OutputPath,
            request.FullReport ? DiffReportMode.Full : DiffReportMode.Standard,
            CacheOptions(request), cancellationToken);
        return result.Success
            ? new(true, $"Report created: {result.DifferenceCount} difference(s).", [request.OutputPath])
            : ModdingOperationResult.Failure(result.Error ?? "Comparison failed.");
    }

    private static async Task<ModdingOperationResult> InspectAsync(ModdingOperationRequest request, CancellationToken cancellationToken)
    {
        var error = RequireFile(request.PrimaryPath, "File") ?? string.Empty;
        if (error.Length != 0) return ModdingOperationResult.Failure(error);

        LogService.SetOperation("Inspecting file");
        using StringWriter text = new();
        using StringWriter listing = new();
        var cache = CacheOptions(request);
        string summary;
        if (XDeltaProcess.IsVcdiff(request.PrimaryPath))
        {
            InfoPrinter.PrintXDelta(request.PrimaryPath, false, text);
            summary = "XDelta patch.";
        }
        else if (IsPatchExtension(Path.GetExtension(request.PrimaryPath)))
        {
            var patch = await PatchService.ValidatePatchAsync(request.PrimaryPath, null, cache, cancellationToken);
            if (!patch.Success || patch.Manifest is null) return ModdingOperationResult.Failure(patch.Error ?? "Patch inspection failed.");
            InfoPrinter.PrintPatch(request.PrimaryPath, patch.Manifest, false, false, text);
            if (request.FullListing) InfoPrinter.PrintPatch(request.PrimaryPath, patch.Manifest, true, false, listing);
            var stats = patch.Manifest.Statistics;
            summary = stats is null ? "Patch is valid." : $"Patch: {stats.TotalChanged} changed, {stats.TotalNew} new, {stats.TotalDeleted} deleted.";
        }
        else
        {
            var snapshot = G3MCacheService.TryReadDataInfoSnapshot(request.PrimaryPath, cache);
            if (snapshot is not null && !request.FullListing)
            {
                InfoPrinter.PrintSnapshot(snapshot, false, text);
            }
            else
            {
                using FileStream stream = new(request.PrimaryPath, FileMode.Open, FileAccess.Read, FileShare.Read, 1024 * 1024, FileOptions.SequentialScan);
                using var data = await GameMakerIO.ReadAsync(stream, cancellationToken: cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                InfoPrinter.PrintDataFile(request.PrimaryPath, data, false, false, text);
                if (request.FullListing) InfoPrinter.PrintDataFile(request.PrimaryPath, data, true, false, listing);
                snapshot ??= G3MCacheService.BuildInfoSnapshot(request.PrimaryPath, data);
                cancellationToken.ThrowIfCancellationRequested();
                if (!request.FullListing) await G3MCacheService.WriteDataInfoCacheAsync(request.PrimaryPath, snapshot, cache);
            }
            summary = $"{snapshot.Game} · bytecode {snapshot.BytecodeVersion} · {snapshot.ResourceCounts.Values.Sum():N0} resources.";
        }
        LogOutput(text.ToString());
        if (!request.FullListing || listing.GetStringBuilder().Length == 0) return new(true, summary, []);
        // The full listing runs to thousands of lines: it goes to a file, and the log gets its path.
        var listingPath = SaveListing(request.PrimaryPath, listing.ToString());
        LogService.Info("Full resource listing: " + listingPath);
        return new(true, summary, [listingPath]);
    }

    // The temporary folder keeps listings out of game folders; an earlier listing is never replaced.
    private static string SaveListing(string inspectedPath, string text)
    {
        var directory = Path.Combine(Path.GetTempPath(), "g3mtool-gui");
        Directory.CreateDirectory(directory);
        var name = Path.GetFileName(inspectedPath) + ".info";
        for (var number = 1; ; number++)
        {
            var path = Path.Combine(directory, (number == 1 ? name : name + "_" + number) + ".txt");
            try
            {
                // CreateNew claims the name, so a second window inspecting a file of the same name picks the next one
                using var writer = new StreamWriter(new FileStream(path, FileMode.CreateNew, FileAccess.Write));
                writer.Write(text);
                return path;
            }
            catch (IOException) when (File.Exists(path)) { }
        }
    }

    // The original, cache and fallback choices come from the request; a batch passes each input and output of its own.
    private async Task<ModdingOperationResult> CreatePatchFileAsync(ModdingOperationRequest request, string inputPath, string outputPath, CancellationToken cancellationToken)
    {
        var temporaryDirectory = Path.Combine(Path.GetTempPath(), "g3mtool-gui", Guid.NewGuid().ToString("N"));
        try
        {
            var materialized = await MaterializeInputAsync(request.OriginalPath, inputPath, temporaryDirectory, cancellationToken);
            if (request.CreateXDelta)
            {
                return await CreateXDeltaFileAsync(request.OriginalPath, materialized, outputPath, cancellationToken);
            }
            var result = await PatchService.CreatePatchAsync(request.OriginalPath, materialized, outputPath, includeXdeltaFallback: request.IncludeXDeltaFallback, cacheOptions: CacheOptions(request), cancellationToken: cancellationToken);
            return result.Success
                ? new(true, DescribePatchCreated(result), [outputPath])
                : ModdingOperationResult.Failure(result.Error ?? "Patch creation failed.");
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return ModdingOperationResult.Failure(exception.Message);
        }
        finally
        {
            DeleteDirectory(temporaryDirectory);
        }
    }

    private async Task<string> MaterializeInputAsync(string originalPath, string inputPath, string temporaryDirectory, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(temporaryDirectory);
        if (!Path.GetExtension(inputPath).Equals(".csx", StringComparison.OrdinalIgnoreCase))
            return await PatchInputService.MaterializeDataAsync(originalPath, inputPath, temporaryDirectory);

        // The script output must read as a data file, not as a folder, so a name without an extension gets one.
        var output = Path.Combine(temporaryDirectory, "script-output" + (Path.HasExtension(originalPath) ? Path.GetExtension(originalPath) : ".win"));
        var result = await ScriptExecutionService.RunAsync(inputPath, originalPath, output, [], new ScriptRunSettings(_interaction), cancellationToken);
        if (!result.Success) throw new InvalidOperationException(result.Error ?? "Script execution failed.");
        PatchInputService.CopyExternalAudioGroups(originalPath, output);
        return output;
    }

    private static string DescribePatchCreated(PatchCreateResult result)
    {
        var statistics = result.Statistics;
        return statistics is null
            ? "Patch created."
            : $"Patch created: {statistics.TotalChanged} changed, {statistics.TotalNew} new, {statistics.TotalDeleted} deleted.";
    }

    private static bool IsPatchExtension(string extension) => extension.Equals(".g3mpatch", StringComparison.OrdinalIgnoreCase) || extension.Equals(".zip", StringComparison.OrdinalIgnoreCase);
}
