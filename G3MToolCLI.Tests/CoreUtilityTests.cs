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

    [Fact("CoreUtilityTests.cs", 21)]
    public void ExecutableDirectoryExists()
    {
        Assert.True(Directory.Exists(PlatformUtil.GetExecutableDirectory()));
        var expected = Environment.ProcessPath is null || string.Equals(Path.GetFileNameWithoutExtension(Environment.ProcessPath), "dotnet", StringComparison.OrdinalIgnoreCase)
            ? AppContext.BaseDirectory : Path.GetDirectoryName(Environment.ProcessPath)!;
        Assert.Equal(expected, PlatformUtil.GetExecutableDirectory());
    }
}
