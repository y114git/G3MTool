using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Media;

namespace G3MToolGUI;

public sealed partial class MainWindow
{
    private const double NarrowWidth = 720;
    private readonly Dictionary<Control, (int Row, int Column, int Span)> _places = [];
    private bool? _narrow;

    internal void PhoneLayout()
    {
        OperationPicker.HorizontalAlignment = AdvancedExpander.HorizontalAlignment = HorizontalAlignment.Stretch;
        AdvancedExpander.Margin = new Thickness(0, 8, 0, 0);
        foreach (var panel in (WrapPanel[])[InputOptionsPanel, MergeOptionsPanel])
            foreach (var option in panel.Children) option.Margin = new Thickness(0, 6);

        // A short screen has no room for a header that stays
        var content = Part<StackPanel>(ContentScroll.Content);
        Part<Grid>(TopBar.Parent).Children.Remove(TopBar);
        content.Children.Insert(0, TopBar);
        ContentScroll.Margin = default;

        UpdateLinks.Spacing = 8;
        Tapped += TouchTarget.OnTapped;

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
        var activity = Part<Grid>(ActivityCard.Child);
        activity.RowDefinitions = new RowDefinitions(narrow ? "Auto,Auto,Auto,Auto" : "Auto,Auto,Auto");
        Grid.SetRow(ActivityActions, narrow ? 1 : 0);
        Grid.SetColumn(ActivityActions, narrow ? 0 : 1);
        Grid.SetColumnSpan(ActivityActions, narrow ? 2 : 1);
        ActivityActions.Margin = narrow ? new Thickness(0, 8, 0, 0) : default;
        Grid.SetRow(Part<Grid>(ProgressText.Parent), narrow ? 2 : 1);
        Grid.SetRow(LogPanel, narrow ? 3 : 2);
        var fields = Part<Grid>(OperationCard.Child);
        Stack(fields, narrow);
        PlaceStudioButton(OriginalStudioButton, OriginalBrowseButton);
        PlaceStudioButton(PrimaryStudioButton, PrimaryBrowseButton);
        Stack(Part<Grid>(AdvancedExpander.Content), narrow);
    }

    private void PlaceStudioButton(Button studio, Button browse)
    {
        var group = Part<StackPanel>(browse.Parent);
        var grid = Part<Grid>(group.Parent);
        Part<Panel>(studio.Parent).Children.Remove(studio);
        if (_narrow == true)
        {
            Grid.SetRow(studio, Grid.GetRow(group) + 1);
            Grid.SetColumnSpan(studio, 3);
            studio.Margin = new Thickness(0, 4, 0, 0);
            grid.Children.Add(studio);
        }
        else
        {
            studio.Margin = default;
            group.Children.Add(studio);
        }
    }

    // Beside each other a label, a field and its button leave the field too small on a phone: the label moves to a line above.
    private void Stack(Grid grid, bool narrow)
    {
        foreach (var child in grid.Children)
        {
            if (child == OriginalStudioButton || child == PrimaryStudioButton) continue;
            if (!_places.TryGetValue(child, out var place)) _places[child] = place = (Grid.GetRow(child), Grid.GetColumn(child), Grid.GetColumnSpan(child));
            var isLabel = place.Column == 0;
            var isField = place.Column == 1;
            Grid.SetRow(child, narrow ? place.Row * 3 + (isLabel ? 0 : 1) : place.Row);
            Grid.SetColumn(child, narrow && isField ? 0 : place.Column);
            Grid.SetColumnSpan(child, narrow && isLabel ? 3 : narrow && isField ? place.Span + 1 : place.Span);
            if (child is TextBlock) child.Margin = narrow ? new Thickness(0, 8, 0, 4) : default;
        }

        if (!_places.TryGetValue(grid, out var size)) _places[grid] = size = (grid.RowDefinitions.Count, (int)grid.ColumnDefinitions[0].Width.Value, 0);
        grid.RowDefinitions = [.. Enumerable.Range(0, narrow ? size.Row * 3 : size.Row).Select(_ => new RowDefinition(GridLength.Auto))];
        grid.RowSpacing = narrow ? 0 : 8;
        // The first column stays, empty: the fields start in it
        grid.ColumnDefinitions[0].Width = new GridLength(narrow ? 0 : size.Column);
        grid.ColumnSpacing = narrow ? 4 : 10;
    }
}
