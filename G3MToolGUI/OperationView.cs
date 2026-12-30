using G3MToolGUI.Services;

namespace G3MToolGUI;

/// <summary>What the window shows for one operation: its texts, which fields it uses and which options apply.</summary>
internal sealed record OperationView
{
    public required ModdingOperation Operation { get; init; }
    public required string Title { get; init; }
    public required string Description { get; init; }
    public required string Action { get; init; }
    public required string OriginalLabel { get; init; }
    public required string PrimaryLabel { get; init; }
    public string AdditionalLabel { get; init; } = "Additional inputs";
    public required string OutputLabel { get; init; }
    public string OriginalHint { get; init; } = "Original data.win";
    public string PrimaryHint { get; init; } = string.Empty;
    public string AdditionalHint { get; init; } = "One file per line";
    public bool HasOriginal { get; init; }
    public bool HasPrimary { get; init; }
    public bool HasAdditional { get; init; }
    public bool HasOutput { get; init; }
    public bool OutputIsDirectory { get; init; }
    public bool SupportsMergeOptions { get; init; }
    public bool SupportsSequentialMerge { get; init; }
    public bool SupportsXDeltaFallback { get; init; }
    public bool SupportsReport { get; init; }
    public bool SupportsContinueOnError { get; init; }
    public bool SupportsXDeltaOutput { get; init; }
    public bool SupportsFullListing { get; init; }
    public bool SupportsXDeltaPath { get; init; } = !OperatingSystem.IsAndroid(); // apps cannot run programs from the storage there
    public bool SupportsTimeLimit { get; init; }
    public bool SupportsReportPath { get; init; }

