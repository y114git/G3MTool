using System.Diagnostics;
using G3MLib.Packages;
using G3MToolCLI.Services.Application;
using G3MToolCLI.Services.Execution;

namespace G3MToolCLI.Services.Patching;

/// <summary>
/// What a batch needs from its host: how a script or xdelta input becomes a data file, how a merge runs, and which xdelta to start.
/// The service is shared by the CLI and the GUI project (linked); each host answers these its own way.
/// </summary>
internal sealed record BatchHost(
    Func<string, string, string, Task<string>> Materialize,
    Func<string, List<string>, MergeOptions, CancellationToken, Task<MergeResult>> Merge,
    Func<string> ResolveXDelta);

internal sealed class BatchOptions
{
    public required BatchHost Host { get; init; }
    public Action<int, int>? Progress { get; init; }
    public Action<BatchItemResult>? ItemFinished { get; init; }
    /// <summary>When set, a cancelled run returns what it finished (see <see cref="BatchResult.Cancelled"/>) instead of throwing.</summary>
    public bool ReturnOnCancel { get; init; }
    public required string OriginalPath { get; init; }
    public ToolPaths? Paths { get; init; }
    public string? OutDir { get; init; }
    public string? ApplyDir { get; init; }
    public G3MCacheOptions? CacheOptions { get; init; }
    public bool ContinueOnError { get; init; }
    public bool XdeltaFallback { get; init; }
    public bool IncludeXdeltaFallback { get; init; }
    public bool CreateXdelta { get; init; }
    public bool UseCodeMerge { get; init; }
    public bool UsePropertyMerge { get; init; }
    public bool WriteReports { get; init; }
    public CancellationToken CancellationToken { get; init; }
}

internal sealed record BatchItemResult
{
    public required int Index { get; init; }
    public required string Kind { get; init; }
    public required string[] Inputs { get; init; }
    public string[] Outputs { get; init; } = [];
    public bool Success { get; init; }
    public bool Deduplicated { get; init; }
    public string? Error { get; init; }
    public double Seconds { get; init; }
}

internal sealed class BatchResult
{
    public bool Success => Failed == 0 && !Cancelled;
    public int Total { get; init; }
    public int Completed { get; set; }
    public int Failed { get; set; }
    public int Deduplicated { get; set; }
    public bool Cancelled { get; set; }
    public List<BatchItemResult> Items { get; } = [];
}

internal static class BatchPatchService
{
    private sealed record Job(int Index, string Kind, string Key, string[] Inputs, string[] Outputs, string? Error = null);

    public static Task<BatchResult> ApplyBatchAsync(IReadOnlyList<string> patchPaths, BatchOptions options)
    {
        var outputDirectory = RequireOutputDirectory(options);
        return RunAsync(CreateJobsAsync(patchPaths, "patch", options, input => Path.Combine(outputDirectory, $"{Name(options.OriginalPath)}_{Name(input)}{Extension(options.OriginalPath)}"), "apply", [options.XdeltaFallback]), patchPaths.Count, options, ApplyAsync);
    }

    public static Task<BatchResult> CreateBatchAsync(IReadOnlyList<string> modifiedPaths, BatchOptions options)
    {
        var outputDirectory = RequireOutputDirectory(options);
        var extension = options.CreateXdelta ? ".xdelta" : ".g3mpatch";
        return RunAsync(CreateJobsAsync(modifiedPaths, "modified", options, input => Path.Combine(outputDirectory, Name(input) + extension), "create", [options.CreateXdelta, options.IncludeXdeltaFallback]), modifiedPaths.Count, options, CreateAsync);
    }

    public static async Task<BatchResult> MergeBatchAsync(IReadOnlyList<IReadOnlyList<string>> sets, BatchOptions options)
    {
        try { return await MergeBatchCoreAsync(sets, options); }
        catch (OperationCanceledException) when (options.ReturnOnCancel) { return new BatchResult { Cancelled = true, Total = sets.Count }; }
    }

