using System.Diagnostics;
using System.IO.Compression;
using System.Text.Json;
using G3MLib.DataFile;
using G3MLib.DataFile.Models;

namespace G3MToolCLI.Tests;

public sealed partial class CliProcessTests
{
    [Fact]
    public async Task RelativeScriptPathsSupportNestedScriptsAndRejectEscapes()
    {
        var directory = Directory.CreateTempSubdirectory("g3mtool-nested-").FullName;
        try
        {
            var parent = Path.Combine(directory, "parent.csx");
            var child = Path.Combine(directory, "child.csx");
            var marker = Path.Combine(directory, "marker.txt");
            await File.WriteAllTextAsync(parent, "RunUMTScript(\"child.csx\");", TestContext.Current.CancellationToken);
            await File.WriteAllTextAsync(child, "File.WriteAllText(Path.Combine(Path.GetDirectoryName(ScriptPath), \"marker.txt\"), \"ok\");", TestContext.Current.CancellationToken);
            var result = await RunToolInDirectoryAsync(directory, "execute", "parent.csx");
            Assert.True(result.ExitCode == 0, result.StandardError);
            Assert.Equal("ok", await File.ReadAllTextAsync(marker, TestContext.Current.CancellationToken));
            await File.WriteAllTextAsync(parent, "RunUMTScript(\"../outside.csx\");", TestContext.Current.CancellationToken);
            result = await RunToolInDirectoryAsync(directory, "execute", "parent.csx");
            Assert.NotEqual(0, result.ExitCode);
            Assert.Contains("escapes the script directory", result.StandardError, StringComparison.Ordinal);
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public async Task ArchivePathsAreReadAndWrittenBackWithoutShowingPasswords()
    {
        var directory = Directory.CreateTempSubdirectory("g3mtool-archives-").FullName;
        try
        {
            var original = Path.Combine(directory, "data.win");
            var modified = Path.Combine(directory, "modified.win");
            CreateRoomDataFile(original);
            ModifyDataFile(original, modified, data => data.Rooms[1].Width = 123);
            var locked = Path.Combine(directory, "locked.zip");
            await using (var zip = new ICSharpCode.SharpZipLib.Zip.ZipOutputStream(File.Create(locked)) { Password = "s3 cr(e)t" })
            {
                await zip.PutNextEntryAsync(new ICSharpCode.SharpZipLib.Zip.ZipEntry("folder/data.win") { AESKeySize = 256 }, TestContext.Current.CancellationToken);
                await zip.WriteAsync(await File.ReadAllBytesAsync(original, TestContext.Current.CancellationToken), TestContext.Current.CancellationToken);
                await zip.CloseEntryAsync(TestContext.Current.CancellationToken);
            }
            var patch = Path.Combine(directory, "change.g3mpatch");
            var source = locked + "(s3 cr(e)t)";
            var result = await RunToolAsync("--json", "patch", "create", source, modified, patch);
            Assert.True(result.ExitCode == 0, result.StandardError);
            Assert.DoesNotContain("s3 cr", result.StandardOutput + result.StandardError, StringComparison.Ordinal);
            var output = Path.Combine(directory, "out.zip") + "/game/data.win";
            result = await RunToolAsync("--json", "patch", "apply", source, patch, output);
            Assert.True(result.ExitCode == 0, result.StandardError + result.StandardOutput);
            Assert.Contains("out.zip/game/data.win", result.StandardOutput, StringComparison.Ordinal);
            result = await RunToolAsync("info", output);
            Assert.True(result.ExitCode == 0, result.StandardError);
            foreach (var (path, message) in new[] { (locked + "(wr0ng)", "Incorrect archive password"), (locked + "/folder/data.win", "archive.zip(password)") })
            {
                result = await RunToolAsync("info", path);
                Assert.NotEqual(0, result.ExitCode);
                Assert.Contains(message, result.StandardError, StringComparison.Ordinal);
                Assert.DoesNotContain("wr0ng", result.StandardError, StringComparison.Ordinal);
            }
            // With no output named, the merged patch goes beside the archive, not into the temporary folder.
            result = await RunToolAsync("patch", "merge", source, patch, patch);
            Assert.True(result.ExitCode == 0, result.StandardError + result.StandardOutput);
            Assert.Single(Directory.GetFiles(directory, "merged_*.g3mpatch"));
            result = await RunToolAsync("patch", "apply", original, patch, source + "/folder/data.win");
            Assert.NotEqual(0, result.ExitCode);
            Assert.DoesNotContain("s3 cr", result.StandardOutput + result.StandardError, StringComparison.Ordinal);
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BatchMergeReservesDataPatchAndReportPaths(bool keepPatch)
    {
        var directory = Directory.CreateTempSubdirectory("g3mtool-merge-outputs-").FullName;
        try
        {
            var original = Path.Combine(directory, "original.win");
            var first = Path.Combine(directory, "first.win");
            var second = Path.Combine(directory, "second.win");
            var patch = Path.Combine(directory, "change.g3mpatch");
            var dataDirectory = Path.Combine(directory, "data");
            var patchDirectory = Path.Combine(directory, "patches");
            Directory.CreateDirectory(dataDirectory);
            Directory.CreateDirectory(patchDirectory);
            CreateRoomDataFile(original);
            ModifyDataFile(original, first, data => data.Rooms[1].Width = 123);
            ModifyDataFile(original, second, data => data.Rooms[2].Height = 456);
            Assert.Equal(0, (await RunToolAsync("patch", "create", original, first, patch)).ExitCode);
            var secondPatch = Path.Combine(directory, "other.g3mpatch");
            Assert.Equal(0, (await RunToolAsync("patch", "create", original, second, secondPatch)).ExitCode);
            var reportDirectory = keepPatch ? patchDirectory : dataDirectory;
            var reservedReport = Path.Combine(reportDirectory, "merge_001_change_other.merge_log.md");
            await File.WriteAllTextAsync(reservedReport, "previous report", TestContext.Current.CancellationToken);
            var reservedData = Path.Combine(dataDirectory, "merge_001_change_other_2.win");
            Directory.CreateDirectory(reservedData);
            string[] args = ["--json", "patch", "batch", "merge", original, patch + "," + secondPatch, patch + "," + secondPatch, "--apply", dataDirectory, "--report"];
            if (keepPatch) args = [.. args, "--out", patchDirectory];
            var saved = new Dictionary<string, byte[]>();
            for (var run = 0; run < 2; run++)
            {
                var result = await RunToolAsync(args);
                Assert.True(result.ExitCode == 0, result.StandardError + result.StandardOutput);
                using var json = JsonDocument.Parse(result.StandardOutput);
                Assert.Equal(1, json.RootElement.GetProperty("deduplicated").GetInt32());
                foreach (var item in json.RootElement.GetProperty("items").EnumerateArray())
                {
                    string[] outputs = [.. item.GetProperty("outputs").EnumerateArray().Select(value => value.GetString()!)];
                    Assert.Equal(keepPatch ? 3 : 2, outputs.Length);
                    using var data = ReadDataFile(outputs[0]);
                    Assert.Equal(123u, data.Rooms[1].Width);
                    Assert.Equal(456u, data.Rooms[2].Height);
                    Assert.Equal(reportDirectory, Path.GetDirectoryName(outputs[^1]));
                    foreach (var output in outputs)
                    {
                        Assert.False(saved.ContainsKey(output), "Previous output was reused: " + output);
                        saved.Add(output, await File.ReadAllBytesAsync(output, TestContext.Current.CancellationToken));
                    }
                }
                foreach (var entry in saved) Assert.Equal(entry.Value, await File.ReadAllBytesAsync(entry.Key, TestContext.Current.CancellationToken));
            }
            Assert.Equal("previous report", await File.ReadAllTextAsync(reservedReport, TestContext.Current.CancellationToken));
            Assert.True(Directory.Exists(reservedData));
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public async Task BatchScriptsUseTheirOwnFilesAndPreservePreviousOutputs()
    {
        var directory = Directory.CreateTempSubdirectory("g3mtool-batch-scripts-").FullName;
        try
        {
            var original = Path.Combine(directory, "original.win");
            var output = Path.Combine(directory, "output");
            CreateRoomDataFile(original);
            var scripts = new string[2];
            for (var i = 0; i < 2; i++)
            {
                var folder = Path.Combine(directory, i.ToString(System.Globalization.CultureInfo.InvariantCulture));
                Directory.CreateDirectory(folder);
                scripts[i] = Path.Combine(folder, "change.csx");
                await File.WriteAllTextAsync(scripts[i], "Data.Rooms[1].Width = uint.Parse(File.ReadAllText(Path.Combine(Path.GetDirectoryName(ScriptPath), \"width.txt\")));", TestContext.Current.CancellationToken);
                await File.WriteAllTextAsync(Path.Combine(folder, "width.txt"), (100 + i).ToString(System.Globalization.CultureInfo.InvariantCulture), TestContext.Current.CancellationToken);
            }
            for (var i = 0; i < 2; i++)
            {
                var result = await RunToolAsync("patch", "batch", "apply", original, scripts[0], scripts[1], "--out-dir", output);
                Assert.True(result.ExitCode == 0, result.StandardError + result.StandardOutput);
            }
            var outputs = Directory.GetFiles(output, "*.win");
            Assert.Equal(4, outputs.Length);
            var widths = outputs.Select(path => { using var data = ReadDataFile(path); return data.Rooms[1].Width; }).Order().ToArray();
            Assert.Equal(new uint[] { 100, 100, 101, 101 }, widths);
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public async Task InteractiveModeExitsWhenInputCloses()
    {
        ProcessStartInfo startInfo = new(ToolPath)
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            CreateNoWindow = true
        };
        using var process = Process.Start(startInfo)!;
        var output = process.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
        process.StandardInput.Close();
        try
        {
            await process.WaitForExitAsync(TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
            Assert.Equal(0, process.ExitCode);
            Assert.Contains("G3MTool", await output, StringComparison.Ordinal);
        }
        finally
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
        }
    }

    [Fact]
    public async Task ScriptInputsWorkInPatchAndBatchCommands()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"G3MToolTests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            var original = Path.Combine(directory, "original.win");
            var script = Path.Combine(directory, "change.csx");
            var output = Path.Combine(directory, "output.win");
            using (var data = GameMakerData.CreateNew2026LTS())
            using (var stream = File.Create(original))
                await GameMakerIO.WriteAsync(stream, data, cancellationToken: TestContext.Current.CancellationToken);
            await File.WriteAllTextAsync(script, "Data.GeneralInfo.LastObj = 321;", TestContext.Current.CancellationToken);
            string[][] commands =
            [
                ["patch", "apply", original, script, output],
                ["patch", "batch", "create", original, script, "--out-dir", Path.Combine(directory, "create")],
                ["patch", "batch", "apply", original, script, "--out-dir", Path.Combine(directory, "apply")],
                ["patch", "merge", original, script, output, "--apply", Path.Combine(directory, "merged.win")],
                ["patch", "batch", "merge", original, script + "," + output, "--apply", Path.Combine(directory, "merge")]
            ];
            foreach (var command in commands)
            {
                var result = await RunToolAsync(command);
                Assert.True(result.ExitCode == 0, result.StandardError + result.StandardOutput);
            }
            using var applied = ReadDataFile(output);
            Assert.Equal(321u, applied.GeneralInfo.LastObj);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact("CliProcessTests.cs", 13)]
    public async Task CliVersionInfoAndPatchCommandsRoundTripData()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"G3MToolTests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            var originalPath = Path.Combine(directory, "original.win");
            var modifiedPath = Path.Combine(directory, "modified.win");
            var patchPath = Path.Combine(directory, "change.g3mpatch");
            var outputPath = Path.Combine(directory, "output.win");
            using (var original = GameMakerData.CreateNew2026LTS())
            using (var stream = File.Create(originalPath))
            {
                await GameMakerIO.WriteAsync(stream, original, cancellationToken: TestContext.Current.CancellationToken);
            }
            using (var stream = File.OpenRead(originalPath))
            using (var modified = await GameMakerIO.ReadAsync(stream, null, cancellationToken: TestContext.Current.CancellationToken))
            {
                modified.GeneralInfo.DisplayName = modified.Strings.MakeString("CLI coverage");
                using var output = File.Create(modifiedPath);
                await GameMakerIO.WriteAsync(output, modified, cancellationToken: TestContext.Current.CancellationToken);
            }

            var version = await RunToolAsync("--version");
            Assert.Equal(0, version.ExitCode);
            Assert.NotEmpty(version.StandardOutput.Trim());

            var info = await RunToolAsync("--json", "info", originalPath);
            Assert.Equal(0, info.ExitCode);
            using (var document = JsonDocument.Parse(info.StandardOutput))
            {
                Assert.Equal(Path.GetFileName(originalPath), document.RootElement.GetProperty("File").GetString());
                Assert.Equal(17, document.RootElement.GetProperty("BytecodeVersion").GetInt32());
            }

            Assert.Equal(0, (await RunToolAsync("patch", "create", originalPath, modifiedPath, patchPath)).ExitCode);
            Assert.True(File.Exists(patchPath));
            Assert.Equal(0, (await RunToolAsync("patch", "validate", patchPath, "--data", originalPath)).ExitCode);
            Assert.Equal(0, (await RunToolAsync("patch", "apply", originalPath, patchPath, outputPath)).ExitCode);

            using var resultStream = File.OpenRead(outputPath);
            using var result = await GameMakerIO.ReadAsync(resultStream, null, cancellationToken: TestContext.Current.CancellationToken);
            Assert.Equal("CLI coverage", result.GeneralInfo.DisplayName.Content);
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [Fact("CliProcessTests.cs", 68)]
    public async Task CliReportsMissingDataFilesWithFailureExitCode()
    {
        var missingPath = Path.Combine(Path.GetTempPath(), $"missing-{Guid.NewGuid():N}.win");

        var result = await RunToolAsync("info", missingPath);

        Assert.NotEqual(0, result.ExitCode);
        var output = result.StandardOutput + result.StandardError;
        Assert.Contains("Error reading data file", output, StringComparison.Ordinal);
        Assert.Contains(Path.GetFileName(missingPath), output, StringComparison.Ordinal);
    }

    [Fact("CliProcessTests.cs", 80)]
    public async Task CliMergeAndBatchCommandsCombineIndependentChanges()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"G3MToolTests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            var originalPath = Path.Combine(directory, "original.win");
            var firstPath = Path.Combine(directory, "first.win");
            var secondPath = Path.Combine(directory, "second.win");
            var firstPatchPath = Path.Combine(directory, "first.g3mpatch");
            var secondPatchPath = Path.Combine(directory, "second.g3mpatch");
            var mergedPath = Path.Combine(directory, "merged.win");
            var mergedPatchPath = Path.Combine(directory, "merged.g3mpatch");
            var mergeReportPath = Path.Combine(directory, "merged.md");
            var batchCreateDirectory = Path.Combine(directory, "batch-create");
            var batchApplyDirectory = Path.Combine(directory, "batch-apply");
            var batchMergeDataDirectory = Path.Combine(directory, "batch-merge-data");
            var batchMergePatchDirectory = Path.Combine(directory, "batch-merge-patches");
            CreateRoomDataFile(originalPath);
            ModifyDataFile(originalPath, firstPath, data => data.Rooms.ByName("room_first").Width = 111u);
            ModifyDataFile(originalPath, secondPath, data => data.Rooms.ByName("room_second").Height = 222u);

            Assert.Equal(0, (await RunToolAsync("patch", "create", originalPath, firstPath, firstPatchPath)).ExitCode);
            Assert.Equal(0, (await RunToolAsync("patch", "create", originalPath, secondPath, secondPatchPath)).ExitCode);
            Assert.Equal(0, (await RunToolAsync("patch", "merge", originalPath, firstPatchPath, secondPatchPath, "--apply", mergedPath, "--out", mergedPatchPath, "--report", mergeReportPath)).ExitCode);
            Assert.True(File.Exists(mergedPatchPath));
            Assert.True(File.Exists(mergeReportPath));
            using (var merged = ReadDataFile(mergedPath))
            {
                Assert.Equal(111u, merged.Rooms.ByName("room_first").Width);
                Assert.Equal(222u, merged.Rooms.ByName("room_second").Height);
            }

            Assert.Equal(0, (await RunToolAsync("patch", "batch", "create", originalPath, firstPath, secondPath, "--out-dir", batchCreateDirectory)).ExitCode);
            string[] batchPatches = [.. Directory.EnumerateFiles(batchCreateDirectory, "*.g3mpatch").OrderBy(path => path, StringComparer.Ordinal)];
            Assert.Equal(2, batchPatches.Length);
            Assert.Equal(0, (await RunToolAsync("patch", "batch", "apply", originalPath, batchPatches[0], batchPatches[1], "--out-dir", batchApplyDirectory)).ExitCode);
            Assert.Equal(2, Directory.EnumerateFiles(batchApplyDirectory, "*.win").Count());

            var mergeSet = string.Join(',', firstPatchPath, secondPatchPath);
            Assert.Equal(0, (await RunToolAsync("patch", "batch", "merge", originalPath, mergeSet, "--apply", batchMergeDataDirectory, "--out", batchMergePatchDirectory, "--report")).ExitCode);
            Assert.Single(Directory.EnumerateFiles(batchMergeDataDirectory, "*.win"));
            Assert.Single(Directory.EnumerateFiles(batchMergePatchDirectory, "*.g3mpatch"));
            Assert.Single(Directory.EnumerateFiles(batchMergePatchDirectory, "*.merge_log.md"));
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [Fact("CliProcessTests.cs", 134)]
    public async Task CliDiffAndExecuteCommandsExposeProcessResults()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"G3MToolTests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            var originalPath = Path.Combine(directory, "original.win");
            var modifiedPath = Path.Combine(directory, "modified.win");
            var diffDirectory = Path.Combine(directory, "diff");
            CreateRoomDataFile(originalPath);
            ModifyDataFile(originalPath, modifiedPath, data => data.Rooms.ByName("room_first").Width = 333u);

            var diff = await RunToolAsync("--json", "diff", originalPath, modifiedPath, diffDirectory, "--full");
            Assert.Equal(0, diff.ExitCode);
            using (var document = JsonDocument.Parse(diff.StandardOutput))
            {
                Assert.True(File.Exists(document.RootElement.GetProperty("output").GetString()));
                Assert.True(document.RootElement.GetProperty("differences").GetInt32() > 0);
            }

            var execute = await RunToolAsync("execute", ToolPath, "--", "--version");
            Assert.Equal(0, execute.ExitCode);
            Assert.NotEmpty(execute.StandardOutput.Trim());
            var xdelta = await RunToolAsync("execute", "xdelta", "--", "-V");
            Assert.Equal(0, xdelta.ExitCode);
            Assert.Contains("Xdelta version", xdelta.StandardOutput, StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CliXpatchRoundTripsArbitraryFiles(bool longPath)
    {
        var directory = Path.Combine(Path.GetTempPath(), $"G3MToolTests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            var folder = longPath ? Path.Combine(directory, new string('a', 120), new string('b', 120)) : directory;
            var originalPath = Path.Combine(directory, "original.bin");
            var modifiedPath = Path.Combine(directory, "modified.bin");
            var patchPath = Path.Combine(folder, "Łukasz 漢字", "rozdzial 1.xdelta");
            var outputPath = Path.Combine(folder, "wyjście.bin");
            await File.WriteAllBytesAsync(originalPath, [1, 2, 3, 4, 5], TestContext.Current.CancellationToken);
            await File.WriteAllBytesAsync(modifiedPath, [1, 2, 8, 4, 5, 6, 7], TestContext.Current.CancellationToken);

            var created = await RunToolAsync("xpatch", "create", originalPath, modifiedPath, patchPath);
            Assert.True(created.ExitCode == 0, created.StandardError);
            var applied = await RunToolAsync("xpatch", "apply", originalPath, patchPath, outputPath);
            Assert.True(applied.ExitCode == 0, applied.StandardError);
            Assert.Equal(await File.ReadAllBytesAsync(modifiedPath, TestContext.Current.CancellationToken), await File.ReadAllBytesAsync(outputPath, TestContext.Current.CancellationToken));
            await File.WriteAllTextAsync(outputPath, "keep", TestContext.Current.CancellationToken);
            Assert.NotEqual(0, (await RunToolAsync("xpatch", "apply", originalPath, patchPath, outputPath)).ExitCode);
            Assert.Equal("keep", await File.ReadAllTextAsync(outputPath, TestContext.Current.CancellationToken));
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [Fact]
    public async Task CancelledBatchApplyThrowsAndWritesNothing()
    {
        var directory = Directory.CreateTempSubdirectory("g3mtool-cancel-").FullName;
        try
        {
            var original = Path.Combine(directory, "original.win");
            var modified = Path.Combine(directory, "modified.win");
            var patch = Path.Combine(directory, "change.g3mpatch");
            var outputs = Path.Combine(directory, "out");
            CreateRoomDataFile(original);
            ModifyDataFile(original, modified, data => data.Rooms[1].Width = 123);
            Assert.Equal(0, (await RunToolAsync("patch", "create", original, modified, patch)).ExitCode);
            using var cancellation = new CancellationTokenSource();
            await cancellation.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => G3MToolCLI.Services.Patching.BatchPatchService.ApplyBatchAsync([patch], new Services.Patching.BatchOptions
            {
                Host = Services.Patching.CliBatchHost.Create(),
                OriginalPath = original,
                OutDir = outputs,
                CancellationToken = cancellation.Token
            }));
            Assert.Empty(Directory.GetFiles(outputs));
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public async Task CancelledBatchReturnsTheFinishedJobsWhenAsked()
    {
        var directory = Directory.CreateTempSubdirectory("g3mtool-cancel-partial-").FullName;
        try
        {
            var original = Path.Combine(directory, "original.win");
            var first = Path.Combine(directory, "first.win");
            var second = Path.Combine(directory, "second.win");
            CreateRoomDataFile(original);
            ModifyDataFile(original, first, data => data.Rooms[1].Width = 123);
            ModifyDataFile(original, second, data => data.Rooms[1].Width = 456);
            using var cancellation = new CancellationTokenSource();

            var result = await G3MToolCLI.Services.Patching.BatchPatchService.CreateBatchAsync([first, second], new Services.Patching.BatchOptions
            {
                Host = Services.Patching.CliBatchHost.Create(),
                OriginalPath = original,
                OutDir = Path.Combine(directory, "out"),
                CancellationToken = cancellation.Token,
                ReturnOnCancel = true,
                ItemFinished = _ => cancellation.Cancel()
            });

            Assert.True(result.Cancelled);
            Assert.Equal(1, result.Completed);
            Assert.Equal(2, result.Total);
            Assert.Single(Directory.GetFiles(Path.Combine(directory, "out")));
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public async Task BatchCancelledBeforeItStartsReturnsACancelledResultWhenAsked()
    {
        var directory = Directory.CreateTempSubdirectory("g3mtool-cancel-early-").FullName;
        try
        {
            var original = Path.Combine(directory, "original.win");
            var modified = Path.Combine(directory, "modified.win");
            CreateRoomDataFile(original);
            ModifyDataFile(original, modified, data => data.Rooms[1].Width = 123);
            using var cancellation = new CancellationTokenSource();
            await cancellation.CancelAsync();

            var result = await G3MToolCLI.Services.Patching.BatchPatchService.CreateBatchAsync([modified], new Services.Patching.BatchOptions
            {
                Host = Services.Patching.CliBatchHost.Create(),
                OriginalPath = original,
                OutDir = Path.Combine(directory, "out"),
                CancellationToken = cancellation.Token,
                ReturnOnCancel = true
            });

            Assert.True(result.Cancelled);
            Assert.Empty(result.Items);
            Assert.Equal(1, result.Total);
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public async Task CancelledBatchCreateThrowsAndWritesNothing()
    {
        var directory = Directory.CreateTempSubdirectory("g3mtool-cancel-").FullName;
        try
        {
            var original = Path.Combine(directory, "original.win");
            var modified = Path.Combine(directory, "modified.win");
            var outputs = Path.Combine(directory, "out");
            CreateRoomDataFile(original);
            ModifyDataFile(original, modified, data => data.Rooms[1].Width = 123);
            using var cancellation = new CancellationTokenSource();
            await cancellation.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => G3MToolCLI.Services.Patching.BatchPatchService.CreateBatchAsync([modified], new Services.Patching.BatchOptions
            {
                Host = Services.Patching.CliBatchHost.Create(),
                OriginalPath = original,
                OutDir = outputs,
                CancellationToken = cancellation.Token
            }));
            Assert.Empty(Directory.GetFiles(outputs));
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public async Task ExecuteWritesExportsToOutputDirectoryAndSavesDataOnlyForAFilePath()
    {
        var directory = Directory.CreateTempSubdirectory("g3mtool-execute-output-").FullName;
        try
        {
            var original = Path.Combine(directory, "original.win");
            var script = Path.Combine(directory, "export.csx");
            CreateRoomDataFile(original);
            await File.WriteAllTextAsync(script, "File.WriteAllText(Path.Combine(OutputDir, \"marker.txt\"), \"ok\");", TestContext.Current.CancellationToken);

            var exports = Path.Combine(directory, "exports") + Path.DirectorySeparatorChar;
            var result = await RunToolInDirectoryAsync(directory, "execute", script, "--data", original, "--output", exports);
            Assert.True(result.ExitCode == 0, result.StandardError);
            Assert.True(File.Exists(Path.Combine(exports, "marker.txt")));
            Assert.Empty(Directory.GetFiles(exports, "*.win"));

            File.Delete(Path.Combine(directory, "marker.txt"));
            result = await RunToolInDirectoryAsync(directory, "execute", script, "--data", original);
            Assert.True(result.ExitCode == 0, result.StandardError);
            Assert.True(File.Exists(Path.Combine(directory, "marker.txt")));
            Assert.Equal([original], Directory.GetFiles(directory, "*.win"));

            var saved = Path.Combine(directory, "saved", "out.win");
            result = await RunToolInDirectoryAsync(directory, "execute", script, "--data", original, "--output", saved);
            Assert.True(result.ExitCode == 0, result.StandardError);
            Assert.True(File.Exists(saved));
            Assert.True(File.Exists(Path.Combine(directory, "saved", "marker.txt")));
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public async Task ExecuteStopsAScriptAfterTheTimeout()
    {
        var directory = Directory.CreateTempSubdirectory("g3mtool-execute-timeout-").FullName;
        try
        {
            var script = Path.Combine(directory, "loop.csx");
            await File.WriteAllTextAsync(script, "while (true) ScriptMessage(\"tick\");", TestContext.Current.CancellationToken);
            var result = await RunToolInDirectoryAsync(directory, "execute", script, "--timeout", "1");
            Assert.Equal(1, result.ExitCode);
            Assert.Contains("timed out", result.StandardError, StringComparison.Ordinal);
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public async Task ExecuteRejectsScriptOnlyOptionsForProgramsAndXdelta()
    {
        foreach (var option in new[] { new[] { "--output", "x" }, ["--timeout", "5"], ["--data", "x.win"] })
        {
            var xdelta = await RunToolAsync(["execute", "xdelta", .. option, "--", "-V"]);
            Assert.Equal(1, xdelta.ExitCode);
            Assert.Contains("applies to .csx scripts only", xdelta.StandardError, StringComparison.Ordinal);
        }
        var program = await RunToolAsync("--json", "execute", ToolPath, "--timeout", "5", "--", "--version");
        Assert.Equal(1, program.ExitCode);
        using var document = JsonDocument.Parse(program.StandardOutput);
        Assert.False(document.RootElement.GetProperty("success").GetBoolean());
    }

    [Fact]
    public async Task ExecuteReportsScriptsAndProgramsAsJsonAndTreatsAPathWithoutExtensionAsAFolder()
    {
        var directory = Directory.CreateTempSubdirectory("g3mtool-execute-json-").FullName;
        try
        {
            var original = Path.Combine(directory, "original.win");
            var script = Path.Combine(directory, "export.csx");
            CreateRoomDataFile(original);
            await File.WriteAllTextAsync(script, "File.WriteAllText(Path.Combine(OutputDir, \"marker.txt\"), \"ok\");", TestContext.Current.CancellationToken);

            var result = await RunToolInDirectoryAsync(directory, "--json", "execute", script, "--data", original, "--output", "exports");
            Assert.True(result.ExitCode == 0, result.StandardError);
            using (var document = JsonDocument.Parse(result.StandardOutput))
            {
                Assert.True(document.RootElement.GetProperty("success").GetBoolean());
                Assert.Equal(JsonValueKind.Null, document.RootElement.GetProperty("saved").ValueKind);
            }
            Assert.True(File.Exists(Path.Combine(directory, "exports", "marker.txt")));

            var noOutput = await RunToolInDirectoryAsync(directory, "execute", script, "--data", original);
            Assert.Contains("not saved", noOutput.StandardError, StringComparison.Ordinal);

            var program = await RunToolAsync("--json", "execute", ToolPath, "--", "--version");
            Assert.Equal(0, program.ExitCode);
            using var programDocument = JsonDocument.Parse(program.StandardOutput);
            Assert.NotEmpty(programDocument.RootElement.GetProperty("output").GetString()!.Trim());
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public async Task XdeltaCommandsHonourJson()
    {
        var directory = Directory.CreateTempSubdirectory("g3mtool-xdelta-json-").FullName;
        try
        {
            var original = Path.Combine(directory, "a.bin");
            var modified = Path.Combine(directory, "b.bin");
            var patch = Path.Combine(directory, "a.xdelta");
            await File.WriteAllBytesAsync(original, [1, 2, 3, 4], TestContext.Current.CancellationToken);
            await File.WriteAllBytesAsync(modified, [1, 9, 3, 4, 5], TestContext.Current.CancellationToken);
            var created = await RunToolAsync("--json", "xpatch", "create", original, modified, patch);
            Assert.Equal(0, created.ExitCode);
            using (var document = JsonDocument.Parse(created.StandardOutput))
            {
                Assert.True(document.RootElement.GetProperty("success").GetBoolean());
                Assert.Equal(patch, document.RootElement.GetProperty("output").GetString());
            }
            var failed = await RunToolAsync("--json", "xpatch", "apply", original, Path.Combine(directory, "missing.xdelta"), Path.Combine(directory, "out.bin"));
            Assert.Equal(1, failed.ExitCode);
            using (var document = JsonDocument.Parse(failed.StandardOutput))
                Assert.False(document.RootElement.GetProperty("success").GetBoolean());
            var raw = await RunToolAsync("--json", "execute", "xdelta", "--", "-V");
            Assert.Equal(0, raw.ExitCode);
            using (var document = JsonDocument.Parse(raw.StandardOutput))
                Assert.Contains("Xdelta", document.RootElement.GetProperty("output").GetString(), StringComparison.Ordinal);
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public async Task BatchInputErrorsEndAsAnErrorLineNotAStackTrace()
    {
        var directory = Directory.CreateTempSubdirectory("g3mtool-batch-error-").FullName;
        try
        {
            var missing = Path.Combine(directory, "missing.win");
            var outputs = Path.Combine(directory, "out");
            var text = await RunToolAsync("patch", "batch", "apply", missing, Path.Combine(directory, "a.g3mpatch"), "--out-dir", outputs);
            Assert.Equal(1, text.ExitCode);
            Assert.Contains("Error: Original data file not found", text.StandardError, StringComparison.Ordinal);
            Assert.DoesNotContain("Unhandled exception", text.StandardError, StringComparison.Ordinal);
            var json = await RunToolAsync("--json", "patch", "batch", "create", missing, Path.Combine(directory, "b.win"), "--out-dir", outputs);
            Assert.Equal(1, json.ExitCode);
            using var document = JsonDocument.Parse(json.StandardOutput);
            Assert.False(document.RootElement.GetProperty("success").GetBoolean());
            Assert.Equal("patch batch create", document.RootElement.GetProperty("command").GetString());
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public async Task InfoReportsAnUnreadablePatchAsJsonError()
    {
        var directory = Directory.CreateTempSubdirectory("g3mtool-info-json-").FullName;
        try
        {
            var patch = Path.Combine(directory, "broken.g3mpatch");
            await File.WriteAllTextAsync(patch, "not an archive", TestContext.Current.CancellationToken);
            var result = await RunToolAsync("--json", "info", patch);
            Assert.Equal(1, result.ExitCode);
            using var document = JsonDocument.Parse(result.StandardOutput);
            Assert.False(document.RootElement.GetProperty("success").GetBoolean());
            Assert.Equal("info", document.RootElement.GetProperty("command").GetString());
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public async Task PatchCreateXdeltaSaysCreatedInTextMode()
    {
        var directory = Directory.CreateTempSubdirectory("g3mtool-create-xdelta-").FullName;
        try
        {
            var original = Path.Combine(directory, "original.win");
            var modified = Path.Combine(directory, "modified.win");
            var patch = Path.Combine(directory, "change.xdelta");
            CreateRoomDataFile(original);
            ModifyDataFile(original, modified, data => data.Rooms[1].Width = 123);
            var result = await RunToolAsync("patch", "create", original, modified, patch, "--xdelta");
            Assert.True(result.ExitCode == 0, result.StandardError);
            Assert.Contains("Patch created successfully: " + patch, result.StandardOutput, StringComparison.Ordinal);
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public async Task XpatchUsesTheRequestedPatchWhenAnAsciiNameAlsoExists()
    {
        var root = Directory.CreateTempSubdirectory("g3mtool-xpatch-");
        try
        {
            var original = Path.Combine(root.FullName, "original.bin");
            var modified = Path.Combine(root.FullName, "modified.bin");
            var output = Path.Combine(root.FullName, "output.bin");
            var patch = Path.Combine(root.CreateSubdirectory("Łukasz").FullName, "change.xdelta");
            var other = Path.Combine(root.CreateSubdirectory("Lukasz").FullName, "change.xdelta");
            var token = TestContext.Current.CancellationToken;
            await File.WriteAllTextAsync(original, "original", token);
            await File.WriteAllTextAsync(modified, "expected", token);
            Assert.Equal(0, (await RunToolAsync("xpatch", "create", original, modified, patch)).ExitCode);
            Assert.Equal(0, (await RunToolAsync("xpatch", "create", original, original, other)).ExitCode);
            Assert.Equal(0, (await RunToolAsync("xpatch", "apply", original, patch, output)).ExitCode);
            Assert.Equal("expected", await File.ReadAllTextAsync(output, token));
        }
        finally { root.Delete(recursive: true); }
    }

    [Theory]
    [InlineData("original.win")]
    [InlineData("data.win.bak")]
    public async Task PatchCommandsReadXdeltaFromAUnicodeFolder(string originalName)
    {
        var directory = Directory.CreateTempSubdirectory("g3mtool-patch-path-").FullName;
        try
        {
            var original = Path.Combine(directory, originalName);
            var first = Path.Combine(directory, "first.win");
            var second = Path.Combine(directory, "second.win");
            var patch = Path.Combine(directory, "Łódź 漢字", "rozdzial 1.xdelta");
            var output = Path.Combine(directory, "output.win");
            CreateRoomDataFile(original);
            ModifyDataFile(original, first, data => data.Rooms[1].Width = 123);
            ModifyDataFile(original, second, data => data.Rooms[2].Height = 456);
            var created = await RunToolAsync("xpatch", "create", original, first, patch);
            Assert.True(created.ExitCode == 0, created.StandardError);
            var applied = await RunToolAsync("patch", "apply", original, patch, output);
            Assert.True(applied.ExitCode == 0, applied.StandardError);
            using var result = ReadDataFile(output);
            Assert.Equal(123u, result.Rooms[1].Width);
            var merged = Path.Combine(directory, "merged.win");
            var report = Path.Combine(directory, "report.md");
            var merge = await RunToolAsync("patch", "merge", original, patch, second, "--apply", merged, "--report", report);
            Assert.True(merge.ExitCode == 0, merge.StandardError);
            Assert.Contains("rozdzial 1", await File.ReadAllTextAsync(report, TestContext.Current.CancellationToken), StringComparison.Ordinal);
            using var data = ReadDataFile(merged);
            Assert.Equal(123u, data.Rooms[1].Width);
            Assert.Equal(456u, data.Rooms[2].Height);
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

#if !MOBILE // needs the bundled program
    [Fact]
    public async Task PatchScriptsCanPassRawArgumentsToXdelta()
    {
        var root = Directory.CreateTempSubdirectory("g3mtool-script-");
        try
        {
            var original = Path.Combine(root.FullName, "original.win");
            var script = Path.Combine(root.FullName, "change.csx");
            CreateRoomDataFile(original);
            await File.WriteAllTextAsync(script, """
                var version = await new G3MLib.Modding.XDelta.XDeltaService().ExecuteRawAsync(new string[] { "-V" });
                if (!version.Output.Contains("Xdelta version")) throw new Exception(version.Output);
                Data.Rooms[1].Width = 234;
                """, TestContext.Current.CancellationToken);
            var result = await RunToolAsync("patch", "create", original, script, Path.Combine(root.FullName, "mod.g3mpatch"));
            Assert.True(result.ExitCode == 0, result.StandardError);
        }
        finally { root.Delete(recursive: true); }
    }
#endif

    [Fact]
    public async Task PatchWithUnicodePathsIncludesTheRequestedXdeltaFallback()
    {
        var root = Directory.CreateTempSubdirectory("g3mtool-fallback-");
        try
        {
            var directory = root.CreateSubdirectory("Łódź 漢字").FullName;
            var original = Path.Combine(directory, "original.win");
            var modified = Path.Combine(directory, "modified.win");
            var patch = Path.Combine(directory, "chapter.g3mpatch");
            CreateRoomDataFile(original);
            ModifyDataFile(original, modified, data => data.Rooms[1].Width = 789);
            var created = await RunToolAsync("patch", "create", original, modified, patch, "--xdelta-fallback");
            Assert.True(created.ExitCode == 0, created.StandardError);
            await using var archive = await ZipFile.OpenReadAsync(patch, TestContext.Current.CancellationToken);
            Assert.Contains(archive.Entries, entry => entry.FullName.StartsWith("Xdelta/", StringComparison.Ordinal));
        }
        finally { root.Delete(recursive: true); }
    }

    [Fact]
    public async Task AnXdeltaFallbackLeavesNothingInTheTempFolder()
    {
        if (!OperatingSystem.IsWindows()) return;
        var root = Directory.CreateTempSubdirectory("g3mtool-work-");
        try
        {
            var temp = root.CreateSubdirectory("temp").FullName;
            var original = Path.Combine(root.FullName, "oryginał.win");
            var modified = Path.Combine(root.FullName, "modified.win");
            CreateRoomDataFile(original);
            ModifyDataFile(original, modified, data => data.Rooms[1].Width = 789);
            var result = await RunToolWithTempAsync(Environment.CurrentDirectory, temp, "patch", "create", original, modified, Path.Combine(root.FullName, "mod.g3mpatch"), "--xdelta-fallback");
            Assert.True(result.ExitCode == 0, result.StandardError);
            Assert.Empty(Directory.GetDirectories(temp, "*xdelta-*"));
        }
        finally { root.Delete(recursive: true); }
    }

    [Fact]
    public async Task PatchMergePrintsTheResultInTextMode()
    {
        var directory = Directory.CreateTempSubdirectory("g3mtool-merge-text-").FullName;
        try
        {
            var original = Path.Combine(directory, "original.win");
            var first = Path.Combine(directory, "first.win");
            var second = Path.Combine(directory, "second.win");
            var merged = Path.Combine(directory, "merged.g3mpatch");
            CreateRoomDataFile(original);
            ModifyDataFile(original, first, data => data.Rooms[1].Width = 123);
            ModifyDataFile(original, second, data => data.Rooms[2].Height = 456);
            var result = await RunToolAsync("patch", "merge", original, first, second, "--out", merged);
            Assert.True(result.ExitCode == 0, result.StandardError);
            Assert.Contains("Merged 2 patches.", result.StandardOutput, StringComparison.Ordinal);
            Assert.Contains(merged, result.StandardOutput, StringComparison.Ordinal);
            Assert.Contains("Conflicts: 0", result.StandardOutput, StringComparison.Ordinal);
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public async Task RedirectedOutputKeepsNonAsciiNamesAsUtf8()
    {
        var directory = Directory.CreateTempSubdirectory("g3mtool-utf8-").FullName;
        try
        {
            var path = Path.Combine(directory, "\u00dcn\u00efcode.win");
            CreateRoomDataFile(path);

            var info = await RunToolAsync("info", path);

            Assert.Equal(0, info.ExitCode);
            Assert.Contains("Data File: \u00dcn\u00efcode.win", info.StandardOutput, StringComparison.Ordinal);
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public async Task ValidateRejectsAnXDeltaFileAndNamesTheExpectedFormat()
    {
        var directory = Directory.CreateTempSubdirectory("g3mtool-validate-xdelta-").FullName;
        try
        {
            var path = Path.Combine(directory, "x.xdelta");
            await File.WriteAllBytesAsync(path, [0xD6, 0xC3, 0xC4, 0, 0, 0], TestContext.Current.CancellationToken);

            var result = await RunToolAsync("patch", "validate", path);

            Assert.Equal(1, result.ExitCode);
            Assert.Contains(".g3mpatch", result.StandardOutput + result.StandardError, StringComparison.Ordinal);
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    private static void CreateRoomDataFile(string path)
    {
        using var data = GameMakerData.CreateNew2026LTS();
#pragma warning disable CA2000 // the data model owns what is added to it
        data.Rooms.Add(new GameMakerRoom { Name = data.Strings.MakeString("room_first") });
        data.Rooms.Add(new GameMakerRoom { Name = data.Strings.MakeString("room_second") });
#pragma warning restore CA2000
        using var stream = File.Create(path);
        GameMakerIO.Write(stream, data);
    }

    private static void ModifyDataFile(string sourcePath, string outputPath, Action<GameMakerData> modify)
    {
        using var source = File.OpenRead(sourcePath);
        using var data = GameMakerIO.Read(source);
        modify(data);
        using var output = File.Create(outputPath);
        GameMakerIO.Write(output, data);
    }

    private static GameMakerData ReadDataFile(string path)
    {
        using var stream = File.OpenRead(path);
        return GameMakerIO.Read(stream);
    }

    private static string ToolPath => Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "G3MTool.exe" : "G3MTool");

    private static Task<CliResult> RunToolAsync(params string[] arguments) => RunToolInDirectoryAsync(Environment.CurrentDirectory, arguments);

    private static Task<CliResult> RunToolInDirectoryAsync(string directory, params string[] arguments) => RunToolWithTempAsync(directory, null, arguments);

    private static async Task<CliResult> RunToolWithTempAsync(string directory, string? temp, params string[] arguments)
    {
        ProcessStartInfo startInfo = new()
        {
            FileName = ToolPath,
            WorkingDirectory = directory,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8,
            StandardErrorEncoding = System.Text.Encoding.UTF8,
            CreateNoWindow = true
        };
        if (temp is not null) startInfo.Environment["TMP"] = temp;
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("Failed to start G3MTool CLI.");
        var standardOutput = process.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
        var standardError = process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
        await process.WaitForExitAsync(TestContext.Current.CancellationToken);
        return new CliResult(process.ExitCode, await standardOutput, await standardError);
    }

    private sealed record CliResult(int ExitCode, string StandardOutput, string StandardError);
}