    public static IReadOnlyList<OperationView> All { get; } =
    [
        new() { Operation = ModdingOperation.CreatePatch, Title = "Create a patch", Description = "Turn a modified data file or supported input into a portable G3M patch.", Action = "Create patch", OriginalLabel = "Original data", PrimaryLabel = "Modified input", PrimaryHint = "Modified data.win or patch input", OutputLabel = "Output patch", HasOriginal = true, HasPrimary = true, HasOutput = true, SupportsXDeltaFallback = true },
        new() { Operation = ModdingOperation.ApplyPatch, Title = "Apply a patch", Description = "Apply a G3M patch, XDelta patch, or data-file input to an original data file.", Action = "Apply patch", OriginalLabel = "Original data", PrimaryLabel = "Patch input", PrimaryHint = "G3M patch, XDelta patch or modified data.win", OutputLabel = "Patched data", HasOriginal = true, HasPrimary = true, HasOutput = true, SupportsXDeltaFallback = true },
        new() { Operation = ModdingOperation.ValidatePatch, SupportsXDeltaPath = false, Title = "Validate a patch", Description = "Check patch structure and, optionally, compatibility with an original data file.", Action = "Validate patch", OriginalLabel = "Original data (optional)", PrimaryLabel = "Patch", PrimaryHint = "Patch file (.g3mpatch)", OutputLabel = "Output", HasOriginal = true, HasPrimary = true },
        new() { Operation = ModdingOperation.MergePatches, SupportsReportPath = true, Title = "Merge patches", Description = "Combine two or more patch inputs in priority order, from lowest to highest.", Action = "Merge patches", OriginalLabel = "Original data", PrimaryLabel = "Data output (optional)", PrimaryHint = "Choose a destination", AdditionalLabel = "Patches, low → high priority", AdditionalHint = "One file per line; lower priority first", OutputLabel = "Merged patch (optional)", HasOriginal = true, HasPrimary = true, HasAdditional = true, HasOutput = true, SupportsMergeOptions = true, SupportsSequentialMerge = true, SupportsReport = true },
        new() { Operation = ModdingOperation.Compare, SupportsXDeltaPath = false, Title = "Compare files", Description = "Create a Markdown report showing resource-level differences between two files.", Action = "Create report", OriginalLabel = "First file", OriginalHint = "Data file or patch", PrimaryLabel = "Second file", PrimaryHint = "Data file or patch", OutputLabel = "Markdown report", HasOriginal = true, HasPrimary = true, HasOutput = true, SupportsReport = true },
        new() { Operation = ModdingOperation.Inspect, SupportsXDeltaPath = false, SupportsFullListing = true, Title = "Inspect a file", Description = "Read metadata and resource counts from a data file, G3M patch, or XDelta patch.", Action = "Inspect file", OriginalLabel = "Original data", PrimaryLabel = "Data file or patch", PrimaryHint = "data.win, G3M patch or XDelta patch", OutputLabel = "Output", HasPrimary = true },
        new() { Operation = ModdingOperation.BatchCreate, Title = "Create patch batch", Description = "Create a patch for every input against one original data file.", Action = "Create batch", OriginalLabel = "Original data", PrimaryLabel = "Input", AdditionalLabel = "Modified inputs", OutputLabel = "Output directory", HasOriginal = true, HasAdditional = true, HasOutput = true, OutputIsDirectory = true, SupportsXDeltaFallback = true, SupportsContinueOnError = true, SupportsXDeltaOutput = true },
        new() { Operation = ModdingOperation.BatchApply, Title = "Apply patch batch", Description = "Apply every patch independently to the same original data file.", Action = "Apply batch", OriginalLabel = "Original data", PrimaryLabel = "Input", AdditionalLabel = "Patch inputs", OutputLabel = "Output directory", HasOriginal = true, HasAdditional = true, HasOutput = true, OutputIsDirectory = true, SupportsXDeltaFallback = true, SupportsContinueOnError = true },
        new() { Operation = ModdingOperation.BatchMerge, Title = "Merge patch batches", Description = "Run independent merges. Enter one comma-separated, low-to-high patch set per line.", Action = "Merge batches", OriginalLabel = "Original data", PrimaryLabel = "Data output directory", PrimaryHint = "Choose a destination", AdditionalLabel = "Merge sets", AdditionalHint = "low.g3mpatch, high.g3mpatch", OutputLabel = "Patch output directory (optional)", HasOriginal = true, HasPrimary = true, HasAdditional = true, HasOutput = true, OutputIsDirectory = true, SupportsMergeOptions = true, SupportsReport = true, SupportsContinueOnError = true },
        new() { Operation = ModdingOperation.CreateXDelta, Title = "Create XDelta patch", Description = "Create a compact binary XDelta patch between two files.", Action = "Create XDelta", OriginalLabel = "Original file", OriginalHint = "Any file", PrimaryLabel = "Modified file", PrimaryHint = "Changed version of the original file", OutputLabel = "XDelta output", HasOriginal = true, HasPrimary = true, HasOutput = true },
        new() { Operation = ModdingOperation.ApplyXDelta, Title = "Apply XDelta patch", Description = "Apply an XDelta or VCDIFF patch to an original file.", Action = "Apply XDelta", OriginalLabel = "Original file", OriginalHint = "File the patch was made for", PrimaryLabel = "XDelta patch", PrimaryHint = "XDelta or VCDIFF patch", OutputLabel = "Output file", HasOriginal = true, HasPrimary = true, HasOutput = true },
#if !ANDROID // needs an xdelta program
        new() { Operation = ModdingOperation.RunXDelta, Title = "Run XDelta arguments", Description = "Run an advanced XDelta invocation using one argument per line.", Action = "Run XDelta", OriginalLabel = "Original data", PrimaryLabel = "Input", AdditionalLabel = "XDelta arguments", AdditionalHint = "One argument per line", OutputLabel = "Output", HasAdditional = true },
#endif
        new() { Operation = ModdingOperation.RunScript, SupportsTimeLimit = true, Title = "Run a script", Description = "Run a C# script, optionally against a data file. An output folder receives the exports, an output file also saves the data. The first argument is the script's input folder.", Action = "Run script", OriginalLabel = "Data file (optional)", OriginalHint = "data.win", PrimaryLabel = "C# script", PrimaryHint = "Script file (.csx)", AdditionalLabel = "Script arguments", AdditionalHint = "One argument per line", OutputLabel = "Output data", HasOriginal = true, HasPrimary = true, HasAdditional = true, HasOutput = true },
        new() { Operation = ModdingOperation.RunProgram, SupportsXDeltaPath = false, Title = "Run a program", Description = "Run an external program with one argument per line and capture its output in Activity.", Action = "Run program", OriginalLabel = "Original data", PrimaryLabel = "Program", PrimaryHint = "Program file", AdditionalLabel = "Program arguments", AdditionalHint = "One argument per line", OutputLabel = "Output", HasPrimary = true, HasAdditional = true }
    ];

    public override string ToString() => Title;
}