    private static async Task<BatchResult> MergeBatchCoreAsync(IReadOnlyList<IReadOnlyList<string>> specifications, BatchOptions options)
    {
        ValidateOriginal(options.OriginalPath);
        var applyDirectory = string.IsNullOrWhiteSpace(options.ApplyDir) ? Directory.GetCurrentDirectory() : Path.GetFullPath(options.ApplyDir);
        Directory.CreateDirectory(applyDirectory);
        var patchDirectory = string.IsNullOrWhiteSpace(options.OutDir) ? null : Path.GetFullPath(options.OutDir);
        if (patchDirectory is not null) Directory.CreateDirectory(patchDirectory);

        var sets = CheckSets(specifications).Select(paths => OpenInputs(paths, "merge patch", options)).ToList();
        var hashes = await HashAsync([options.OriginalPath, .. sets.SelectMany(set => set.Error is null ? set.Files : [])], options.CancellationToken);
        var originalHash = hashes[Path.GetFullPath(options.OriginalPath)];
        var jobs = new List<Job>(sets.Count);
        var usedOutputs = new HashSet<string>(options.Paths?.ExistingOutputs() ?? [], StringComparer.OrdinalIgnoreCase);
        for (var index = 0; index < sets.Count; index++)
        {
            var (files, error) = sets[index];
            if (error is not null)
            {
                jobs.Add(new(index + 1, "merge", "", files, [], error));
                continue;
            }
            var stem = $"merge_{index + 1:000}_{string.Join("_", files.Select(Name).Take(5))}";
            string[] outputs;
            for (var suffix = 1; ; suffix++)
            {
                var name = suffix == 1 ? stem : $"{stem}_{suffix}";
                var dataOutput = Path.Combine(applyDirectory, name + Extension(options.OriginalPath));
                outputs = patchDirectory is null
                    ? [dataOutput]
                    : [dataOutput, Path.Combine(patchDirectory, name + ".g3mpatch")];
                if (options.WriteReports) outputs = [.. outputs, Path.ChangeExtension(outputs[^1], ".merge_log.md")];
                if (outputs.Any(path => File.Exists(path) || Directory.Exists(path) || usedOutputs.Contains(path))) continue;
                foreach (var path in outputs) usedOutputs.Add(path);
                break;
            }
            jobs.Add(new(index + 1, "merge", Key("merge", originalHash, string.Join(">", files.Select(path => hashes[path])), options.UseCodeMerge, options.UsePropertyMerge), files, outputs));
        }
        return await RunAsync(jobs, options, MergeAsync);
    }

    private static async Task<List<Job>> CreateJobsAsync(IReadOnlyList<string> inputs, string label, BatchOptions options, Func<string, string> output, string kind, object[] keyParts)
    {
        ValidateOriginal(options.OriginalPath);
        var opened = inputs.Select(input => OpenInputs([input], label, options)).ToList();
        var hashes = await HashAsync([options.OriginalPath, .. opened.SelectMany(input => input.Error is null ? input.Files : [])], options.CancellationToken);
        var originalHash = hashes[Path.GetFullPath(options.OriginalPath)];
        var usedOutputs = new HashSet<string>(options.Paths?.ExistingOutputs() ?? [], StringComparer.OrdinalIgnoreCase);
        var jobs = new List<Job>(opened.Count);
        for (var index = 0; index < opened.Count; index++)
        {
            var (files, error) = opened[index];
            var input = files[0];
            if (error is not null)
            {
                jobs.Add(new(index + 1, kind, "", files, [], error));
                continue;
            }
            var candidate = output(input);
            var uniqueOutput = UniquePath(candidate, usedOutputs);
            jobs.Add(new(index + 1, kind, Key([.. keyParts, originalHash, hashes[input]]), [input], [uniqueOutput]));
        }
        return jobs;
    }

    private static async Task<BatchResult> RunAsync(Task<List<Job>> jobsTask, int total, BatchOptions options, Func<Job, BatchOptions, Task<BatchItemResult>> execute)
    {
        List<Job> jobs;
        try { jobs = await jobsTask; }
        catch (OperationCanceledException) when (options.ReturnOnCancel) { return new BatchResult { Cancelled = true, Total = total }; }
        return await RunAsync(jobs, options, execute);
    }

