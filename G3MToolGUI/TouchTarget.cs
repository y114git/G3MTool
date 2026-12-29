using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.VisualTree;

namespace G3MToolGUI;

internal static class TouchTarget
{
    // Only taps in the space beside a control need help. Leave drags and direct taps to the control.
    internal static void OnTapped(object? sender, TappedEventArgs e)
    {
        if (sender is not Control root || e.Source is not Visual source ||
            source.GetSelfAndVisualAncestors().Any(c => c is Button or ComboBox or TextBox or ListBox or ScrollBar)) return;

        var at = e.GetPosition(root);
        Control? target = null;
        var nearest = double.PositiveInfinity;
        foreach (var control in root.GetVisualDescendants().OfType<Control>())
        {
            if (control is not (Button or TextBox or ComboBox) || !control.IsEffectivelyVisible ||
                !control.IsEffectivelyEnabled || !control.IsHitTestVisible || control.Bounds.Width <= 0 || control.Bounds.Height <= 0 ||
                control.TranslatePoint(default, root) is not { } origin) continue;
            var box = new Rect(origin, control.Bounds.Size);
            var dx = Math.Max(0, Math.Abs(at.X - box.Center.X) - box.Width / 2);
            var dy = Math.Max(0, Math.Abs(at.Y - box.Center.Y) - box.Height / 2);
            if (dx > Math.Max(0, (44 - box.Width) / 2) || dy > Math.Max(0, (44 - box.Height) / 2)) continue;
            var distance = dx * dx + dy * dy;
            if (distance < nearest) (target, nearest) = (control, distance);
        }
        if (target is null) return;
        target.Focus();
        if (target is ComboBox combo) combo.IsDropDownOpen = true;
        else if (target is Button button)
        {
            var peer = ControlAutomationPeer.CreatePeerForElement(button);
            if (peer.GetProvider<IToggleProvider>() is { } toggle) toggle.Toggle();
            else peer.GetProvider<IInvokeProvider>()?.Invoke();
        }
        e.Handled = true;
    }
}
