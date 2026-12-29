using System.IO.Compression;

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
        Assert.Equal(original, json.RootElement.GetProperty("data").GetString());
        Assert.Equal(original, await File.ReadAllTextAsync(files.File("exports/path.txt"), token));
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

    [Fact]
    public async Task AKeyInAnArchiveAndAKeyWithItsOwnPasswordSignAnApk()
    {
        using var files = new ArchiveFixture();
        var (original, modified) = files.Data();
        var patch = files.File("change.g3mpatch");
        await SucceedAsync("patch", "create", original, modified, patch);
        using var rsa = System.Security.Cryptography.RSA.Create(2048);
        using var certificate = new System.Security.Cryptography.X509Certificates.CertificateRequest("CN=Mine", rsa,
            System.Security.Cryptography.HashAlgorithmName.SHA256, System.Security.Cryptography.RSASignaturePadding.Pkcs1)
            .CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(1));
        var store = new Org.BouncyCastle.Security.JksStore();
        store.SetKeyEntry("mine", Org.BouncyCastle.Security.PrivateKeyFactory.CreateKey(rsa.ExportPkcs8PrivateKey()), "entry-pw".ToCharArray(),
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
        Assert.NotNull(built.GetEntry("META-INF/CERT.RSA"));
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
