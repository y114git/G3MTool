using System.IO.Compression;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace G3MToolCLI.Tests;

public sealed partial class CliProcessTests
{
    private sealed class ArchiveFixture : IDisposable
    {
        private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("g3mtool-archive-fix-");
        public string File(string name) => Path.Combine(_directory.FullName, name);
        public string Root => _directory.FullName;
        public void Dispose() => _directory.Delete(recursive: true);

        public string Zip(string name, params (string Entry, string Source)[] entries)
        {
            using var zip = ZipFile.Open(File(name), ZipArchiveMode.Create);
            foreach (var (entry, source) in entries) zip.CreateEntryFromFile(source, entry);
            return File(name);
        }

        public (string Original, string Modified) Data()
        {
            CreateRoomDataFile(File("data.win"));
            ModifyDataFile(File("data.win"), File("modified.win"), data => data.Rooms[1].Width = 123);
            return (File("data.win"), File("modified.win"));
        }
    }

    private static async Task<string> SucceedAsync(params string[] args)
    {
        var result = await RunToolAsync(args);
        Assert.True(result.ExitCode == 0, result.StandardError + result.StandardOutput);
        return result.StandardOutput;
    }

    private static async Task<string> FailAsync(params string[] args)
    {
        var result = await RunToolAsync(args);
        Assert.True(result.ExitCode != 0, result.StandardOutput);
        return result.StandardError + result.StandardOutput;
    }

    [Theory]
    [InlineData("-s")]
    [InlineData("-s=")]
    public async Task AttachedXDeltaSourcesAreExtracted(string option)
    {
        using var files = new ArchiveFixture();
        var (original, modified) = files.Data();
        var source = files.Zip("source.zip", ("data.win", original));
        var delta = files.File("change.delta");
        var text = await SucceedAsync("execute", "xdelta", "--json", "--", "-e", option + source + "(marker)/data.win", modified, delta);
        Assert.DoesNotContain("marker", text, StringComparison.Ordinal);
        Assert.True(File.Exists(delta));
    }

    [Fact]
    public void APasswordCannotMoveTheDefaultOutputFolder()
    {
        using var files = new ArchiveFixture();
        var archive = files.Zip("parent.zip");
        Assert.Equal(files.File("report.txt"), Services.Application.ToolPaths.BesideArchive(archive + "(x/../../z)/abc.win", "report.txt"));
    }

    [Fact]
    public async Task ScriptsReceiveAnAbsoluteDataPath()
    {
        using var files = new ArchiveFixture();
        var (original, _) = files.Data();
        var token = TestContext.Current.CancellationToken;
        await File.WriteAllTextAsync(files.File("plain.csx"), "File.WriteAllText(Path.Combine(OutputDir, \"path.txt\"), DataFilePath);", token);
        var result = await RunToolInDirectoryAsync(files.Root, "execute", "plain.csx", "--data", "data.win", "--output", "exports/", "--json");
        Assert.True(result.ExitCode == 0, result.StandardError + result.StandardOutput);
        using var json = System.Text.Json.JsonDocument.Parse(result.StandardOutput);
        var expected = OperatingSystem.IsMacOS() ? "/private" + original : original; // /var is a link there
        Assert.Equal(expected, json.RootElement.GetProperty("data").GetString());
        Assert.Equal(expected, await File.ReadAllTextAsync(files.File("exports/path.txt"), token));
    }

