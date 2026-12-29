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
    public void FailedRestartRestoresOriginal()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var target = Path.Combine(folder.FullName, "tool");
            var staged = target + ".new";
            File.WriteAllText(target, "old");
            File.WriteAllText(staged, "new");
            Assert.Throws<IOException>(() => UpdateInstaller.Replace(target, staged, _ => throw new IOException()));
            Assert.Equal("old", File.ReadAllText(target));
            Assert.Equal("new", File.ReadAllText(staged));
        }
        finally
        {
            folder.Delete(true);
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