    private static async Task<BatchResult> RunAsync(IReadOnlyList<Job> jobs, BatchOptions options, Func<Job, BatchOptions, Task<BatchItemResult>> execute)
    {
        var result = new BatchResult { Total = jobs.Count };
        var completed = new Dictionary<string, BatchItemResult>(StringComparer.Ordinal);
        foreach (var job in jobs)
        {
            BatchItemResult item;
            var canReuse = job.Inputs.All(IsPatchFile);
            try
            {
                options.CancellationToken.ThrowIfCancellationRequested();
                if (job.Error is not null)
                {
                    item = Failed(job, job.Error, 0);
                }
                else if (canReuse && completed.TryGetValue(job.Key, out var previous))
                {
                    try
                    {
                        item = previous with { Index = job.Index, Inputs = job.Inputs, Outputs = CopyOutputs(previous.Outputs, job.Outputs), Deduplicated = true, Seconds = 0 };
                        result.Deduplicated++;
                    }
                    catch (Exception exception)
                    {
                        item = Failed(job, exception.Message, 0, deduplicated: true);
                    }
                }
                else
                {
                    try
                    {
                        item = await execute(job, options);
                        // A job stopped by the cancellation is unfinished, however it reported that.
                        if (!item.Success) options.CancellationToken.ThrowIfCancellationRequested();
                    }
                    catch (OperationCanceledException)
                    {
                        DeleteFiles(job.Outputs, options.Paths, cancelled: true); // half an output must not stay, nor go into an archive
                        throw;
                    }
                    if (item.Success && canReuse) completed.TryAdd(job.Key, item);
                }
            }
            catch (OperationCanceledException) when (options.ReturnOnCancel)
            {
                result.Cancelled = true;
                break;
            }

            if (!item.Success) DeleteFiles(job.Outputs, options.Paths, cancelled: false);
            result.Items.Add(item);
            if (item.Success) result.Completed++; else result.Failed++;
            options.ItemFinished?.Invoke(item);
            options.Progress?.Invoke(result.Items.Count, jobs.Count);
            if (!item.Success && !options.ContinueOnError) break;
        }
        return result;
    }

    private static bool IsPatchFile(string path) => Path.GetExtension(path) is var extension && (extension.Equals(".g3mpatch", StringComparison.OrdinalIgnoreCase) || extension.Equals(".zip", StringComparison.OrdinalIgnoreCase));

    private static async Task<BatchItemResult> ApplyAsync(Job job, BatchOptions options)
    {
        var timer = Stopwatch.StartNew();
        string? temporaryDirectory = null;
        try
        {
            temporaryDirectory = Path.Combine(Path.GetTempPath(), $"g3mtool_batch_apply_{Guid.NewGuid():N}");
            if (IsPatchFile(job.Inputs[0]))
            {
                var result = await PatchService.ApplyPatchAsync(options.OriginalPath, job.Inputs[0], job.Outputs[0], options.XdeltaFallback, cancellationToken: options.CancellationToken);
                return result.Success ? Succeeded(job, timer.Elapsed.TotalSeconds) : Failed(job, result.Error, timer.Elapsed.TotalSeconds);
            }
            var materialized = await options.Host.Materialize(options.OriginalPath, job.Inputs[0], temporaryDirectory);
            options.CancellationToken.ThrowIfCancellationRequested();
            PatchInputService.CopyDataFile(materialized, job.Outputs[0]);
            return Succeeded(job, timer.Elapsed.TotalSeconds);
        }
        catch (Exception exception) when (exception is not OperationCanceledException) { return Failed(job, exception.Message, timer.Elapsed.TotalSeconds); }
        finally { DeleteDirectory(temporaryDirectory); }
    }

