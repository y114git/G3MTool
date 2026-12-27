using Avalonia;
using Avalonia.Threading;
using G3MToolCLI.Services.Execution;
using G3MToolGUI.Services;

namespace G3MToolGUI;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args) =>
        XDeltaProcess.IsLibraryCommand(args) ? RunXDeltaCommand(args) : BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UsePlatformDetect().LogToTrace();

    // An async Main would lose [STAThread], so the command runs on a message loop that needs no platform or window.
    private static int RunXDeltaCommand(string[] args)
    {
        var exitCode = 1;
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.Post(async () =>
        {
            try { exitCode = await XDeltaProcess.RunLibraryCommandAsync(args, EmbeddedXDeltaPathProvider.GetPath) ?? 1; }
            finally { frame.Continue = false; }
        });
        Dispatcher.CurrentDispatcher.PushFrame(frame);
        return exitCode;
    }
}
