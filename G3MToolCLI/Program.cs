using System.CommandLine;
using System.CommandLine.Help;
using System.CommandLine.Parsing;
using System.Globalization;
#if MOBILE
using System.Runtime.InteropServices;
#endif
using System.Text;
using G3MLib.DataFile.Decompiler;
using G3MLib.Modding;
using G3MLib.Packages;
using G3MToolCLI.Commands;
using G3MToolCLI.Services.Application;
using G3MToolCLI.Services.Execution;
using G3MToolCLI.Services.Logging;
using G3MToolCLI.Utils;

namespace G3MToolCLI;

internal static partial class Program
{
    public static bool JsonOutput { get; set; }

    public static string? XDeltaPathOverride { get; private set; }

    public static CancellationToken Cancellation { get; private set; }

    private static CancellationTokenSource? s_cancellation;

    // Errors that reach Program are reported by InvokeAsync below, not by the library with a stack trace.
    private static readonly InvocationConfiguration s_invocation = new() { EnableDefaultExceptionHandler = false };

    private static async Task<int> Main(string[] args)
    {
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        UseUtf8ForRedirectedOutput();
#if MOBILE
        if (RuntimeInformation.RuntimeIdentifier.StartsWith("linux-bionic", StringComparison.Ordinal)) UseTermuxOpenSsl();
#endif
        GameSpecificResolver.BaseDirectory = PlatformUtil.GetExecutableDirectory();
        ModdingMetadata.ToolName = "G3MTool";
        ModdingMetadata.ToolVersion = AppVersionService.Version;
        G3MLib.Modding.Logging.LogService.MessageLogged += ForwardModdingLog;
        G3MLib.Modding.Logging.LogService.ProgressReported += ForwardModdingProgress;
        var separator = Array.IndexOf(args, "--");
        args = [.. args.Select((argument, index) => argument == "-V" && (separator < 0 || index < separator) ? "--version" : argument)];
        Console.CancelKeyPress += (_, e) =>
        {
            var running = s_cancellation;
            if (running is null || running.IsCancellationRequested) return;
            e.Cancel = true;
            running.Cancel();
        };
        var rootCommand = new RootCommand("Create, apply, merge, inspect, and compare GameMaker data-file patches.")
        {
            XPatchCommand.Create(),
            ExecuteCommand.Create(),
            PatchCommand.Create(),
            InfoCommand.Create(),
            DiffCommand.Create(),
            UpdateCommand.Create()
        };
        var verboseOption = new Option<bool>("--verbose", ["-v"])
        {
            Description = "Enable verbose output",
            Recursive = true
        };
        rootCommand.Add(verboseOption);
        var logOption = new Option<string?>("--log", ["-l"]) { Description = "Enable logging. Default: logs/{command}_{timestamp}.log" };
        var jsonOption = new Option<bool>("--json") { Description = "Output machine-readable JSON for supported commands" };
        var xdeltaPathOption = new Option<string?>("--xdelta-path") { Description = "Use this xdelta executable instead of the bundled binary." };
        logOption.Recursive = true;
        jsonOption.Recursive = true;
        xdeltaPathOption.Recursive = true;
        rootCommand.Add(logOption);
        rootCommand.Add(jsonOption);
        rootCommand.Add(xdeltaPathOption);
        rootCommand.Add(CliPaths.KeyOption);
        rootCommand.Add(CliPaths.KeyAliasOption);
        rootCommand.Add(CliPaths.KeyPasswordOption);
        if (args.Length == 0)
        {
            return await RunInteractiveMode(rootCommand, verboseOption, logOption, jsonOption, xdeltaPathOption);
        }
        if (args.Length == 1 && (args[0] == "--version" || args[0] == "-V"))
        {
            Console.WriteLine(AppVersionService.Version);
            return 0;
        }
        var exitCode = await InvokeAsync(rootCommand, args, verboseOption, logOption, jsonOption, xdeltaPathOption);
        if (exitCode == 0 && Environment.ExitCode != 0)
        {
            return Environment.ExitCode;
        }
        return exitCode;
    }

#if MOBILE
    // The runtime takes Android's own libssl first, which lacks what it needs, and ends the process. Termux has the right one.
    // Loading it here is enough: the runtime then finds it by name.
    private static void UseTermuxOpenSsl()
    {
        var folder = Path.Combine(Environment.GetEnvironmentVariable("PREFIX") ?? "/data/data/com.termux/files/usr", "lib");
        foreach (var version in (string[])["3", "4"])
        {
            if (!NativeLibrary.TryLoad(Path.Combine(folder, "libssl.so." + version), out _)) continue;
            // The runtime reads the native environment, which Environment.SetEnvironmentVariable does not change.
            _ = SetNativeVariable("DOTNET_OPENSSL_VERSION_OVERRIDE", version, 1);
            return;
        }
        Console.Error.WriteLine("Warning: OpenSSL was not found, so patches and scripts will not work. In Termux, run: pkg install openssl");
    }