    private static async Task<BatchItemResult> CreateAsync(Job job, BatchOptions options)
    {
        var timer = Stopwatch.StartNew();
        var temporaryDirectory = Path.Combine(Path.GetTempPath(), $"g3mtool_batch_create_{Guid.NewGuid():N}");
        try
        {
            Directory.CreateDirectory(temporaryDirectory);
            var input = await options.Host.Materialize(options.OriginalPath, job.Inputs[0], temporaryDirectory);
            if (options.CreateXdelta)
            {
                var xdelta = await XDeltaFile.Service(options.Host.ResolveXDelta()).CreatePatchAsync(options.OriginalPath, input, job.Outputs[0], options.CancellationToken);
                return xdelta.Success ? Succeeded(job, timer.Elapsed.TotalSeconds) : Failed(job, xdelta.Error, timer.Elapsed.TotalSeconds);
            }
            var patch = await PatchService.CreatePatchAsync(options.OriginalPath, input, job.Outputs[0], null, null, null, null, null, options.IncludeXdeltaFallback, options.CacheOptions, options.CancellationToken);
            return patch.Success ? Succeeded(job, timer.Elapsed.TotalSeconds) : Failed(job, patch.Error, timer.Elapsed.TotalSeconds);
        }
        catch (Exception exception) when (exception is not OperationCanceledException) { return Failed(job, exception.Message, timer.Elapsed.TotalSeconds); }
        finally { DeleteDirectory(temporaryDirectory); }
    }

    private static async Task<BatchItemResult> MergeAsync(Job job, BatchOptions options)
    {
        var timer = Stopwatch.StartNew();
        try
        {
            var patchOutput = job.Outputs.FirstOrDefault(path => path.EndsWith(".g3mpatch", StringComparison.OrdinalIgnoreCase));
            var dataOutput = job.Outputs[0];
            var report = options.WriteReports ? job.Outputs[^1] : null;
            var merge = await options.Host.Merge(options.OriginalPath, [.. job.Inputs], new MergeOptions
            {
                OutputPath = patchOutput,
                ApplyPath = dataOutput,
                UseCodeMerge = options.UseCodeMerge,
                UsePropertyMerge = options.UsePropertyMerge,
                ReportPath = report,
                CacheOptions = options.CacheOptions
            }, options.CancellationToken);
            if (!merge.Success) return Failed(job, merge.Error, timer.Elapsed.TotalSeconds);
            return Succeeded(job, timer.Elapsed.TotalSeconds);
        }
        catch (Exception exception) when (exception is not OperationCanceledException) { return Failed(job, exception.Message, timer.Elapsed.TotalSeconds); }
    }

    private static async Task<Dictionary<string, string>> HashAsync(IEnumerable<string> paths, CancellationToken cancellationToken)
    {
        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var result = new Dictionary<string, string>(comparer);
        foreach (var path in paths.Select(Path.GetFullPath).Distinct(comparer))
        {
            cancellationToken.ThrowIfCancellationRequested();
            result.Add(path, await HashService.ComputeFileHashAsync(path));
        }
        return result;
    }

    private static IReadOnlyList<IReadOnlyList<string>> CheckSets(IReadOnlyList<IReadOnlyList<string>> sets)
    {
        if (sets.Count == 0) throw new ArgumentException("At least one merge set is required.");
        foreach (var paths in sets)
        {
            if (paths.Count < 2 && paths.Any(path => path.Contains(';', StringComparison.Ordinal))) throw new ArgumentException("Merge sets use comma separators only; semicolons are not supported.");
            if (paths.Count < 2 || paths.Any(string.IsNullOrEmpty)) throw new ArgumentException("Each merge set must contain at least two paths.");
        }
        return sets;
    }

    // With ContinueOnError an input that cannot be opened fails its own job: its files are then the typed paths, to report them.
    private static (string[] Files, string? Error) OpenInputs(IReadOnlyList<string> paths, string label, BatchOptions options)
    {
        try
        {
            return ([.. NormalizeFiles(paths, label, options.Paths)], null);
        }
        catch (Exception exception) when (options.ContinueOnError && exception is not OperationCanceledException)
        {
            return ([.. paths.Select(ArchivePaths.Mask)], exception.Message);
        }
    }

