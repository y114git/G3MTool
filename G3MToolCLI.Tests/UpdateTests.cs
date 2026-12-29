using System.IO.Compression;
using System.Diagnostics;
using System.Net;
using System.Text.Json;
using G3MToolCLI.Services.Updates;

namespace G3MToolCLI.Tests;

public sealed class UpdateTests
{
    private static readonly SemVer Current = new(1, 0, 0, "");

    private static object Release(string name, bool prerelease = false) => new
    {
        tag_name = "2026.12.11",
        name = "1.3.10/1.0.10",
        prerelease,
        assets = new[] { new { name, size = 123, digest = "sha256:" + new string('a', 64), browser_download_url = "https://github.com/y114git/G3MTool/releases/download/2026.12.11/" + name } }
    };

    [Theory]
    [InlineData("CLI", false, "1.10.0")]
    [InlineData("CLI", true, "2.0.0")]
    [InlineData("GUI", false, "3.0.0")]
    [InlineData("GUI", true, "3.0.0")]
    public void HighestVersionComesFromTheMatchingAsset(string product, bool prerelease, string expected)
    {
        var json = JsonSerializer.Serialize(new[]
        {
            Release("G3MTool-CLI-Windows-x64-2.0.0.zip", true),
            Release("G3MTool-CLI-Windows-x64-1.10.0.zip"),
            Release("G3MTool-GUI-Windows-x64-3.0.0.zip"),
            Release("G3MTool-CLI-Windows-x64-1.9.0.zip")
        });
        Assert.Equal(expected, UpdateFeed.GitHub(product).Pick(json, Current, prerelease, "Windows", "x64")?.Version.ToString());
    }

    [Theory]
    [InlineData("GUI-Windows-x64-2.0.0.zip")]
    [InlineData("CLI-Windows-x64-1.0.0.zip")]
    [InlineData("CLI-Windows-x64-0.9.0.zip")]
    [InlineData("CLI-Windows-arm64-2.0.0.zip")]
    [InlineData("CLI-Windows-x64-2.0.0-beta.zip")]
    [InlineData("CLI-Linux-x64-2.0.0.zip")]
    [InlineData("CLI-Windows-x64-2.0.0-../file.zip")]
    [InlineData("CLI-Windows-x64-2.0.0.zip.zip")]
    public void NoMatchingUpdate(string asset)
    {
        var json = JsonSerializer.Serialize(new[] { Release("G3MTool-" + asset) });
        Assert.Null(UpdateFeed.GitHub("CLI").Pick(json, Current, false, "Windows", "x64"));
    }

