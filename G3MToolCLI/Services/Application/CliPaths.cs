using System.CommandLine;
using System.Security.Cryptography;
using System.Text;
using G3MToolCLI.Services.Logging;

namespace G3MToolCLI.Services.Application;

/// <summary>The console side of <see cref="ToolPaths"/>: password prompts, the APK signing key and the printed paths.</summary>
internal static class CliPaths
{
    private const string KeyPasswordVariable = "G3MTOOL_KEY_PASSWORD";
    private const string EntryPasswordVariable = "G3MTOOL_KEY_ENTRY_PASSWORD";

    public static readonly Option<string?> KeyOption = new("--key") { Description = "Key file that signs an APK output (.p12, .pfx, .jks, .keystore or .pem). Default: a local key made once", Recursive = true };
    public static readonly Option<string?> KeyAliasOption = new("--key-alias") { Description = "Key to use from the key file. Default: the first one", Recursive = true };
    public static readonly Option<string?> KeyPasswordOption = new("--key-password") { Description = $"Password of the key file. Better: the {KeyPasswordVariable} variable or the prompt", Recursive = true };

    private static string? s_key;
    private static string? s_keyAlias;
    private static string? s_keyPassword;

    public static void Configure(ParseResult result)
    {
        s_key = result.GetValue(KeyOption);
        s_keyAlias = result.GetValue(KeyAliasOption);
        s_keyPassword = result.GetValue(KeyPasswordOption);
    }

    public static ToolPaths Create() => new(name => Prompt($"Password for {name}: "), SigningKey, null, Program.Cancellation);


    /// <summary>Prints the typed paths instead of the temporary ones until the returned scope ends.</summary>
    public static IDisposable ShowTypedPaths(this ToolPaths paths) => new Scope(paths);

    private static string SigningKey(ToolPaths paths)
    {
        if (s_key is null)
        {
            LogService.Warning(ToolPaths.LocalKeyWarning);
            return ToolPaths.LocalSigningKey();
        }
        var key = s_key;
        var password = s_keyPassword ?? Environment.GetEnvironmentVariable(KeyPasswordVariable);
        var entryPassword = Environment.GetEnvironmentVariable(EntryPasswordVariable);
        string Open(string? storePassword) => paths.KeyPem(key, storePassword, s_keyAlias ?? "", entryPassword, alias =>
            Prompt($"Password of the key {alias}: ") ?? throw new InvalidOperationException($"The key {alias} has its own password. Set {EntryPasswordVariable}."));
        try
        {
            return Open(password);
        }
        catch (CryptographicException) when (password is null && !Console.IsInputRedirected)
        {
            return Open(Prompt("Password of the signing key: "));
        }
    }

    // Null without a terminal: the library then says that a password is needed.
    private static string? Prompt(string text)
    {
        if (Console.IsInputRedirected) return null;
        Console.Error.Write(text);
        var password = new StringBuilder();
        while (Console.ReadKey(intercept: true) is var key && key.Key != ConsoleKey.Enter)
        {
            if (key.Key != ConsoleKey.Backspace) password.Append(key.KeyChar);
            else if (password.Length > 0) password.Length--;
        }
        Console.Error.WriteLine();
        return password.Length == 0 ? null : password.ToString();
    }

    private sealed class Scope : IDisposable
    {
        private readonly (TextWriter Out, TextWriter Error) _previous = (Console.Out, Console.Error);
        private readonly ShownWriter _shownOut;
        private readonly ShownWriter _shownError;

        public Scope(ToolPaths paths)
        {
            _shownOut = new ShownWriter(_previous.Out, paths);
            _shownError = new ShownWriter(_previous.Error, paths);
            Console.SetOut(_shownOut);
            Console.SetError(_shownError);
        }

        public void Dispose()
        {
            Console.SetOut(_previous.Out);
            Console.SetError(_previous.Error);
            _shownOut.Dispose();
            _shownError.Dispose();
        }
    }

    private sealed class ShownWriter(TextWriter target, ToolPaths paths) : TextWriter
    {
        public override Encoding Encoding => target.Encoding;
        public override void Write(char value) => target.Write(value);
        public override void Write(string? value) => target.Write(value is null ? null : paths.Shown(value));
        public override void WriteLine(string? value) => target.WriteLine(value is null ? null : paths.Shown(value));
        public override void Flush() => target.Flush();
    }
}
