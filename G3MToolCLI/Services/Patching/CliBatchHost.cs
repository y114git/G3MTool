using G3MToolCLI.Services.Execution;

namespace G3MToolCLI.Services.Patching;

internal static class CliBatchHost
{
    public static BatchHost Create() => new(
        ScriptPatchInputService.MaterializeDataAsync,
        ScriptPatchInputService.MergeAsync,
        EmbeddedXDeltaPathProvider.Resolve);
}
