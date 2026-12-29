namespace G3MToolGUI.Services;

public sealed class ScriptInteraction
{
    public required Func<string, Task<bool>> Question { get; init; }
    public required Func<string, string, string, bool, Task<string?>> Input { get; init; }
    public required Func<string, string, Task<string?>> OpenFile { get; init; }
    public required Func<string, string, Task<string?>> SaveFile { get; init; }
    public required Func<Task<string?>> ChooseDirectory { get; init; }
    /// <summary>Asks for the password of an archive; null when the user cancels.</summary>
    public Func<string, string?>? Password { get; init; }
    /// <summary>Asks which of the entries of an archive to open; null when the user cancels.</summary>
    public Func<IReadOnlyList<string>, string?>? Choose { get; init; }
}
