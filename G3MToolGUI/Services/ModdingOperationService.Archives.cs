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
        () =>
        {
            if (request.KeyPath.Length != 0) return ApkPackage.KeyPem(request.KeyPath, request.KeyPassword, request.KeyAlias);
            LogService.Warning(ToolPaths.LocalKeyWarning);
            return ToolPaths.LocalSigningKey();
        },
        _interaction?.Choose is { } choose ? entries => choose(entries) ?? throw new OperationCanceledException() : null,
        cancellationToken);

    private static ModdingOperationRequest Resolve(ModdingOperationRequest request, ToolPaths paths)
    {
        var operation = request.Operation;
        if (operation is ModdingOperation.RunProgram or ModdingOperation.RunXDelta) return request;
        var xdelta = operation is ModdingOperation.CreateXDelta or ModdingOperation.ApplyXDelta;
        static string Optional(string path, Func<string, string> resolve) => path.Length == 0 ? path : resolve(path);

        var original = Optional(request.OriginalPath, xdelta ? paths.Raw : paths.Data);
        var primary = Optional(request.PrimaryPath, operation switch
        {
            ModdingOperation.MergePatches => paths.DataOutput,
            ModdingOperation.BatchMerge => paths.FolderOutput,
            ModdingOperation.RunScript or ModdingOperation.CreateXDelta or ModdingOperation.ApplyXDelta => paths.Raw,
            // A .zip that exists is a patch, also a broken one.
            ModdingOperation.Inspect => path => File.Exists(path) && IsPatchExtension(Path.GetExtension(path)) ? path : paths.Data(path),
            _ => paths.Patch
        });
        IReadOnlyList<string> inputs = operation switch
        {
            // The first argument of a script is its input folder.
            ModdingOperation.RunScript => [.. request.InputPaths.Select((argument, index) => index == 0 && ArchivePaths.IsArchivePath(argument) ? paths.Folder(argument) : argument)],
            ModdingOperation.BatchMerge => [.. request.InputPaths.Select(set => string.Join(',', set.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(paths.Patch)))],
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
            OriginalPath = original,
            PrimaryPath = primary,
            InputPaths = inputs,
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
