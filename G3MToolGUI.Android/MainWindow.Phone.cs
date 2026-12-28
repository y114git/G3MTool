using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Threading;
using G3MLib.Modding.Logging;

namespace G3MToolGUI;

// The window on a phone or tablet: larger targets for fingers, one column on a narrow screen, and file access.
public sealed partial class MainWindow
{
    private const double NarrowWidth = 620;
    private const double TouchSize = 44;

    private static readonly string PickedFiles = Path.Combine(Path.GetTempPath(), "picked");
    private readonly Dictionary<Control, (int Row, int Column, int Span)> _places = [];
    private bool? _narrow;

    partial void PreparePhone()
    {
        var app = Part<Application>(Application.Current);
        app.RequestedThemeVariant = ThemeVariant.Dark; // the colors of the window are made for it
        Foreground = Part<IBrush>(app.FindResource("TextBrush"));
        foreach (var type in (Type[])[typeof(Button), typeof(TextBox), typeof(ComboBox), typeof(ComboBoxItem)])
        {
            app.Styles.Add(new Style(x => x.OfType(type).Not(link => link.Class("website")))
            {
                Setters =
                {
                    new Avalonia.Styling.Setter(MinHeightProperty, TouchSize),
                    new Avalonia.Styling.Setter(VerticalContentAlignmentProperty, VerticalAlignment.Center),
                },
            });
        }

        try
        {
            Directory.Delete(PickedFiles, recursive: true); // copies of earlier runs
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // none, or the system cleans its cache itself
        }

        OperationPicker.HorizontalAlignment = AdvancedExpander.HorizontalAlignment = HorizontalAlignment.Stretch;
        AdvancedExpander.Margin = new Thickness(0, 8, 0, 0);
        foreach (var panel in (WrapPanel[])[InputOptionsPanel, MergeOptionsPanel])
        {
            // A fixed slot stays empty for a hidden option
            panel.ItemHeight = panel.ItemWidth = double.NaN;
            foreach (var option in panel.Children) (option.Margin, option.MinWidth) = (new Thickness(0, 6), 205);
        }

        // A short screen has no room for a header that stays
        var content = Part<StackPanel>(ContentScroll.Content);
        Part<Grid>(TopBar.Parent).Children.Remove(TopBar);
        content.Children.Insert(0, TopBar);
        ContentScroll.Margin = default;

        Part<Grid>(ActivityCard.Child).Children[0].VerticalAlignment = VerticalAlignment.Center;

        // A long summary takes its own line above the bar
        var progress = Part<Grid>(ProgressText.Parent);
        progress.RowDefinitions = new RowDefinitions("Auto,Auto,Auto");
        ProgressText.TextWrapping = TextWrapping.Wrap;
        ProgressText.Margin = new Thickness(0, 0, 0, 8);
        Grid.SetColumnSpan(ProgressText, 3);
        Grid.SetRow(OperationProgress, 1);
        Grid.SetColumnSpan(OperationProgress, 2);
        Grid.SetColumn(OperationProgress, 0);
        Grid.SetRow(ProgressPercentText, 1);

        // The page moves down to the activity while an operation runs, so its cancel button is there too
        Part<StackPanel>(CancelButton.Parent).Children.Remove(CancelButton);
        CancelButton.Margin = new Thickness(0, 8, 0, 0);
        Grid.SetRow(CancelButton, 2);
        Grid.SetColumnSpan(CancelButton, 3);
        progress.Children.Add(CancelButton);

        SizeChanged += (_, e) => SetNarrow(e.NewSize.Width < NarrowWidth);
        CancelButton.PropertyChanged += (_, e) =>
        {
            if (e.Property != IsVisibleProperty) return;
            AndroidDevice.KeepScreenOn(CancelButton.IsVisible);
            Dispatcher.UIThread.Post(() => ActivityCard.BringIntoView(), DispatcherPriority.Loaded);
        };
        Loaded += (_, _) => Observe(AskFileAccessAsync());
    }

    private static T Part<T>(object? part) where T : class => part as T ?? throw new InvalidOperationException($"The window has no {typeof(T).Name} here.");

