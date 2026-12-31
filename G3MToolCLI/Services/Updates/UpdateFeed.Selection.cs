using System.Text.Json;

namespace G3MToolCLI.Services.Updates;

public sealed partial class UpdateFeed
{
    /// <summary>The highest eligible release above current that has a file for os and arch with a SHA-256 digest; null when none (never a downgrade).</summary>
    public UpdateOffer? Pick(string json, SemVer current, bool prerelease, string os, string arch)
    {
        var unverified = false;
        return Pick(json, current, prerelease, os, arch, ref unverified);
    }

    private UpdateOffer? Pick(string json, SemVer current, bool prerelease, string os, string arch, ref bool unverified)
    {
        UpdateOffer? best = null;
        var prefix = $"G3MTool-{product}-{os}-{arch}-";
        var suffix = os == "Android" && product == "GUI" ? ".apk" : ".zip";
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array) throw BadFeed();
        foreach (var release in doc.RootElement.EnumerateArray())
        {
            if (release.ValueKind != JsonValueKind.Object) throw BadFeed();
            if (Flag(release, "draft") || Flag(release, "prerelease") && !prerelease) continue;
            if (!release.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array) throw BadFeed();
            foreach (var asset in assets.EnumerateArray())
            {
                if (asset.ValueKind != JsonValueKind.Object || Text(asset, "name") is not { } name ||
                    !name.StartsWith(prefix, StringComparison.Ordinal) || !name.EndsWith(suffix, StringComparison.Ordinal) ||
                    !SemVer.TryParse(name[prefix.Length..^suffix.Length], out var version) || name != prefix + version + suffix || version <= current ||
                    !prerelease && version.Pre.Length > 0 || best is not null && version <= best.Version ||
                    Text(asset, "browser_download_url") is not { } url || !IsTrusted(url)) continue;
                var digest = Text(asset, "digest") ?? "";
                if (digest.Length != 71 || !digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) ||
                    !digest[7..].All(Uri.IsHexDigit) || !asset.TryGetProperty("size", out var size) ||
                    size.ValueKind != JsonValueKind.Number || !size.TryGetInt64(out var length) || length <= 0)
                {
                    unverified = true;
                    continue;
                }
                best = new UpdateOffer(version, name, new Uri(url), length, digest[7..].ToLowerInvariant());
            }
        }
        return best;
    }

    private static UpdateException BadFeed() => new(UpdateError.BadFeed, "The update list has an unexpected format.");

    private static bool Flag(JsonElement element, string property) => element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.True;

    private static string? Text(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    // HTTPS from the repository's releases only; loopback may use http so tests can run a local feed.
    private bool IsTrusted(string url) =>
        url.StartsWith(downloadPrefix, StringComparison.OrdinalIgnoreCase) && Uri.TryCreate(url, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttps || uri.IsLoopback);
}
