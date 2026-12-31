using System.Reflection;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using G3MLib.Modding.Logging;
using G3MToolCLI.Services.Updates;

namespace G3MToolGUI;

public sealed partial class MainWindow
{
    private static readonly string SettingsFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "G3MTool");
    private static readonly string SettingsFile = Path.Combine(SettingsFolder, "updates.json");
#if ANDROID
    private static readonly string ApkFolder = Path.Combine(Path.GetTempPath(), "updates");
#endif
    private UpdateSettings _updates = new();
    private bool _checking;
    private bool _installing;

    internal void StartUpdates(object? sender, RoutedEventArgs e)
    {
        Loaded -= StartUpdates;
        Observe(StartUpdatesAsync());
    }

    private async Task StartUpdatesAsync()
    {
#if !ANDROID
        UpdateInstaller.CleanUp(); // before anything can fail: it also notes which program is installed
#endif
        try
        {
            if (File.Exists(SettingsFile)) _updates = JsonSerializer.Deserialize<UpdateSettings>(await File.ReadAllTextAsync(SettingsFile)) ?? new();
#if ANDROID
            if (Directory.Exists(ApkFolder))
                foreach (var file in Directory.GetFiles(ApkFolder, "*.apk")) File.Delete(file);
#endif
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            AddLog(new ModdingLogMessage { Level = ModdingLogLevel.Error, Message = e.Message });
            return;
        }
        if (_updates.Startup) await CheckAsync(true);
    }

    private async Task SaveUpdatesAsync()
    {
        Directory.CreateDirectory(SettingsFolder);
        await File.WriteAllTextAsync(SettingsFile + ".tmp", JsonSerializer.Serialize(_updates));
        File.Move(SettingsFile + ".tmp", SettingsFile, true);
    }

    private void ShowUpdates(object? sender, RoutedEventArgs e) => Observe(ShowUpdatesAsync());

    private async Task ShowUpdatesAsync()
    {
        var startup = new CheckBox { Content = "Check at startup", IsChecked = _updates.Startup };
        var prereleases = new CheckBox { Content = "Include prereleases", IsChecked = _updates.Prereleases };
        var dialog = UpdateDialog("Cancel", "Save", "Check for updates", startup, prereleases);
        var choice = await dialog.ShowDialog<string>(this);
        if (choice is null) return;
        _updates = _updates with { Startup = startup.IsChecked == true, Prereleases = prereleases.IsChecked == true };
        await SaveUpdatesAsync();
        if (choice == "Check for updates") await CheckAsync(false);
    }

    private static Window UpdateDialog(string cancel, string other, string primary, params Control[] content)
    {
        var panel = new StackPanel { Margin = new Avalonia.Thickness(20, 20, 0, 20), Spacing = 12 }; // the place of the scroll bar is the right margin
        panel.Children.AddRange(content);
        var dialog = new Window
        {
            Title = "G3MTool updates",
            Width = 400,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false,
            Content = new ScrollViewer { Content = panel }
        };
        var row = new WrapPanel { ItemSpacing = 8, LineSpacing = 8, ItemsAlignment = WrapPanelItemsAlignment.End };
        foreach (var label in new[] { other, cancel, primary })
        {
            var button = new Button { Content = label, IsCancel = label == cancel, IsDefault = label == primary };
            if (button.IsDefault) button.Classes.Add("primary");
            button.Click += (_, _) => dialog.Close(button.IsCancel ? null : label);
            row.Children.Add(button);
        }
        panel.Children.Add(row);
        return dialog;
    }

    private static Window OfferDialog(string version, string current, bool phone)
    {
        var action = phone ? "Download the beta APK and open the Android installer?" : "Install and restart now?";
        return UpdateDialog("Later", "Skip this version", "Update", new TextBlock
        {
            Text = $"G3MTool GUI {version} is available. You have {current}. {action}",
            TextWrapping = TextWrapping.Wrap
        });
    }

    private async Task CheckAsync(bool startup)
    {
        if (_checking || _isRunning) return;
        _checking = true;
        UpdatesButton.IsEnabled = false;
        try
        {
            var version = typeof(MainWindow).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            if (!SemVer.TryParse(version, out var current)) return;
            if (!startup)
            {
                ProgressText.Text = "Checking for updates…";
                Dispatcher.UIThread.Post(ActivityCard.BringIntoView, DispatcherPriority.Loaded); // the answer shows there, below the page of a phone
            }
            using var http = UpdateFeed.Client();
            var offer = await UpdateFeed.GitHub("GUI").CheckAsync(http, current, _updates.Prereleases, UpdateFeed.CurrentOs, UpdateFeed.CurrentArch);
            if (_isRunning || !IsLoaded) return;
            if (offer is null)
            {
                if (!startup) ProgressText.Text = $"G3MTool GUI {current} is up to date.";
                return;
            }
            if (startup && _updates.Skipped == offer.Version.ToString()) return;
            var dialog = OfferDialog(offer.Version.ToString(), current.ToString(), OperatingSystem.IsAndroid());
            var choice = await dialog.ShowDialog<string>(this);
            if (_isRunning || !IsLoaded) return;
            ProgressText.Text = $"G3MTool GUI {offer.Version} is available.";
            if (choice == "Skip this version")
            {
                _updates = _updates with { Skipped = offer.Version.ToString() };
                await SaveUpdatesAsync();
            }
            if (choice != "Update") return;
            _installing = true;
            _cancellation = new CancellationTokenSource();
            CancelButton.IsVisible = CancelButton.IsEnabled = true;
            RunButton.IsEnabled = false;
            ProgressText.Text = $"Downloading G3MTool GUI {offer.Version}…";
#if ANDROID
            var apk = await UpdateDownloader.DownloadAsync(http, offer, ApkFolder, _cancellation.Token);
            if (!AndroidDevice.Install(apk)) OpenLink(offer.Url.AbsoluteUri);
            ProgressText.Text = "Download complete.";
#else
            // Hidden while the new program starts, so that only one window shows; it comes back when the update fails.
            await UpdateInstaller.InstallAsync(http, offer, true, Hide, _cancellation.Token);
            _installing = false;
            Close();
#endif
        }
        catch (OperationCanceledException) when (_installing && _cancellation?.IsCancellationRequested == true)
        {
            ProgressText.Text = "Update cancelled.";
        }
        catch (Exception e)
        {
#if !ANDROID
            if (_installing && !IsVisible) Show();
#endif
            if (!_isRunning && (!startup || _installing || e is UpdateException { Error: UpdateError.Unverified })) ProgressText.Text = "Update failed: " + e.Message;
            AddLog(new ModdingLogMessage { Level = ModdingLogLevel.Error, Message = "Update failed: " + e.Message });
        }
        finally
        {
            if (!_isRunning)
            {
                _cancellation?.Dispose();
                _cancellation = null;
                CancelButton.IsVisible = false;
            }
            _checking = _installing = false;
            UpdatesButton.IsEnabled = RunButton.IsEnabled = !_isRunning;
        }
    }

    private sealed record UpdateSettings(bool Startup = true, bool Prereleases = false, string? Skipped = null);
}
