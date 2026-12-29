using System.CommandLine;
using G3MToolCLI.Services.Application;
using System.IO.Compression;
using G3MLib.DataFile;
using G3MToolCLI.Services.Execution;

namespace G3MToolCLI.Commands;

public static class InfoCommand
{
    private static bool IsPatchExtension(string? extension)
    {
        var text = extension?.ToLowerInvariant();
        if (text is ".g3mpatch" or ".zip")
        {
            return true;
        }
        return false;
    }

    public static Command Create()
    {
        var command = new Command("info", "Show metadata for a data file or .g3mpatch.\n  Usage: info <target> [--cache <dir>]\n  Without -v: counts, GeneralInfo, and short breakdowns\n  With -v: full per-resource listing");
        var targetArg = new Argument<FileInfo>("target") { Description = "Path to data file (.win/.ios/.droid/.unx) or .g3mpatch" };
        var verboseOption = new Option<bool>("--verbose", ["-v"]) { Description = "Show full per-resource listing" };
        var cacheOption = new Option<DirectoryInfo?>("--cache") { Description = "Read and write reusable .g3mcache info analysis in this directory." };
        command.Add(targetArg);
        command.Add(verboseOption);
        command.Add(cacheOption);
        command.SetAction(async parseResult =>
        {
            using var paths = CliPaths.Create();
            using var shown = paths.ShowTypedPaths();
            var typed = parseResult.GetRequiredValue(targetArg).ToString();
            // A .zip that exists is a patch, also a broken one whose content is listed.
            var target = new FileInfo(File.Exists(typed) && IsPatchExtension(Path.GetExtension(typed)) ? typed : paths.Data(typed));
            var verbose = parseResult.GetValue(verboseOption);
            var cacheDir = parseResult.GetValue(cacheOption);
            var jsonOutput = Program.JsonOutput;
            var cacheOptions = G3MCacheOptions.FromDirectory(cacheDir?.FullName);
            if (target.Exists && XDeltaFile.IsVcdiff(target.FullName))
            {
                InfoPrinter.PrintXDelta(target.FullName, jsonOutput, Console.Out);
            }
            else if (IsPatchExtension(Path.GetExtension(target.FullName)))
            {
                await ShowPatchInfoAsync(target.FullName, verbose, jsonOutput);
            }
            else
            {
                await ShowDataFileInfoAsync(target.FullName, verbose, jsonOutput, cacheOptions);
            }
        });
        return command;
    }

    private static async Task ShowDataFileInfoAsync(string path, bool verbose, bool jsonOutput, G3MCacheOptions? cacheOptions)
    {
        try
        {
            if (!verbose)
            {
                var cached = G3MCacheService.TryReadDataInfoSnapshot(path, cacheOptions);
                if (cached != null)
                {
                    InfoPrinter.PrintSnapshot(cached, jsonOutput, Console.Out);
                    return;
                }
            }
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1048576, FileOptions.SequentialScan);
            using var data = await GameMakerIO.ReadAsync(stream, cancellationToken: Program.Cancellation);
            if (!verbose)
            {
                await G3MCacheService.WriteDataInfoCacheAsync(path, G3MCacheService.BuildInfoSnapshot(path, data), cacheOptions);
            }
            InfoPrinter.PrintDataFile(path, data, verbose, jsonOutput, Console.Out);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await Console.Error.WriteLineAsync("Error reading data file: " + ex.Message);
            Environment.ExitCode = 1;
        }
    }

    private static async Task ShowPatchInfoAsync(string path, bool verbose, bool jsonOutput)
    {
        var result = await PatchService.ValidatePatchAsync(path, null, null, Program.Cancellation);
        if (!result.Success || result.Manifest == null)
        {
            if (jsonOutput)
            {
                // Plain text would break a JSON consumer, so a patch without a readable manifest is an error here.
                PatchCommand.WriteErrorJsonOrText("info", result.Error);
                Environment.ExitCode = 1;
                return;
            }
            await ShowArchiveInfoAsync(path, result.Error, verbose);
            return;
        }
        InfoPrinter.PrintPatch(path, result.Manifest, verbose, jsonOutput, Console.Out);
    }

    // A patch whose manifest cannot be read may still be a zip archive: list what it holds.
    private static async Task ShowArchiveInfoAsync(string path, string? warning, bool verbose)
    {
        Console.WriteLine("Warning: " + warning);
        Console.WriteLine("Attempting to show basic patch information...");
        Console.WriteLine();
        try
        {
            using var zipStream = new FileStream(path, FileMode.Open, FileAccess.Read);
            using var archive = new ZipArchive(zipStream, ZipArchiveMode.Read);
            List<string> entries = [.. archive.Entries.Select(e => e.FullName)];
            List<string> folders = [.. (from e in entries
                                    select e.Split('/')[0] into f
                                    where !string.IsNullOrEmpty(f)
                                    select f).Distinct()];
            Console.WriteLine("Patch File: " + Path.GetFileName(path));
            Console.WriteLine($"Size: {new FileInfo(path).Length:N0} bytes");
            Console.WriteLine($"Entries: {entries.Count}");
            Console.WriteLine("Detected folders: " + string.Join(", ", folders));
            if (!verbose)
            {
                return;
            }
            Console.WriteLine();
            Console.WriteLine("Patch contents:");
            foreach (var entry in entries.Take(50))
            {
                Console.WriteLine("  " + entry);
            }
            if (entries.Count > 50)
            {
                Console.WriteLine($"  ... and {entries.Count - 50} more");
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await Console.Error.WriteLineAsync("Failed to read patch file: " + ex.Message);
            Environment.ExitCode = 1;
        }
    }
}