    private static List<string> NormalizeFiles(IEnumerable<string> paths, string label, ToolPaths? archives)
    {
        var result = new List<string>();
        foreach (var path in paths)
        {
            var typed = path.Trim();
            var fullPath = Path.GetFullPath(typed.Length == 0 || archives is null ? typed : archives.Patch(typed));
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(fullPath)) throw new FileNotFoundException($"{label} file not found: {fullPath}", fullPath);
            result.Add(fullPath);
        }
        return result;
    }

    private static string RequireOutputDirectory(BatchOptions options)
    {
        ValidateOriginal(options.OriginalPath);
        if (string.IsNullOrWhiteSpace(options.OutDir)) throw new ArgumentException("--out-dir is required for this batch command.");
        var directory = Path.GetFullPath(options.OutDir);
        Directory.CreateDirectory(directory);
        return directory;
    }

    private static void ValidateOriginal(string path)
    {
        if (!File.Exists(path)) throw new FileNotFoundException("Original data file not found: " + path, path);
    }

    private static BatchItemResult Succeeded(Job job, double seconds) => new() { Index = job.Index, Kind = job.Kind, Inputs = job.Inputs, Outputs = job.Outputs, Success = true, Seconds = seconds };
    private static BatchItemResult Failed(Job job, string? error, double seconds, bool deduplicated = false) => new() { Index = job.Index, Kind = job.Kind, Inputs = job.Inputs, Outputs = job.Outputs, Error = error, Deduplicated = deduplicated, Seconds = seconds };
    private static string Name(string path) => Sanitize(Path.GetFileNameWithoutExtension(path));
    private static string Extension(string path) => string.IsNullOrEmpty(Path.GetExtension(path)) ? ".win" : Path.GetExtension(path);
    private static string Key(params object[] values) => string.Join("|", values.Select(value => value?.ToString()?.Replace("|", "||", StringComparison.Ordinal) ?? string.Empty));
    private static string UniquePath(string candidate, ISet<string> used) => UniqueName(candidate, used);
    private static string UniqueName(string candidate, ISet<string> used)
    {
        var directory = Path.GetDirectoryName(candidate) ?? string.Empty;
        var stem = Path.GetFileNameWithoutExtension(candidate);
        var extension = Path.GetExtension(candidate);
        var value = candidate;
        for (var suffix = 2; File.Exists(value) || Directory.Exists(value) || !used.Add(value); suffix++) value = Path.Combine(directory, $"{stem}_{suffix}{extension}");
        return value;
    }
    private static string Sanitize(string value) => string.Concat(value.Select(character => Path.GetInvalidFileNameChars().Contains(character) ? '_' : character)).Trim(' ', '.', '_');
    private static string[] CopyOutputs(string[] source, string[] target)
    {
        if (source.Length != target.Length) throw new InvalidOperationException("Cannot duplicate batch result: source output count mismatch.");
        foreach (var (from, to) in source.Zip(target))
        {
            File.Copy(from, to, false);
        }
        return [.. target];
    }
    private static void DeleteFiles(IEnumerable<string> paths, ToolPaths? archives, bool cancelled)
    {
        foreach (var path in paths)
        {
            var staged = archives?.IsStaged(path) == true;
            if (!staged && !cancelled) continue;
            // If an unfinished file cannot be removed from staging, stop before committing the archive.
            try { File.Delete(path); }
            catch (Exception exception) when (!staged && exception is IOException or UnauthorizedAccessException)
            {
                G3MLib.Modding.Logging.LogService.Warning($"Could not delete the unfinished output {path}.");
            }
        }
    }

    private static void DeleteDirectory(string? path)
    {
        try { if (!string.IsNullOrWhiteSpace(path) && Directory.Exists(path)) Directory.Delete(path, true); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            G3MLib.Modding.Logging.LogService.Warning($"Could not delete the temporary folder {path}.");
        }
    }
}
