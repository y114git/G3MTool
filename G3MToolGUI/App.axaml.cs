using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;

namespace G3MToolGUI;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
#if ANDROID
        if (ApplicationLifetime is IActivityApplicationLifetime activity) activity.MainViewFactory = Window.Screen;
#else
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var window = new MainWindow();
            desktop.MainWindow = window;
            window.Loaded += window.StartUpdates;
        }
#endif

        base.OnFrameworkInitializationCompleted();
    }
}
