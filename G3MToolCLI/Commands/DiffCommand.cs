using System.CommandLine;
using G3MToolCLI.Services.Application;
using System.Text.Json;
using G3MToolCLI.Utils;

namespace G3MToolCLI.Commands;

public static class DiffCommand
{
    private static readonly JsonSerializerOptions s_compactJsonOptions = new()
    {
        WriteIndented = false
    };
    private static readonly string[] s_standardReportWarnings = ["standard mode omits unified text/code/JSON hunks; use --full for full changed-file diffs"];

    public static Command Create()
    {
        var command = new Command("diff", "Compare data files or .g3mpatch files and write a Markdown report.\n  Standard mode writes summaries and changed file lists. --full adds unified text/code/JSON diffs and deeper TPI/asset-order details.\n  Usage: diff <file1> <file2> [output-dir] [--full] [--cache <dir>]");
        var file1Arg = new Argument<FileInfo>("file1") { Description = "First file (data file or .g3mpatch)" };
        var file2Arg = new Argument<FileInfo>("file2") { Description = "Second file (data file or .g3mpatch)" };
        var outputArg = new Argument<DirectoryInfo?>("output") { DefaultValueFactory = _ => null, Description = "Output directory for diff report. Default: <executable>/diff" };
        var fullOption = new Option<bool>("--full") { Description = "Generate full text/code/JSON diffs plus deeper TPI, reference, and asset-order details. Slower and larger." };
        var cacheOption = new Option<DirectoryInfo?>("--cache") { Description = "Read and write reusable .g3mcache analysis files in this directory." };
        command.Add(file1Arg);
        command.Add(file2Arg);
        command.Add(outputArg);
        command.Add(fullOption);
        command.Add(cacheOption);
        command.SetAction(async parseResult =>
        {
            using var paths = CliPaths.Create();
            using var shown = paths.ShowTypedPaths();
            var file1 = new FileInfo(paths.Patch(parseResult.GetRequiredValue(file1Arg).ToString()));
            var file2 = new FileInfo(paths.Patch(parseResult.GetRequiredValue(file2Arg).ToString()));
            var output = parseResult.GetValue(outputArg);
            var full = parseResult.GetValue(fullOption);
            var cacheDir = parseResult.GetValue(cacheOption);
            var timestamp = DateTime.Now.ToString("yyyyMMdd_HHmmss", System.Globalization.CultureInfo.InvariantCulture);
            var defaultOutputDir = Path.Combine(PlatformUtil.GetExecutableDirectory(), "diff");
            var outputDir = output is null ? defaultOutputDir : Path.GetFullPath(paths.FolderOutput(output.ToString()));
            // Two runs in the same second must not write the same report.
            var outputPath = Path.Combine(outputDir, "diff_" + timestamp + ".md");
            for (var copy = 2; File.Exists(outputPath); copy++) outputPath = Path.Combine(outputDir, $"diff_{timestamp}_{copy}.md");
            if (!Program.JsonOutput)
            {
                Console.WriteLine("Comparing files...");
                Console.WriteLine("  File 1: " + file1.FullName);
                Console.WriteLine("  File 2: " + file2.FullName);
                Console.WriteLine("  Output: " + outputPath);
            }
            var result = await DiffService.CompareAsync(file1.FullName, file2.FullName, outputPath, full ? DiffReportMode.Full : DiffReportMode.Standard, G3MCacheOptions.FromDirectory(cacheDir?.FullName), Program.Cancellation);
            if (result.Success)
            {
                await paths.CommitAsync();
                if (Program.JsonOutput)
                {
                    WriteJson(new
                    {
                        success = true,
                        command = "diff",
                        mode = result.Mode,
                        file1 = file1.FullName,
                        file2 = file2.FullName,
                        output = result.OutputPath,
                        differences = result.DifferenceCount,
                        changed = result.TotalChanged,
                        @new = result.TotalNew,
                        deleted = result.TotalDeleted,
                        textDiffs = result.TextDiffCount,
                        byType = result.ByType,
                        warnings = full || result.DifferenceCount == 0 ? [] : s_standardReportWarnings
                    });
                }
                else
                {
                    Console.WriteLine("Diff report created: " + outputPath);
                    Console.WriteLine($"  Differences: {result.DifferenceCount}");
                    Console.WriteLine(full ? "  Mode: full" : "  Mode: standard (use --full for unified text/code/JSON diffs)");
                }
            }
            else
            {
                if (Program.JsonOutput)
                {
                    WriteJson(new
                    {
                        success = false,
                        command = "diff",
                        error = result.Error
                    });
                }
                else
                {
                    await Console.Error.WriteLineAsync("Error: " + result.Error);
                }
                Environment.ExitCode = 1;
            }
        });
        return command;
    }

    private static void WriteJson<T>(T value)
    {
        Console.WriteLine(JsonSerializer.Serialize(value, s_compactJsonOptions));
    }
}
