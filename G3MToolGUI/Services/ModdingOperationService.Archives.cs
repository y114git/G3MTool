using G3MLib.Modding.Logging;
using G3MLib.Packages;
using G3MToolCLI.Services.Application;
using G3MToolCLI.Services.Execution;

namespace G3MToolGUI.Services;

// Paths into archives and APKs are turned into temporary files before an operation runs and written back after it.
public sealed partial class ModdingOperationService
{
    private Func<string, string>? _shown;

    private ToolPaths CreatePaths(ModdingOperationRequest request, CancellationToken cancellationToken) => new(
        name => _interaction?.Password?.Invoke(name),
        paths =>
        {
            if (request.KeyPath.Length != 0)
                return paths.KeyPem(request.KeyPath, request.KeyPassword, request.KeyAlias, null, alias => _interaction?.Password?.Invoke("key " + alias));
            LogService.Warning(ToolPaths.LocalKeyWarning);
            return ToolPaths.LocalSigningKey();
        },
        _interaction?.Choose is { } choose ? entries => choose(entries) ?? throw new OperationCanceledException() : null,
        cancellationToken);

    private static ModdingOperationRequest Resolve(ModdingOperationRequest request, ToolPaths paths)
    {
        var operation = request.Operation;
        ToolPaths.RequireDiskPath(request.CacheDirectory, "The cache folder");
        ToolPaths.RequireDiskPath(request.XDeltaPath, "The xdelta program");
        if (operation == ModdingOperation.RunProgram) return request;
        if (operation == ModdingOperation.RunXDelta) return new() { Operation = operation, InputPaths = paths.XDeltaArguments([.. request.InputPaths]), XDeltaPath = request.XDeltaPath };
        var xdelta = operation is ModdingOperation.CreateXDelta or ModdingOperation.ApplyXDelta;
        static string Optional(string path, Func<string, string> resolve) => path.Length == 0 ? path : resolve(path);

        var original = Optional(request.OriginalPath, xdelta ? paths.Raw : paths.Data);
        var primary = Optional(request.PrimaryPath, operation switch
        {
            ModdingOperation.ValidatePatch => paths.Raw,
            ModdingOperation.MergePatches => paths.DataOutput,
            ModdingOperation.BatchMerge => paths.FolderOutput,
            ModdingOperation.RunScript or ModdingOperation.CreateXDelta or ModdingOperation.ApplyXDelta => paths.Raw,
            _ => paths.Patch
        });
        IReadOnlyList<string> inputs = operation switch
        {
            // The first argument of a script is its input folder.
            ModdingOperation.RunScript => [.. request.InputPaths.Select((argument, index) => index == 0 && ArchivePaths.IsArchivePath(argument) ? paths.Folder(argument) : argument)],
            // Batch inputs are opened job by job, so that one that cannot be is one failed job.
            ModdingOperation.BatchCreate or ModdingOperation.BatchApply or ModdingOperation.BatchMerge => request.InputPaths,
            _ => [.. request.InputPaths.Select(paths.Patch)]
        };
        var output = Optional(request.OutputPath, operation switch
        {
            ModdingOperation.ApplyPatch or ModdingOperation.ApplyXDelta => paths.DataOutput,
            ModdingOperation.BatchCreate or ModdingOperation.BatchApply or ModdingOperation.BatchMerge => paths.FolderOutput,
            ModdingOperation.RunScript => path => ScriptOutputTarget.IsFolder(path) ? paths.FolderOutput(path) : paths.DataOutput(path),
            _ => paths.FileOutput
        });
        // These would otherwise go next to the data file, which for an archive is a temporary folder.
        if (operation == ModdingOperation.MergePatches && output.Length == 0 && primary.Length == 0)
            output = ToolPaths.MergeBesideArchive(request.OriginalPath) ?? output;
        if (operation == ModdingOperation.RunScript && output.Length == 0 && ToolPaths.BesideArchive(request.OriginalPath, ".") is { } beside)
            output = Path.GetDirectoryName(beside) ?? output;
        return new()
        {
            Operation = operation,
            // A trailing comma or blank entry in a set line is not a patch; the CLI keeps its stricter parsing.
            MergeSets = operation != ModdingOperation.BatchMerge ? [] :
                [.. request.InputPaths.Select(line => (IReadOnlyList<string>)[.. ArchivePaths.SplitList(line).Where(item => item.Length != 0)]).Where(set => set.Count != 0)],
            OriginalPath = original,
            PrimaryPath = primary,
            InputPaths = inputs,
            OpenInput = paths.Patch,
            OutputPath = output,
            CacheDirectory = request.CacheDirectory,
            XDeltaPath = request.XDeltaPath,
            TimeLimit = request.TimeLimit,
            ReportPath = Optional(request.ReportPath, paths.FileOutput),
            UseCodeMerge = request.UseCodeMerge,
            UsePropertyMerge = request.UsePropertyMerge,
            UseSequentialMerge = request.UseSequentialMerge,
            IncludeXDeltaFallback = request.IncludeXDeltaFallback,
            CreateXDelta = request.CreateXDelta,
            ContinueOnError = request.ContinueOnError,
            FullReport = request.FullReport,
            FullListing = request.FullListing
        };
    }

    private string Shown(string text) => _shown?.Invoke(text) ?? text;
}