    [Fact]
    public async Task AnUnverifiedReleaseIsNotReportedAsCurrent()
    {
        using var handler = new Replies(_ => new HttpResponseMessage
        {
            Content = new StringContent("""[{"tag_name":"2.0.0","assets":[{"name":"G3MTool-CLI-Windows-x64-2.0.0.zip","size":10,"browser_download_url":"https://github.com/y114git/G3MTool/releases/download/2.0.0/asset.zip"}]}]""")
        });
        using var http = new HttpClient(handler);
        var error = await Assert.ThrowsAsync<UpdateException>(() => UpdateFeed.GitHub("CLI").CheckAsync(http, Current, false, "Windows", "x64", TestContext.Current.CancellationToken));
        Assert.Equal(UpdateError.Unverified, error.Error);
        Assert.Contains("/releases", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(".zip")]
    [InlineData(".apk")]
    public async Task ANewDownloadPrunesOnlyObsoleteParts(string extension)
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var name = "G3MTool-CLI-Android-arm64-2.0.0" + extension;
            var offer = new UpdateOffer(Current, name, new Uri("https://example.org/update"), 2, Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData("ab"u8)));
            var obsolete = Path.Combine(folder.FullName, "G3MTool-CLI-Android-arm64-1.1.0" + extension + ".part");
            var token = TestContext.Current.CancellationToken;
            await File.WriteAllTextAsync(obsolete, "x", token);
            await File.WriteAllTextAsync(Path.Combine(folder.FullName, name + ".part"), "a", token);
            using var handler = new Replies(request =>
            {
                Assert.Equal("bytes=1-", request.Headers.Range?.ToString());
                return new HttpResponseMessage(HttpStatusCode.PartialContent) { Content = new StringContent("b") };
            });
            using var http = new HttpClient(handler);
            await UpdateDownloader.DownloadAsync(http, offer, folder.FullName, token);
            Assert.False(File.Exists(obsolete));
        }
        finally
        {
            folder.Delete(true);
        }
    }

    private sealed class Replies(Func<HttpRequestMessage, HttpResponseMessage> reply) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(reply(request));
    }

    [Fact]
    public void AndroidGuiUsesTheApk()
    {
        var json = JsonSerializer.Serialize(new[] { Release("G3MTool-GUI-Android-arm64-1.2.0.apk") });
        Assert.NotNull(UpdateFeed.GitHub("GUI").Pick(json, Current, false, "Android", "arm64"));
    }

    [Fact]
    public void UnwritableFolderIsNamed()
    {
        var error = Assert.Throws<UpdateException>(() => UpdateInstaller.EnsureWritable(Environment.ProcessPath!));
        Assert.Equal(UpdateError.NotWritable, error.Error);
        Assert.Contains(Environment.ProcessPath!, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TheTargetIsTheProgramThatRunsWhateverItsName()
    {
        var root = Path.GetFullPath(Path.Combine("apps", "Tools"));
        var bundle = Path.Combine(root, "Renamed.app");
        Assert.Equal(bundle, UpdateInstaller.Target(Path.Combine(bundle, "Contents", "MacOS", "G3MToolGUI")));
        var plain = Path.Combine(root, "tool-1.exe");
        Assert.Equal(plain, UpdateInstaller.Target(plain));
    }

    [Fact]
    public void CleanUpDeletesOnlyProvenBackups()
    {
        using var temp = new Folder();
        var target = temp.Write("tool.exe", "current");
        var done = temp.Write("tool.exe.done-1", "x");
        var kept = temp.Write("tool.exe.old-1", "the only working copy");

        using (new FileStream(target + ".update-lock", FileMode.Create, FileAccess.Write, FileShare.None))
            Assert.Throws<IOException>(() => UpdateInstaller.CleanUp(target)); // an installation is running
        Assert.True(File.Exists(done));

        UpdateInstaller.CleanUp(target);
        Assert.False(File.Exists(done));
        Assert.True(File.Exists(kept));
    }

    [Theory]
    [InlineData("G3MTool")]
    [InlineData("renamed")]
    public async Task StageTakesOnlyTheProgram(string installed)
    {
        using var temp = new Folder();
        var target = temp.Write(installed, "old");
        var license = temp.Write("LICENSE", "of the user");
        var zip = Path.Combine(temp.Path, "u.zip");
        await using (var archive = await ZipFile.OpenAsync(zip, ZipArchiveMode.Create, TestContext.Current.CancellationToken))
            foreach (var name in new[] { OperatingSystem.IsWindows() ? "G3MTool.exe" : "G3MTool", "LICENSE" })
            {
                await using var writer = new StreamWriter(await archive.CreateEntry(name).OpenAsync(TestContext.Current.CancellationToken));
                await writer.WriteAsync("new");
            }

        var staged = await UpdateInstaller.StageAsync(zip, target, false, Path.Combine(temp.Path, "run"), TestContext.Current.CancellationToken);

        Assert.Equal([staged], Directory.GetFiles(Path.Combine(temp.Path, "run")));
        Assert.Equal("old", await File.ReadAllTextAsync(target, TestContext.Current.CancellationToken));
        Assert.Equal("of the user", await File.ReadAllTextAsync(license, TestContext.Current.CancellationToken));
    }

    // Real programs, started for real: the running one is replaced, the new one is watched.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARunningProgramIsReplacedAndRestoredWhenTheNewOneFails(bool fails)
    {
        using var temp = new Folder("it's 100% & (x86) ü 日本");
        var target = Path.Combine(temp.Path, "tool.exe");
        var staged = Path.Combine(temp.Path, "tool.new.exe");
        Dummy(target, Kind.Waits);
        Dummy(staged, fails ? Kind.Fails : Kind.Works);
        var old = await File.ReadAllBytesAsync(target, TestContext.Current.CancellationToken);
        var next = await File.ReadAllBytesAsync(staged, TestContext.Current.CancellationToken);
        using var running = Process.Start(new ProcessStartInfo(target, OperatingSystem.IsWindows() ? "-n 30 127.0.0.1" : "") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true })!;
        try
        {
            void Install() => UpdateInstaller.Install(staged, target, UpdateInstaller.Stamp(target),
                t => Process.Start(new ProcessStartInfo(t) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true })!, TimeSpan.FromSeconds(30));
            if (fails) Assert.Equal(UpdateError.StartFailed, Assert.Throws<UpdateException>(Install).Error);
            else Install();

            Assert.Equal(fails ? old : next, await File.ReadAllBytesAsync(target, TestContext.Current.CancellationToken));
            Assert.Empty(Directory.GetFiles(temp.Path, "*.old-*"));
        }
        finally
        {
            running.Kill();
            await running.WaitForExitAsync(TestContext.Current.CancellationToken);
        }
        // Windows may hold the file of an ended program for a moment.
        for (var i = 0; i < 50 && Directory.GetFiles(temp.Path).Length > 1; i++)
        {
            await Task.Delay(100, TestContext.Current.CancellationToken);
            UpdateInstaller.CleanUp(target);
        }
        Assert.Equal([target], Directory.GetFiles(temp.Path));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ALockedBackupIsKeptAndNamed(bool fails)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Unix does not lock an open file");
        using var temp = new Folder();
        var target = temp.Write("tool.exe", "old");
        var staged = temp.Write("new.exe", "new");
        FileStream? held = null;
        Process Start(string _)
        {
            held = new FileStream(Directory.GetFiles(temp.Path, "tool.exe.old-*").Single(), FileMode.Open, FileAccess.Read, FileShare.Read);
            return Exit(fails ? 1 : 0);
        }
        try
        {
            void Install() => UpdateInstaller.Install(staged, target, UpdateInstaller.Stamp(target), Start, TimeSpan.FromSeconds(30));
            if (fails)
            {
                var error = Assert.Throws<UpdateException>(Install);
                Assert.Equal(UpdateError.BackupKept, error.Error);
                Assert.Equal(held!.Name, error.Path);
            }
            else Install(); // the update worked: only the old file cannot be removed
        }
        finally { held?.Dispose(); }
        Assert.Equal("old", File.ReadAllText(Directory.GetFiles(temp.Path, "tool.exe.old-*").Single()));
        Assert.Equal("new", File.ReadAllText(target));
    }

    [Fact]
    public void AnInstallationRefusesAChangedProgramAndASecondOneAtTheSameTime()
    {
        using var temp = new Folder();
        var target = temp.Write("tool.exe", "old");
        var seen = UpdateInstaller.Stamp(target);
        var staged = temp.Write("new.exe", "older than what is there now");
        File.WriteAllText(target, "installed meanwhile");
        void Install((long, DateTime) installed) => UpdateInstaller.Install(staged, target, installed, _ => Exit(0), TimeSpan.FromSeconds(30));

        Assert.Equal(UpdateError.Changed, Assert.Throws<UpdateException>(() => Install(seen)).Error);
        using (new FileStream(target + ".update-lock", FileMode.Create, FileAccess.Write, FileShare.None))
            Assert.Throws<IOException>(() => Install(UpdateInstaller.Stamp(target)));
        Assert.Equal("installed meanwhile", File.ReadAllText(target));
        Assert.True(File.Exists(staged));
        Assert.Empty(Directory.GetFiles(temp.Path, "*.old-*"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AMacBundleIsSwappedAndRestoredAsAWhole(bool fails)
    {
        using var temp = new Folder();
        var target = Path.Combine(temp.Path, "Renamed.app");
        var staged = Path.Combine(temp.Path, "run", "G3MToolGUI.app");
        foreach (var (app, text) in new[] { (target, "old"), (staged, "newer") })
        {
            Directory.CreateDirectory(Path.GetDirectoryName(UpdateInstaller.Executable(Directory.CreateDirectory(app).FullName))!);
            File.WriteAllText(UpdateInstaller.Executable(app), text);
        }
        File.WriteAllText(Path.Combine(target, "Contents", "gone.txt"), "old");

        var error = Record.Exception(() => UpdateInstaller.Install(staged, target, UpdateInstaller.Stamp(target), _ => Exit(fails ? 1 : 0), TimeSpan.FromSeconds(30)));

        if (fails) Assert.Equal(UpdateError.StartFailed, Assert.IsType<UpdateException>(error).Error);
        else Assert.Null(error);
        Assert.Equal(fails ? "old" : "newer", File.ReadAllText(UpdateInstaller.Executable(target)));
        Assert.Equal(fails, File.Exists(Path.Combine(target, "Contents", "gone.txt")));
        Assert.Empty(Directory.GetDirectories(temp.Path, "*.old-*"));
    }

    private enum Kind { Works, Fails, Waits }

    // A program of the system on Windows, a script elsewhere: ends well, ends with an error, or keeps running.
    private static void Dummy(string path, Kind kind)
    {
        if (OperatingSystem.IsWindows())
        {
            File.Copy(Path.Combine(Environment.SystemDirectory, kind switch { Kind.Works => "hostname.exe", Kind.Fails => "findstr.exe", _ => "ping.exe" }), path);
            return;
        }
        File.WriteAllText(path, "#!/bin/sh\n" + kind switch { Kind.Works => "exit 0\n", Kind.Fails => "exit 1\n", _ => "sleep 30\n" });
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    private static Process Exit(int code) => Process.Start(OperatingSystem.IsWindows()
        ? new ProcessStartInfo("cmd", ["/d", "/c", "exit " + code]) { CreateNoWindow = true, UseShellExecute = false }
        : new ProcessStartInfo("/bin/sh", ["-c", "exit " + code]) { UseShellExecute = false })!;

    private sealed class Folder : IDisposable
    {
        private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory();

        public Folder(string name = ".") => Path = Directory.CreateDirectory(System.IO.Path.GetFullPath(System.IO.Path.Combine(_root.FullName, name))).FullName;

        public string Path { get; }

        public string Write(string name, string text)
        {
            var file = System.IO.Path.Combine(Path, name);
            File.WriteAllText(file, text);
            return file;
        }

        public void Dispose()
        {
            try { _root.Delete(true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    [Fact]
    public async Task WrongHashDeletesDownload()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            using var handler = new WrongContent();
            using var http = new HttpClient(handler);
            var offer = new UpdateOffer(Current, "tool.zip", new Uri("https://example.org/tool.zip"), 3, new string('0', 64));
            var error = await Assert.ThrowsAsync<UpdateException>(() => UpdateDownloader.DownloadAsync(http, offer, folder.FullName, TestContext.Current.CancellationToken));
            Assert.Equal(UpdateError.DigestMismatch, error.Error);
            Assert.Empty(folder.GetFiles());
        }
        finally
        {
            folder.Delete(true);
        }
    }

    [Fact]
    public async Task HighestVersionCanBeOnALaterPage()
    {
        using var handler = new Pages();
        using var http = new HttpClient(handler);
        var update = await UpdateFeed.GitHub("CLI").CheckAsync(http, Current, false, "Windows", "x64", TestContext.Current.CancellationToken);
        Assert.Equal("2.0.0", update?.Version.ToString());
    }

    private sealed class Pages : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var first = request.RequestUri!.Query.EndsWith("&page=1", StringComparison.Ordinal);
            var version = first ? "1.9.0" : "2.0.0";
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(new[] { Release($"G3MTool-CLI-Windows-x64-{version}.zip") }))
            };
            if (first) response.Headers.Add("Link", "<https://api.github.com/>; rel=\"next\"");
            return Task.FromResult(response);
        }
    }

    private sealed class WrongContent : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("bad") });
    }
}
