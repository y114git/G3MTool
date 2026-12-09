using G3MLib.DataFile;
using G3MLib.DataFile.Scripting;
using G3MLib.Modding.Logging;
using G3MToolCLI.Services.Execution;

namespace G3MToolGUI.Services;

public sealed record ScriptExecutionResult(bool Success, string? Error = null);

/// <summary>What a script run may use besides its files: a host for dialogs and pickers, and a time limit.</summary>
public sealed record ScriptRunSettings(ScriptInteraction? Interaction = null, TimeSpan? Timeout = null);

public static class ScriptExecutionService
{
    /// <summary>
    /// Runs a script. <paramref name="outputPath"/> is a folder that receives the script's exports, or a data file to save (see <see cref="ScriptOutputTarget"/>).
    /// Cancelling the token stops the script at its next library call and throws <see cref="OperationCanceledException"/>; a <see cref="ScriptRunSettings.Timeout"/> ends it with an error.
    /// </summary>
    public static async Task<ScriptExecutionResult> RunAsync(string scriptPath, string? dataPath, string? outputPath, IReadOnlyList<string> arguments, ScriptRunSettings? settings = null, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(scriptPath)) return new(false, "Script was not found.");
        if (dataPath is not null && !File.Exists(dataPath)) return new(false, "Data file was not found.");
        var (savePath, exportDirectory) = ScriptOutputTarget.Resolve(outputPath);
        if (dataPath is not null && savePath is null) LogService.Warning("The data file will not be saved. Set an output file to save it.");

        GameMakerData? data = null;
        GuiScriptGlobals? globals = null;
        try
        {
            if (dataPath is not null)
            {
                LogService.Info("Loading data file: " + dataPath);
                using FileStream input = new(dataPath, FileMode.Open, FileAccess.Read, FileShare.Read);
                data = await GameMakerIO.ReadAsync(input, null, cancellationToken);
            }

            var fullScriptPath = Path.GetFullPath(scriptPath);
            var exports = exportDirectory ?? (savePath is null ? null : Path.GetDirectoryName(savePath));
            if (!string.IsNullOrEmpty(exports)) Directory.CreateDirectory(exports);
            globals = new(data, dataPath ?? fullScriptPath, fullScriptPath, exports, arguments is [var firstArgument, ..] ? firstArgument : null) { Interaction = settings?.Interaction };
            var result = await ScriptRunner.RunAsync(fullScriptPath, globals, cancellationToken, settings?.Timeout);
            if (result.Cancelled && cancellationToken.IsCancellationRequested) throw new OperationCanceledException(cancellationToken);
            if (!result.Success) return new(false, result.Error);

            if (globals.Data is not null && savePath is not null)
            {
                G3MLib.Modding.Patching.PatchInputService.WriteDataFile(globals.Data, savePath, dataPath);
            }

            return new(true);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return new(false, "Script execution failed: " + exception.Message);
        }
        finally
        {
            if (!ReferenceEquals(data, globals?.Data)) globals?.Data?.Dispose();
            data?.Dispose();
        }
    }
}

/// <summary>Script globals of the window: dialogs and pickers go through <see cref="ScriptInteraction"/>, and without one they throw.</summary>
public sealed class GuiScriptGlobals : ScriptGlobals
{
    public GuiScriptGlobals(GameMakerData? data, string filePath, string scriptPath, string? exportDirectory, string? inputDirectory)
        : base(data, filePath, scriptPath)
    {
        ExePath = Path.GetDirectoryName(scriptPath) ?? Environment.CurrentDirectory;
        DataFilePath = data is null ? string.Empty : filePath;
        OutputDir = exportDirectory ?? string.Empty;
        InputDir = inputDirectory ?? string.Empty;
        MessageHandler = message => LogService.Info("[Script] " + message);
        WarningHandler = message => LogService.Warning("[Script] " + message);
    }

    public ScriptInteraction? Interaction { get; init; }

    public override bool Verbose => true;

    public override bool ScriptQuestion(string message) => Wait(RequireInteraction().Question(message));

    public override string? ScriptInputDialog(string title, string label, string defaultInput, string cancelText, string submitText, bool isMultiline, bool preventClose) =>
        WaitForText(RequireInteraction().Input(title, label, defaultInput, isMultiline));

    public override string? SimpleTextInput(string title, string label, string defaultValue, bool allowMultiline, bool showDialog = true) =>
        showDialog ? WaitForText(RequireInteraction().Input(title, label, defaultValue, allowMultiline)) : defaultValue;

    public override string? PromptLoadFile(string defaultExt, string filter) => WaitForText(RequireInteraction().OpenFile(filter, string.Empty));

    public override string? PromptSaveFile(string defaultExt, string filter) => WaitForText(RequireInteraction().SaveFile(filter, string.Empty));

    public override string? PromptChooseDirectory() => WaitForText(RequireInteraction().ChooseDirectory());

    protected override void ReportProgress(string label, string status, int value, double maximum)
    {
        if (!string.IsNullOrEmpty(status)) LogService.SetOperation(status);
        LogService.Progress(value, (int)maximum);
    }

    // A script waiting for the user must still end when the operation is cancelled.
    private T Wait<T>(Task<T> task) => task.WaitAsync(CancellationToken).GetAwaiter().GetResult();

    // A cancelled dialog or picker gives null, which scripts test for.
    private string? WaitForText(Task<string?> task) => Wait(task);

    private ScriptInteraction RequireInteraction() => Interaction ?? throw new ScriptException("Interactive script input requires a window host.");
}