    [Fact]
    public async Task PasswordsNeverBecomeFoldersOrMessages()
    {
        using var files = new ArchiveFixture();
        var (original, modified) = files.Data();

        var text = await FailAsync("xpatch", "create", original, modified, files.File("z.zip") + "(SECRET1)/sub.zip");
        Assert.DoesNotContain("SECRET1", text, StringComparison.Ordinal);
        text = await FailAsync("--log", files.File("logs.zip") + "(SECRET2)/run.log", "info", original);
        Assert.DoesNotContain("SECRET2", text, StringComparison.Ordinal);
        text = await FailAsync("--cache", files.File("cache.zip") + "(SECRET3)/c", "info", original);
        Assert.DoesNotContain("SECRET3", text, StringComparison.Ordinal);
        Assert.DoesNotContain(Directory.GetFileSystemEntries(files.Root), path => path.Contains("SECRET", StringComparison.Ordinal));

        text = await FailAsync("info", original, "--key-alias");
        Assert.DoesNotContain("Unhandled", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Unhandled", await FailAsync("info", original, "--key-password", "", "--key-password", ""), StringComparison.Ordinal);
        text = await FailAsync("info", original, "--key-password", "SECRET4", "--key-password", "SECRET5");
        Assert.DoesNotContain("Unhandled", text, StringComparison.Ordinal);
        Assert.DoesNotContain("SECRET", text, StringComparison.Ordinal);

        // xdelta gets the extracted files, and an output inside an archive is put there.
        var delta = files.File("change.xdelta");
        var source = files.Zip("source.zip", ("data.win", original));
        await SucceedAsync("execute", "xdelta", "--", "-e", "-s", source + "/data.win", modified, delta);
        await SucceedAsync("execute", "xdelta", "--", "-d", "-s", source + "/data.win", delta, files.File("out.zip") + "/out.win");
        await using var built = await ZipFile.OpenReadAsync(files.File("out.zip"), TestContext.Current.CancellationToken);
        Assert.Equal(new FileInfo(modified).Length, built.GetEntry("out.win")!.Length);
    }

    [Fact]
    public async Task APatchZipInsideAnArchiveIsAPatchAndADataZipIsData()
    {
        using var files = new ArchiveFixture();
        var (original, modified) = files.Data();
        var patch = files.File("change.g3mpatch");
        await SucceedAsync("patch", "create", original, modified, patch);
        File.Copy(patch, files.File("patch.zip"));
        var outer = files.Zip("outer.zip", ("patch.zip", files.File("patch.zip")));

        await SucceedAsync("patch", "validate", outer + "/patch.zip");
        await SucceedAsync("patch", "apply", original, outer + "/patch.zip", files.File("applied.win"));
        var text = await SucceedAsync("info", files.Zip("single.zip", ("data.win", original)));
        Assert.DoesNotContain("Warning", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("RSA")]
    [InlineData("EC")]
    public async Task AKeyInAnArchiveAndAKeyWithItsOwnPasswordSignAnApk(string algorithm)
    {
        using var files = new ArchiveFixture();
        var (original, modified) = files.Data();
        var patch = files.File("change.g3mpatch");
        await SucceedAsync("patch", "create", original, modified, patch);
        using AsymmetricAlgorithm key = algorithm == "RSA" ? RSA.Create(2048) : ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = key is RSA rsa ? new CertificateRequest("CN=Mine", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)
            : new CertificateRequest("CN=Mine", (ECDsa)key, HashAlgorithmName.SHA256);
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(1));
        var store = new Org.BouncyCastle.Security.JksStore();
        store.SetKeyEntry("mine", Org.BouncyCastle.Security.PrivateKeyFactory.CreateKey(key.ExportPkcs8PrivateKey()), "entry-pw".ToCharArray(),
            [new Org.BouncyCastle.X509.X509Certificate(certificate.RawData)]);
        await using (var stream = File.Create(files.File("mine.jks"))) store.Save(stream, "store-pw".ToCharArray());
        var keys = files.Zip("keys.zip", ("mine.jks", files.File("mine.jks")));
        var apk = files.Zip("game.apk", ("assets/game.droid", original));

        var text = await FailAsync("patch", "apply", apk, patch, apk + "/assets/game.droid", "--key", keys + "/mine.jks", "--key-password", "store-pw");
        Assert.Contains("G3MTOOL_KEY_ENTRY_PASSWORD", text, StringComparison.Ordinal);
        Environment.SetEnvironmentVariable("G3MTOOL_KEY_ENTRY_PASSWORD", "entry-pw");
        try
        {
            await SucceedAsync("patch", "apply", apk, patch, apk + "/assets/game.droid", "--key", keys + "/mine.jks", "--key-password", "store-pw");
        }
        finally { Environment.SetEnvironmentVariable("G3MTOOL_KEY_ENTRY_PASSWORD", null); }

        await using var built = await ZipFile.OpenReadAsync(apk, TestContext.Current.CancellationToken);
        Assert.NotNull(built.GetEntry("META-INF/CERT." + algorithm));
    }

    [Fact]
    public async Task AMergeSetKeepsAPasswordWithACommaWhole()
    {
        using var files = new ArchiveFixture();
        var (original, modified) = files.Data();
        var patch = files.File("change.g3mpatch");
        await SucceedAsync("patch", "create", original, modified, patch);
        var locked = files.File("locked.zip");
        await using (var zip = new ICSharpCode.SharpZipLib.Zip.ZipOutputStream(File.Create(locked)) { Password = "a,b" })
        {
            await zip.PutNextEntryAsync(new ICSharpCode.SharpZipLib.Zip.ZipEntry("p.g3mpatch") { AESKeySize = 256 }, TestContext.Current.CancellationToken);
            await zip.WriteAsync(await File.ReadAllBytesAsync(patch, TestContext.Current.CancellationToken), TestContext.Current.CancellationToken);
            await zip.CloseEntryAsync(TestContext.Current.CancellationToken);
        }

        await SucceedAsync("patch", "batch", "merge", original, locked + "(a,b)/p.g3mpatch," + patch, "--apply", files.File("data"));
    }

    [Fact]
    public async Task BatchesReadPatchesAndDataFromAnArchive()
    {
        using var files = new ArchiveFixture();
        var (original, modified) = files.Data();
        var patch = files.File("change.g3mpatch");
        await SucceedAsync("patch", "create", original, modified, patch);
        var pack = files.Zip("pack.zip", ("change.g3mpatch", patch), ("modified.win", modified));
        var input = pack + "/change.g3mpatch";
        await SucceedAsync("patch", "batch", "apply", original, input, "--out-dir", files.File("applied"));
        await SucceedAsync("patch", "batch", "merge", original, input + "," + patch, "--apply", files.File("merged"));
        await SucceedAsync("patch", "batch", "create", original, pack + "/modified.win", "--out-dir", files.File("created"));
        Assert.Single(Directory.GetFiles(files.File("applied"), "*.win"));
        Assert.Single(Directory.GetFiles(files.File("merged"), "*.win"));
        Assert.Single(Directory.GetFiles(files.File("created"), "*.g3mpatch"));
    }

    [Fact]
    public async Task BatchOutputsKeepExistingArchiveNames()
    {
        using var files = new ArchiveFixture();
        var (original, modified) = files.Data();
        var output = files.Zip("output.zip", ("sub/modified.g3mpatch", original));
        await SucceedAsync("patch", "batch", "create", original, modified, "--out-dir", output + "/sub");
        await using var zip = await ZipFile.OpenReadAsync(output, TestContext.Current.CancellationToken);
        Assert.Equal(new FileInfo(original).Length, zip.GetEntry("sub/modified.g3mpatch")!.Length);
        Assert.NotNull(zip.GetEntry("sub/modified_2.g3mpatch"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailedBatchOutputsStayOutOfTheArchive(bool reuse)
    {
        using var files = new ArchiveFixture();
        var (original, modified) = files.Data();
        var first = files.File("one.g3mpatch");
        var second = files.File("two.g3mpatch");
        File.Copy(original, first);
        File.Copy(modified, second);
        var output = files.File("batch.zip");
        using var paths = new Services.Application.ToolPaths(_ => null, _ => throw new InvalidOperationException(), null, TestContext.Current.CancellationToken);
        var calls = 0;
        var result = await Services.Patching.BatchPatchService.MergeBatchAsync([[first, second], reuse ? [first, second] : [second, first]], new()
        {
            OriginalPath = original,
            Paths = paths,
            ApplyDir = paths.FolderOutput(output),
            WriteReports = reuse, // a missing report fails the copy after the data file
            CancellationToken = TestContext.Current.CancellationToken,
            Host = new((_, _, _) => throw new InvalidOperationException(), async (_, _, options, token) =>
            {
                await File.WriteAllTextAsync(options.ApplyPath!, "data", token);
                return new G3MLib.Modding.Merging.MergeResult { Success = ++calls == 1 };
            }, () => throw new InvalidOperationException())
        });
        Assert.Equal(1, result.Completed);
        Assert.Equal(1, result.Failed);
        Assert.Equal(reuse, result.Items[1].Deduplicated);
        await paths.CommitAsync(TestContext.Current.CancellationToken);
        await using var zip = await ZipFile.OpenReadAsync(output, TestContext.Current.CancellationToken);
        Assert.Equal("merge_001_one_two.win", Assert.Single(zip.Entries).FullName);
    }

    [Fact]
    public async Task ABatchGoesOnPastAnInputThatCannotBeExtracted()
    {
        using var files = new ArchiveFixture();
        var (original, modified) = files.Data();
        var patch = files.File("change.g3mpatch");
        await SucceedAsync("patch", "create", original, modified, patch);
        var zip = files.Zip("patches.zip", ("change.g3mpatch", patch));
        var missing = zip + "/missing.g3mpatch";

        var text = await FailAsync("patch", "batch", "apply", original, missing, patch, "--out-dir", files.File("applied"), "--continue-on-error");
        Assert.Contains("1/2 succeeded", text, StringComparison.Ordinal);
        Assert.Contains("missing.g3mpatch", text, StringComparison.Ordinal);
        Assert.Single(Directory.GetFiles(files.File("applied")));

        text = await FailAsync("patch", "batch", "merge", original, missing + "," + patch, patch + "," + patch, "--apply", files.File("merged"), "--continue-on-error");
        Assert.Contains("1/2 succeeded", text, StringComparison.Ordinal);
        Assert.Single(Directory.GetFiles(files.File("merged")));
    }
}
