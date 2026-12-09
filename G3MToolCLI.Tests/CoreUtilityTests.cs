using G3MToolCLI.Services.Execution;
using G3MToolCLI.Utils;

namespace G3MToolCLI.Tests;

public sealed class CoreUtilityTests
{
    [Fact]
    public void InteractiveInputKeepsQuotedSpacesAndEmptyArguments()
    {
        Assert.Equal(["patch", "merge", "my file.win", "", "x"], Program.ParseCommandLine("patch  merge \"my file.win\" \"\" x"));
        Assert.Empty(Program.ParseCommandLine("   "));
    }

    [Fact]
    public void ScriptOutputIsAFolderOrADataFile()
    {
        var directory = Directory.CreateTempSubdirectory("g3mtool-output-target-").FullName;
        try
        {
            var existingFile = Path.Combine(directory, "no-extension");
            File.WriteAllText(existingFile, "x");
            Assert.Equal((null, null), ScriptOutputTarget.Resolve(" "));
            Assert.Equal((null, directory), ScriptOutputTarget.Resolve(directory));
            Assert.Equal((null, Path.Combine(directory, "exports")), ScriptOutputTarget.Resolve(Path.Combine(directory, "exports")));
            Assert.Equal((null, Path.Combine(directory, "named") + Path.DirectorySeparatorChar), ScriptOutputTarget.Resolve(Path.Combine(directory, "named") + Path.DirectorySeparatorChar));
            Assert.Equal((Path.Combine(directory, "patched.win"), null), ScriptOutputTarget.Resolve(Path.Combine(directory, "patched.win")));
            Assert.Equal((existingFile, null), ScriptOutputTarget.Resolve(existingFile));
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact("CoreUtilityTests.cs", 21)]
    public void ExecutableDirectoryExists()
    {
        Assert.True(Directory.Exists(PlatformUtil.GetExecutableDirectory()));
        var expected = Environment.ProcessPath is null || string.Equals(Path.GetFileNameWithoutExtension(Environment.ProcessPath), "dotnet", StringComparison.OrdinalIgnoreCase)
            ? AppContext.BaseDirectory : Path.GetDirectoryName(Environment.ProcessPath)!;
        Assert.Equal(expected, PlatformUtil.GetExecutableDirectory());
    }
}
