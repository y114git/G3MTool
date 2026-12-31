using System.Net;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;

namespace G3MToolCLI.Services.Updates;

/// <summary>Version with the SemVer ordering that matters here: numeric core, then pre-release identifiers (a release beats its pre-releases).</summary>
public readonly record struct SemVer(int Major, int Minor, int Patch, string Pre) : IComparable<SemVer>
{
    public static bool TryParse(string? text, out SemVer version)
    {
        version = default;
        var s = (text ?? "").TrimStart('v', 'V');
        if (s.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('.' or '-' or '+'))) return false;
        var plus = s.IndexOf('+', StringComparison.Ordinal);
        if (plus >= 0) s = s[..plus];
        var dash = s.IndexOf('-', StringComparison.Ordinal);
        var pre = dash >= 0 ? s[(dash + 1)..] : "";
        var core = (dash >= 0 ? s[..dash] : s).Split('.');
        if (core.Length != 3 || !int.TryParse(core[0], out var major) || !int.TryParse(core[1], out var minor) || !int.TryParse(core[2], out var patch)) return false;
        version = new SemVer(major, minor, patch, pre);
        return true;
    }

    public int CompareTo(SemVer other)
    {
        var c = (Major, Minor, Patch).CompareTo((other.Major, other.Minor, other.Patch));
        if (c != 0) return c;
        if (Pre == other.Pre) return 0;
        if (Pre.Length == 0) return 1;
        if (other.Pre.Length == 0) return -1;
        var a = Pre.Split('.');
        var b = other.Pre.Split('.');
        for (var i = 0; i < Math.Min(a.Length, b.Length); i++)
        {
            var an = int.TryParse(a[i], out var x);
            var bn = int.TryParse(b[i], out var y);
            c = an && bn ? x.CompareTo(y) : an ? -1 : bn ? 1 : string.CompareOrdinal(a[i], b[i]);
            if (c != 0) return c;
        }
        return a.Length.CompareTo(b.Length);
    }

    public override string ToString() => $"{Major}.{Minor}.{Patch}" + (Pre.Length > 0 ? "-" + Pre : "");

    public static bool operator <(SemVer a, SemVer b) => a.CompareTo(b) < 0;

    public static bool operator >(SemVer a, SemVer b) => a.CompareTo(b) > 0;

    public static bool operator <=(SemVer a, SemVer b) => a.CompareTo(b) <= 0;

    public static bool operator >=(SemVer a, SemVer b) => a.CompareTo(b) >= 0;
}

/// <summary>The zip (on Android the apk) a newer release offers for this system. Sha256 is the digest GitHub publishes for the asset.</summary>
public sealed record UpdateOffer(SemVer Version, string AssetName, Uri Url, long Size, string Sha256);

/// <summary>Reads the releases list of the owner's repository. DownloadPrefix keeps assets to that repository's releases.</summary>
public sealed partial class UpdateFeed(string product, Uri releasesUrl, string downloadPrefix)
{
    public static UpdateFeed GitHub(string product) =>
        new(product, new Uri("https://api.github.com/repos/y114git/G3MTool/releases"), "https://github.com/y114git/G3MTool/releases/download/");

    /// <summary>The client for the check and the download. The timeout covers the headers only when the body is streamed.</summary>
    public static HttpClient Client()
    {
        HttpClient.DefaultProxy.Credentials ??= CredentialCache.DefaultCredentials; // a proxy that asks who the user is (407)
        return new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
    }

    public static string CurrentOs => OperatingSystem.IsWindows() ? "Windows" : OperatingSystem.IsMacOS() ? "macOS" : OperatingSystem.IsAndroid() || RuntimeInformation.RuntimeIdentifier.StartsWith("linux-bionic", StringComparison.Ordinal) ? "Android" : "Linux";

    public static string CurrentArch => RuntimeInformation.OSArchitecture == Architecture.Arm64 ? "arm64" : "x64";

    public async Task<UpdateOffer?> CheckAsync(HttpClient http, SemVer current, bool prerelease, string os, string arch, CancellationToken cancellationToken = default)
    {
        UpdateOffer? best = null;
        var unverified = false;
        for (var page = 1; ; page++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, new Uri($"{releasesUrl}?per_page=100&page={page}"));
            request.Headers.UserAgent.Add(new ProductInfoHeaderValue("G3MTool", current.ToString()));
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
            using var response = await http.SendAsync(request, cancellationToken);
            if (RetryAt(response) is { } retry) throw new UpdateException(UpdateError.RateLimited, $"GitHub limits update checks. Try again at {retry.LocalDateTime:t}.");
            response.EnsureSuccessStatusCode();
            best = Pick(await response.Content.ReadAsStringAsync(cancellationToken), best?.Version ?? current, prerelease, os, arch, ref unverified) ?? best;
            if (!response.Headers.TryGetValues("Link", out var links) || !links.Any(link => link.Contains("rel=\"next\"", StringComparison.Ordinal))) break;
        }
        if (best is null && unverified)
            throw new UpdateException(UpdateError.Unverified, "A newer version is available, but its download cannot be verified. Visit https://github.com/y114git/G3MTool/releases");
        return best;
    }

    // Null when the response is not GitHub's rate limit: 429, or 403 with the headers that say so.
    private static DateTimeOffset? RetryAt(HttpResponseMessage response)
    {
        if (response.StatusCode is not (HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)) return null;
        if (response.Headers.RetryAfter is { } after) return after.Date ?? DateTimeOffset.UtcNow + (after.Delta ?? TimeSpan.Zero);
        string? Header(string name) => response.Headers.TryGetValues(name, out var values) ? values.First() : null;
        if (Header("x-ratelimit-remaining") == "0" && long.TryParse(Header("x-ratelimit-reset"), out var seconds)) return DateTimeOffset.FromUnixTimeSeconds(seconds);
        return response.StatusCode == HttpStatusCode.TooManyRequests ? DateTimeOffset.UtcNow.AddMinutes(1) : null;
    }
}
