using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace G3MToolGUI;

/// <summary>
/// Android has no windows. This type hides Avalonia's Window inside the G3MToolGUI namespace (a type of the enclosing namespace wins over one
/// a using brings in), so the desktop code compiles as it is: the main window fills the screen, and a dialog is a card over it.
/// </summary>
public class Window : ContentControl
{
    private static Panel? s_screen;
    private TaskCompletionSource<object?>? _result;
    private Border? _layer;

    protected override Type StyleKeyOverride => typeof(ContentControl);

    private static IBrush ThemeBrush(string key) => Application.Current?.FindResource(key) as IBrush
        ?? throw new InvalidOperationException($"Missing brush: {key}");

    public Window()
    {
        Foreground = ThemeBrush("TextBrush");
        FontSize = 14 * Math.Clamp(AndroidDevice.Activity.Resources?.Configuration?.FontScale ?? 1, 1, 1.3);
    }

    public string? Title { get; set; }
    public SizeToContent SizeToContent { get; set; }
    public bool CanResize { get; set; }
    public bool ShowInTaskbar { get; set; }
    public WindowStartupLocation WindowStartupLocation { get; set; }

    public event EventHandler? Opened;

    // The main window stays for as long as the app runs, and nothing on the desktop side listens to these for a dialog.
#pragma warning disable CA1822 // the shared code subscribes to them on an instance
    public event EventHandler? Closed { add { } remove { } }
    public event EventHandler<CancelEventArgs>? Closing { add { } remove { } }
#pragma warning restore CA1822

    public IStorageProvider StorageProvider => (TopLevel.GetTopLevel(this) ?? throw new InvalidOperationException("The window is not shown.")).StorageProvider;

    /// <summary>The one view of the app. Android can make the activity again: the same view is handed out each time.</summary>
    public static Control Screen()
    {
        if (s_screen is not null)
        {
            (s_screen.Parent as ContentControl)?.SetValue(ContentProperty, null);
            return s_screen;
        }

#pragma warning disable CA2000 // the main window lives as long as the app
        var screen = new Panel { Children = { new MainWindow() } };
#pragma warning restore CA2000
        var window = (MainWindow)screen.Children[0];
        window.Loaded += window.StartUpdates;
        screen.AttachedToVisualTree += (_, _) =>
        {
            if (TopLevel.GetTopLevel(screen) is { } root) Follow(root, screen);
        };
        return s_screen = screen;
    }

    public void Close() => Close(null);

    public void Close(object? result)
    {
        if (_result is null || _layer is null) return;
        s_screen?.Children.Remove(_layer);
        _result.TrySetResult(result);
    }

    public async Task<TResult?> ShowDialog<TResult>(Window owner)
    {
        Tapped += TouchTarget.OnTapped;
        _result = new(TaskCreationOptions.RunContinuationsAsynchronously);
        // The width the desktop code asks for bounds the card: it is wider than a phone.
        var width = Width;
        (Width, MinWidth) = (double.NaN, 0);
        TextBlock title = new() { Text = Title, FontSize = 18, FontWeight = FontWeight.SemiBold, Margin = new Thickness(20, 16, 20, 0), TextWrapping = TextWrapping.Wrap };
        DockPanel.SetDock(title, Dock.Top);
        Border card = new()
        {
            Classes = { "card" },
            Background = ThemeBrush("WindowBackgroundBrush"),
            Padding = default,
            MaxWidth = width,
            Margin = new Thickness(16),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new DockPanel { Children = { title, this } }
        };
        // The dim keeps taps off the page under it.
        _layer = new Border { Background = new SolidColorBrush(Colors.Black, 0.55), Child = card };
        var focus = TopLevel.GetTopLevel(owner)?.FocusManager?.GetFocusedElement();
        var previous = s_screen?.Children.LastOrDefault() ?? owner;
        previous.IsEnabled = false;
        s_screen?.Children.Add(_layer);
        Dispatcher.UIThread.Post(() =>
        {
            this.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.IsDefault)?.Focus();
            Opened?.Invoke(this, EventArgs.Empty);
        }, DispatcherPriority.Loaded);
        var result = await _result.Task;
        previous.IsEnabled = true;
        focus?.Focus();
        return result is TResult value ? value : default;
    }

    // Keeps the page clear of the system bars, the camera cutout and the on-screen keyboard, and takes the back gesture.
    private static void Follow(TopLevel root, Panel screen)
    {
        var keyboard = 0.0;
        root.Background = ThemeBrush("WindowBackgroundBrush"); // also behind the system bars
        root.InsetsManager?.SafeAreaChanged += Fit;
        root.ScalingChanged += Fit; // before the first layout the scale the safe area is computed with is still 1
        root.InputPane?.StateChanged += OnKeyboard;
        root.BackRequested += OnBack;
        screen.DetachedFromVisualTree += Detach;
        Fit(root, EventArgs.Empty);

        void Fit(object? sender, EventArgs e)
        {
            var safe = root.InsetsManager?.SafeAreaPadding ?? default;
            screen.Margin = new Thickness(safe.Left, safe.Top, safe.Right, Math.Max(safe.Bottom, keyboard));
        }

        void OnKeyboard(object? sender, InputPaneStateEventArgs e)
        {
            keyboard = e.NewState == InputPaneState.Open ? e.EndRect.Height : 0;
            Fit(sender, e);
            Dispatcher.UIThread.Post(() => (root.FocusManager?.GetFocusedElement() as Control)?.BringIntoView(), DispatcherPriority.Loaded);
        }

        void OnBack(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
        {
            e.Handled = true;
            if (screen.Children is [_, .., Border { Child: Border { Child: DockPanel { Children: [_, Window dialog] } } }]) dialog.Close();
            else AndroidDevice.Leave();
        }

        void Detach(object? sender, VisualTreeAttachmentEventArgs e)
        {
            screen.DetachedFromVisualTree -= Detach;
            root.InsetsManager?.SafeAreaChanged -= Fit;
            root.ScalingChanged -= Fit;
            root.InputPane?.StateChanged -= OnKeyboard;
            root.BackRequested -= OnBack;
        }
    }
}
