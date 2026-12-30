using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace G3MToolGUI.Tests;

[Collection("LastFolder")]
public sealed class LayoutTests
{
    private const BindingFlags Flags = BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
    private static readonly (int Width, int Height)[] Sizes =
    [
        (360, 640), (360, 780), (432, 960), (700, 900), (800, 1280), (1280, 800), (780, 360), (640, 360),
        (760, 560), (850, 680), (1440, 900)
    ];

    [Fact]
    public async Task TapBesideCompactButtonOpensSettings()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(MainWindowTests));
        await session.Dispatch(() =>
        {
            using var window = new MainWindow { MinWidth = 0, Width = 360 };
            typeof(MainWindow).GetMethod("PhoneLayout", Flags)!.Invoke(window, null);
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var link = window.FindControl<Button>("UpdatesButton")!;
            var point = link.TranslatePoint(new Point(10, -3), window)!.Value;
            window.MouseDown(point, MouseButton.Left);
            window.MouseUp(point, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            var dialog = Assert.Single(window.OwnedWindows);
            Assert.Equal("G3MTool updates", dialog.Title);
            dialog.Close();
            window.Close();
        }, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task WindowsFitAtNormalAndLargeTextSizes()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(MainWindowTests));
        await session.Dispatch(async () =>
        {
            foreach (var scale in (double[])[1, 1.3])
            {
                foreach (var (width, height) in Sizes)
                {
                    var phone = width is not (760 or 850 or 1440);
                    using var window = new MainWindow { MinWidth = 0, MinHeight = 0, Width = width, Height = height, FontSize = 14 * scale };
                    object? Call(string name, params object[] args) => typeof(MainWindow).GetMethod(name, Flags)!.Invoke(window, args);
                    if (phone) Call("PhoneLayout");
                    window.Show();
                    var size = $"{width}x{height}-{scale}";
                    void Check(Window view, string name)
                    {
                        Dispatcher.UIThread.RunJobs();
                        view.UpdateLayout();
                        CheckBounds(view, $"{size}-{name}");
                        if (Environment.GetEnvironmentVariable("G3MTOOL_SHOTS") is not { } folder) return;
                        using var image = new RenderTargetBitmap(new PixelSize((int)view.Bounds.Width, (int)view.Bounds.Height));
                        image.Render(view);
                        image.Save(Path.Combine(folder, $"{size}-{name}.png"), new PngBitmapEncoderOptions());
                    }

                    Check(window, "main");
                    var scroll = window.FindControl<ScrollViewer>("ContentScroll")!;
                    var viewport = scroll.Viewport.Width;
                    var picker = window.FindControl<ComboBox>("OperationPicker")!;
                    window.FindControl<Expander>("AdvancedExpander")!.IsExpanded = true;
                    for (var i = 0; i < picker.ItemCount; i++)
                    {
                        picker.SelectedIndex = i;
                        window.FindControl<Button>("OriginalStudioButton")!.IsVisible = window.FindControl<TextBox>("OriginalPathBox")!.IsVisible;
                        Check(window, $"operation-{i}");
                        var batch = window.FindControl<CheckBox>("BatchModeCheck")!;
                        if (!batch.IsVisible) continue;
                        batch.IsChecked = true;
                        batch.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                        Check(window, $"batch-{i}");
                        batch.IsChecked = false;
                        batch.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                    }

                    window.FindControl<Button>("ExpandLogsButton")!.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                    window.FindControl<TextBlock>("ProgressText")!.Text = new string('a', 250);
                    Check(window, "activity");
                    Assert.Equal(viewport, scroll.Viewport.Width);
                    foreach (var name in (string[])["settings", "offer", "input", "question", "password", "archive"])
                    {
                        Task task;
                        if (name == "offer")
                        {
                            var offer = (Window)Call("OfferDialog", "1.2.0", "1.1.0", phone)!;
                            task = offer.ShowDialog<string>(window);
                        }
                        else if (name == "settings") task = (Task)Call("ShowUpdatesAsync")!;
                        else if (name == "archive") task = (Task)Call("ShowEntryChoiceAsync", [(string[])["data.win", "game.droid"]])!;
                        else task = (Task)Call("ShowScriptInputAsync", "Script", new string('a', 500), "", name == "input", name == "question", name == "password")!;
                        var dialog = window.OwnedWindows.Single();
                        dialog.FontSize = 14 * scale;
                        var content = (Control)dialog.Content!;
                        content.MinWidth = content.MaxWidth = Math.Min(dialog.Width, width - 36);
                        content.MaxHeight = height - 100;
                        dialog.SizeToContent = SizeToContent.WidthAndHeight;
                        Check(dialog, name);
                        if (name is "settings" or "offer")
                        {
                            var buttons = dialog.GetVisualDescendants().OfType<Button>().Where(b => b.TemplatedParent is null).ToArray();
                            Assert.Contains("primary", buttons.Single(b => b.IsDefault).Classes);
                            Assert.Equal(name == "settings" ? "Cancel" : "Later", buttons.Single(b => b.IsCancel).Content);
                            buttons.First().Focus();
                            dialog.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
                            Assert.False(dialog.IsVisible);
                        }
                        else dialog.Close();
                        await task;
                    }
                    window.Close();
                }
            }
            return true; // Dispatch waits only for a Func<Task<T>>: without a result the test would end at its first await
        }, TestContext.Current.CancellationToken);
    }

    private static void CheckBounds(Window view, string tag)
    {
        Rect Box(Control c) => new(c.TranslatePoint(default, view)!.Value, c.Bounds.Size);
        var controls = view.GetVisualDescendants().OfType<Control>().Where(c => c.IsEffectivelyVisible && c.Bounds.Width > 0 && c.Bounds.Height > 0).ToList();
        var items = controls.Where(c => c.TemplatedParent is null && (c is Button or TextBox or ComboBox or ListBox or ProgressBar || c.Name is "ProgressText" or "ProgressPercentText")).ToList();
        foreach (var item in items)
        {
            var rect = Box(item);
            var parent = (Control)item.GetVisualParent()!;
            Assert.True(Box(parent).Inflate(1).Contains(rect), $"{tag} {item.Name ?? item.ToString()} {rect} outside {parent} {Box(parent)}");
            foreach (var other in items.TakeWhile(c => c != item))
                Assert.False(rect.Inflate(2).Intersects(Box(other)), $"{tag} {item.Name ?? item.ToString()} {rect} touches {other.Name ?? other.ToString()} {Box(other)}");
            if (item.Classes.Contains("social")) Assert.Equal(rect.Width, rect.Height);
        }
        foreach (var check in controls.OfType<CheckBox>())
        {
            var mark = Box(check.GetVisualDescendants().OfType<Border>().First(b => b.Name == "NormalRectangle")).Center.Y;
            var text = Box(check.GetVisualDescendants().OfType<TextBlock>().First()).Center.Y;
            Assert.True(Math.Abs(mark - text) <= 3, $"{tag} {check.Content} is {text - mark} below its box");
        }
        foreach (var bar in controls.OfType<ScrollBar>())
        {
            var viewer = bar.FindAncestorOfType<ScrollViewer>();
            if (viewer?.Presenter is ScrollContentPresenter presenter)
                Assert.False(Box(bar).Intersects(Box(presenter)), $"{tag} scroll bar covers content");
        }
    }
}