    [LibraryImport("libc", EntryPoint = "setenv", StringMarshalling = StringMarshalling.Utf8)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int SetNativeVariable(string name, string value, int overwrite);
#endif

    // Names in data files are often not ASCII, and a reader of the pipe such as G3M decodes UTF-8. The console code page
    // would turn them into question marks. Only the writers change, so the code page of the user's console stays as it is.
    private static void UseUtf8ForRedirectedOutput()
    {
        UTF8Encoding utf8 = new(encoderShouldEmitUTF8Identifier: false);
        if (Console.IsOutputRedirected)
        {
            s_redirectedOut = new StreamWriter(Console.OpenStandardOutput(), utf8) { AutoFlush = true };
            Console.SetOut(TextWriter.Synchronized(s_redirectedOut));
        }
        if (Console.IsErrorRedirected)
        {
            s_redirectedError = new StreamWriter(Console.OpenStandardError(), utf8) { AutoFlush = true };
            Console.SetError(TextWriter.Synchronized(s_redirectedError));
        }
    }

    // Held for the whole process; the runtime flushes and closes the standard streams on exit.
    private static StreamWriter? s_redirectedOut;
    private static StreamWriter? s_redirectedError;

    private static async Task<int> RunInteractiveMode(RootCommand rootCommand, Option<bool> verboseOption, Option<string?> logOption, Option<bool> jsonOption, Option<string?> xdeltaPathOption)
    {
        Console.WriteLine(AppVersionService.GetBannerText() + " - by Y114");
        Console.WriteLine("Type 'help' for available commands or 'exit' to quit");
        Console.WriteLine();
        while (true)
        {
            Console.Write("(G3MTool) ");
            var input = Console.ReadLine();
            if (input is null) return 0;
            if (string.IsNullOrWhiteSpace(input))
            {
                continue;
            }
            var trimmedInput = input.Trim();
            if (trimmedInput.Equals("exit", StringComparison.OrdinalIgnoreCase) || trimmedInput.Equals("quit", StringComparison.OrdinalIgnoreCase))
            {
                break;
            }
            if (trimmedInput.Equals("clear", StringComparison.OrdinalIgnoreCase) || trimmedInput.Equals("cls", StringComparison.OrdinalIgnoreCase))
            {
                Console.Clear();
                continue;
            }
            if (trimmedInput.Equals("help", StringComparison.OrdinalIgnoreCase))
            {
                trimmedInput = "--help";
            }
            var commandArgs = ParseCommandLine(trimmedInput);
            try
            {
                await InvokeAsync(rootCommand, commandArgs, verboseOption, logOption, jsonOption, xdeltaPathOption);
            }
            catch (Exception ex)
            {
                Console.ForegroundColor = ConsoleColor.Red;
                Console.WriteLine("Error: " + ex.Message);
                Console.ResetColor();
            }
            Console.WriteLine();
        }
        Console.WriteLine("Exiting G3MTool...");
        return 0;
    }

    private static async Task<int> InvokeAsync(RootCommand rootCommand, string[] args, Option<bool> verboseOption, Option<string?> logOption, Option<bool> jsonOption, Option<string?> xdeltaPathOption)
    {
        var parseResult = rootCommand.Parse(args);
        // The parser repeats what was typed, which may hold a password.
        if (parseResult.Errors.Count > 0)
        {
            var secrets = OptionValues(args, "--key-password").Where(secret => secret.Length > 0).ToList();
            var shown = parseResult.Errors.Select(error => secrets.Aggregate(ArchivePaths.Mask(error.Message), (text, secret) => text.Replace(secret, "***", StringComparison.Ordinal))).ToList();
            if (secrets.Count > 0 || !shown.SequenceEqual(parseResult.Errors.Select(error => error.Message)))
            {
                foreach (var message in shown) await Console.Error.WriteLineAsync(message);
                return 1;
            }
        }
        else
        {
            CliPaths.Configure(parseResult);
        }
        LogService.Verbose = parseResult.GetValue(verboseOption);
        JsonOutput = parseResult.GetValue(jsonOption);
        XDeltaPathOverride = parseResult.GetValue(xdeltaPathOption);
        // Interactive mode runs many commands in one process: nothing from the previous command may stay configured.
        G3MLib.Modding.XDelta.XDeltaService.DefaultExecutablePath = null;
        LogService.Suppress = JsonOutput;
        G3MLib.Modding.Logging.LogService.Verbose = LogService.Verbose;
        G3MLib.Modding.Logging.LogService.Suppress = LogService.Suppress;
        // Extract the bundled xdelta only for commands that can run it, never for --help, --version or info.
        if (parseResult.Action is not HelpAction && TopLevelCommandName(parseResult) is "patch" or "xpatch" or "execute" or "diff")
        {
            EmbeddedXDeltaPathProvider.TryConfigure();
        }
        try
        {
            // These are used where they are named; inside an archive they would become folders that spell out its password.
            foreach (var name in (string[])["--log", "-l", "--cache", "--xdelta-path"])
                foreach (var value in OptionValues(args, name)) ToolPaths.RequireDiskPath(value, name);
        }
        catch (InvalidDataException exception)
        {
            PatchCommand.WriteErrorJsonOrText(CommandPath(parseResult), exception.Message);
            return 1;
        }
        LogService.SetFileLogging(ResolveLogPath(parseResult.CommandResult.Command.Name, parseResult.GetValue(logOption)));
        using var cancellation = new CancellationTokenSource();
        s_cancellation = cancellation;
        Cancellation = cancellation.Token;
        try
        {
            var exitCode = await parseResult.InvokeAsync(s_invocation);
            if (!cancellation.IsCancellationRequested) return exitCode;
            await Console.Error.WriteLineAsync("Cancelled.");
            Environment.ExitCode = 130;
            return 130;
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            await Console.Error.WriteLineAsync("Cancelled.");
            Environment.ExitCode = 130;
            return 130;
        }
        catch (Exception exception)
        {
            // Commands report their expected failures themselves; anything else ends as an error line, not a stack trace.
            PatchCommand.WriteErrorJsonOrText(CommandPath(parseResult), exception.Message);
            Environment.ExitCode = 1;
            return 1;
        }
        finally
        {
            s_cancellation = null;
            LogService.Shutdown();
        }
    }

    // What follows an option in the command line, before "--" hands the rest to another program.
    private static IEnumerable<string> OptionValues(string[] args, string name)
    {
        for (var i = 0; i < args.Length && args[i] != "--"; i++)
        {
            if (args[i] == name && i + 1 < args.Length) yield return args[i + 1];
            else if (args[i].StartsWith(name, StringComparison.Ordinal) && args[i].Length > name.Length && args[i][name.Length] is '=' or ':')
                yield return args[i][(name.Length + 1)..];
        }
    }

    private static string TopLevelCommandName(ParseResult parseResult)
    {
        var result = parseResult.CommandResult;
        while (result.Parent is CommandResult { Command: not RootCommand } parent) result = parent;
        return result.Command.Name;
    }

    private static string CommandPath(ParseResult parseResult)
    {
        List<string> names = [];
        for (SymbolResult? result = parseResult.CommandResult; result is CommandResult { Command: not RootCommand } command; result = result.Parent)
        {
            names.Insert(0, command.Command.Name);
        }
        return string.Join(' ', names);
    }

    private static void ForwardModdingLog(G3MLib.Modding.Logging.ModdingLogMessage message)
    {
        switch (message.Level)
        {
            case G3MLib.Modding.Logging.ModdingLogLevel.Information:
                LogService.Info(message.Message);
                break;
            case G3MLib.Modding.Logging.ModdingLogLevel.Warning:
                LogService.Warning(message.Message);
                break;
            case G3MLib.Modding.Logging.ModdingLogLevel.Error:
                LogService.Error(message.Message);
                break;
            default:
                LogService.Log(message.Message);
                break;
        }
    }

    private static void ForwardModdingProgress(G3MLib.Modding.Logging.ModdingProgress progress)
    {
        if (progress.IsComplete)
        {
            LogService.ProgressComplete();
            return;
        }

        LogService.SetOperation(progress.Operation);
        LogService.Progress(progress.Current, progress.Total);
    }

    internal static string[] ParseCommandLine(string input)
    {
        List<string> args = [];
        var currentArg = new StringBuilder();
        var inQuotes = false;
        var hasArgument = false;
        foreach (var c in input)
        {
            if (c == '"')
            {
                inQuotes = !inQuotes;
                hasArgument = true;
            }
            else if (char.IsWhiteSpace(c) && !inQuotes)
            {
                if (hasArgument)
                {
                    args.Add(currentArg.ToString());
                    currentArg.Clear();
                    hasArgument = false;
                }
            }
            else
            {
                currentArg.Append(c);
                hasArgument = true;
            }
        }
        if (hasArgument)
        {
            args.Add(currentArg.ToString());
        }
        return [.. args];
    }

    private static string? ResolveLogPath(string commandName, string? requestedPath)
    {
        if (string.IsNullOrWhiteSpace(requestedPath))
        {
            return null;
        }
        if (!requestedPath.Equals("default", StringComparison.OrdinalIgnoreCase))
        {
            return Path.GetFullPath(requestedPath);
        }
        var timestamp = DateTime.Now.ToString("yyyyMMdd_HHmmss", System.Globalization.CultureInfo.InvariantCulture);
        return Path.Combine(PlatformUtil.GetExecutableDirectory(), "logs", commandName + "_" + timestamp + ".log");
    }
}