    private void SetNarrow(bool narrow)
    {
        if (_narrow == narrow) return;
        _narrow = narrow;
        Part<Grid>(TopBar.FindLogicalAncestorOfType<Grid>()).Margin = narrow ? new Thickness(12, 8) : new Thickness(24, 16);
        TopBar.RowDefinitions = new RowDefinitions(narrow ? "Auto,Auto" : "Auto");
        PageHeader.RowDefinitions = new RowDefinitions(narrow ? "Auto,Auto" : "Auto");
        PageHeader.RowSpacing = narrow ? 8 : 0;
        foreach (var side in TopBar.Children.Where(child => child != Logo)) Grid.SetRow(side, narrow ? 1 : 0);
        var buttons = PageHeader.Children[1];
        Grid.SetRow(buttons, narrow ? 1 : 0);
        Grid.SetColumn(buttons, narrow ? 0 : 1);
        Stack(Part<Grid>(OperationCard.Child), narrow);
        Stack(Part<Grid>(AdvancedExpander.Content), narrow);
    }

    // Beside each other a label, a field and its button leave the field too small on a phone: the label moves to a line above.
    private void Stack(Grid grid, bool narrow)
    {
        foreach (var child in grid.Children)
        {
            if (!_places.TryGetValue(child, out var place)) _places[child] = place = (Grid.GetRow(child), Grid.GetColumn(child), Grid.GetColumnSpan(child));
            var isLabel = place.Column == 0;
            var isField = place.Column == 1;
            Grid.SetRow(child, narrow ? place.Row * 2 + (isLabel ? 0 : 1) : place.Row);
            Grid.SetColumn(child, narrow && isField ? 0 : place.Column);
            Grid.SetColumnSpan(child, narrow && isLabel ? 3 : narrow && isField ? place.Span + 1 : place.Span);
            if (child is TextBlock) child.Margin = narrow ? new Thickness(0, 8, 0, 4) : default;
        }

        if (!_places.TryGetValue(grid, out var size)) _places[grid] = size = (grid.RowDefinitions.Count, (int)grid.ColumnDefinitions[0].Width.Value, 0);
        grid.RowDefinitions = [.. Enumerable.Range(0, narrow ? size.Row * 2 : size.Row).Select(_ => new RowDefinition(GridLength.Auto))];
        grid.RowSpacing = narrow ? 0 : 4;
        // The first column stays, empty: the fields start in it
        grid.ColumnDefinitions[0].Width = new GridLength(narrow ? 0 : size.Column);
        grid.ColumnSpacing = narrow ? 4 : 10;
    }

    // Files are used where they are, so the app asks at start until it has the access.
    private async Task AskFileAccessAsync()
    {
        if (AndroidDevice.HasFileAccess) return;
        var answer = await ShowScriptInputAsync("File access", "G3MTool reads and writes data files and patches in their own folders. Allow access to all files on the next page?", "", false, true);
        if (answer is not null) AndroidDevice.RequestFileAccess();
    }

    /// <summary>The path of a picked file. A file without one (a cloud drive) is copied to the app's cache.</summary>
    private static async Task<string?> OpenedPathAsync(IStorageFile file)
    {
        if (AndroidDevice.LocalPath(file.Path) is { } path) return path;
        var folder = Directory.CreateDirectory(Path.Combine(PickedFiles, Guid.NewGuid().ToString("N")[..8])).FullName;
        var copy = Path.Combine(folder, string.Concat(file.Name.Split(Path.GetInvalidFileNameChars())));
        await using var from = await file.OpenReadAsync();
        await using var to = File.Create(copy);
        await from.CopyToAsync(to);
        return copy;
    }

    private string? SavedPath(IStorageFile? file)
    {
        if (file is null || PickedPath(file) is not { } path) return null;
        // Android makes the file at once, and xdelta never writes over an existing one
        if (new FileInfo(path) is { Exists: true, Length: 0 }) File.Delete(path);
        return path;
    }

    private string? PickedFolder(IStorageFolder folder) => PickedPath(folder);

    private string? PickedPath(IStorageItem item)
    {
        if (AndroidDevice.LocalPath(item.Path) is { } path) return path;
        AddLog(new ModdingLogMessage { Level = ModdingLogLevel.Error, Message = "This place gives no file path. Choose a folder of the device." });
        return null;
    }
}
