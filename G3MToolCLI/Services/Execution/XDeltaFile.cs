namespace G3MToolCLI.Services.Execution;

/// <summary>What the CLI and the GUI (which links this file) share about xdelta patches.</summary>
internal static class XDeltaFile
{
    /// <summary>Whether the file starts with the VCDIFF header that xdelta writes, whatever its extension.</summary>
    public static bool IsVcdiff(string path)
    {
        Span<byte> header = stackalloc byte[3];
        try
        {
            using var stream = File.OpenRead(path);
            return stream.ReadAtLeast(header, 3, throwOnEndOfStream: false) == 3 && header is [0xD6, 0xC3, 0xC4];
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>The library's xdelta service on the given program, with the time limit both apps use.</summary>
    public static XDeltaService Service(string executable) => new(executable, TimeSpan.FromMinutes(5));
}
