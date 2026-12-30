using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using G3MLib.DataFile;
using G3MLib.Modding.Logging;
using G3MToolGUI.Services;

namespace G3MToolGUI.Tests;

[Collection("LastFolder")]
public sealed class MainWindowTests : IDisposable
{
    private readonly string _original = LastFolder.FilePath;
    private readonly string _folderFile = Path.Combine(Path.GetTempPath(), "g3mtool-window-" + Guid.NewGuid().ToString("N") + ".txt");

    public MainWindowTests() => LastFolder.FilePath = _folderFile;

    public void Dispose()
    {
        LastFolder.FilePath = _original;
        File.Delete(_folderFile);
    }

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });

    [Fact]
    public void CompiledEntryPointIsMarkedStaThread() =>
        Assert.True(typeof(App).Assembly.EntryPoint!.IsDefined(typeof(STAThreadAttribute), inherit: false));

    [Fact]
    public async Task UpdateAndOperationCannotStartOverEachOther()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(MainWindowTests));
        await session.Dispatch(async () =>
        {
            using var window = new MainWindow();
            window.Show();
            const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var running = typeof(MainWindow).GetField("_isRunning", Flags)!;
            var installing = typeof(MainWindow).GetField("_installing", Flags)!;
            var progress = window.FindControl<TextBlock>("ProgressText")!;
            progress.Text = "Busy";
            running.SetValue(window, true);
            await (Task)typeof(MainWindow).GetMethod("CheckAsync", Flags)!.Invoke(window, [false])!;
            Assert.Equal("Busy", progress.Text);
            running.SetValue(window, false);
            installing.SetValue(window, true);
            await (Task)typeof(MainWindow).GetMethod("RunOperationAsync", Flags)!.Invoke(window, null)!;
            Assert.Equal("Busy", progress.Text);
            installing.SetValue(window, false);
            window.Close();
            return true; // Dispatch waits only for a Func<Task<T>>: without a result the test would end at its first await
        }, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task OperationChangesAndFilePickersPreserveInputOutputRoles()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(MainWindowTests));
        await session.Dispatch(() =>
        {
            var window = new MainWindow();
            window.Show();
            try
            {
                T Control<T>(string name) where T : Control => window.FindControl<T>(name)!;
                void Click(string name) => Control<Button>(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                void Select(string title)
                {
                    var picker = Control<ComboBox>("OperationPicker");
                    picker.SelectedItem = picker.Items.Cast<object>().Single(item => item.ToString() == title);
                }
                void Batch(bool enabled)
                {
                    var check = Control<CheckBox>("BatchModeCheck");
                    check.IsChecked = enabled;
                    check.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }
                ModdingOperationRequest Request() => (ModdingOperationRequest)typeof(MainWindow)
                    .GetMethod("CreateRequest", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, null)!;

                Control<TextBox>("OriginalPathBox").Text = "original.win";
                Control<TextBox>("PrimaryPathBox").Text = "modified.win";
                Control<TextBox>("OutputPathBox").Text = "patch.g3mpatch";
                Control<CheckBox>("XDeltaFallbackCheck").IsChecked = true;
                Select("Merge patches");
                Assert.Empty(Control<TextBox>("PrimaryPathBox").Text!);
                Assert.Empty(Control<TextBox>("OutputPathBox").Text!);
                Assert.False(Request().IncludeXDeltaFallback);

                Control<CheckBox>("SequentialMergeCheck").IsChecked = true;
                Batch(true);
                Assert.Equal(ModdingOperation.BatchMerge, Request().Operation);
                Assert.False(Request().UseSequentialMerge);
                Assert.True(Control<TextBox>("AdditionalPathsBox").IsVisible);

                var paths = new[] { Path.GetFullPath("low.g3mpatch"), Path.GetFullPath("high.g3mpatch") };
                var files = paths.Select(path => Mock<IStorageFile>((method, _) => method == "get_Path" ? new Uri(path) : throw new NotSupportedException(method))).ToArray();
                FilePickerSaveOptions? saveOptions = null;
                var startFolder = Mock<IStorageFolder>((method, _) => throw new NotSupportedException(method));
                var cancelSave = false;
                var storage = Mock<IStorageProvider>((method, args) => method switch
                {
                    "OpenFilePickerAsync" => Task.FromResult<IReadOnlyList<IStorageFile>>(files),
                    "SaveFilePickerAsync" => Save((FilePickerSaveOptions)args![0]!),
                    "TryGetFolderFromPathAsync" => Task.FromResult<IStorageFolder?>(startFolder),
                    _ => throw new NotSupportedException(method)
                });
                Task<IStorageFile?> Save(FilePickerSaveOptions options)
                {
                    saveOptions = options;
                    return Task.FromResult(cancelSave ? null : files[0]);
                }
                typeof(TopLevel).GetField("_storageProvider", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(window, storage);
                Click("AdditionalBrowseButton");
                Assert.Equal(string.Join(',', paths), Control<TextBox>("AdditionalPathsBox").Text);
                Click("AdditionalBrowseButton");
                Assert.Equal(2, Request().InputPaths.Count);
                Assert.All(Request().InputPaths, set => Assert.Equal(paths, set.Split(',')));

                Batch(false);
                Control<TextBox>("OriginalPathBox").Text = "original.unx";
                Click("PrimaryBrowseButton");
                Assert.NotNull(saveOptions);
                Assert.Equal("merged.unx", saveOptions.SuggestedFileName);
                Assert.Same(startFolder, saveOptions.SuggestedStartLocation); // the folder of the earlier pick
                Assert.Equal(paths[0], Control<TextBox>("PrimaryPathBox").Text);
                cancelSave = true;
                Control<TextBox>("OriginalPathBox").Text = "demo.zip(marker)";
                Click("PrimaryBrowseButton");
                Assert.Equal("merged.win", saveOptions.SuggestedFileName);
                Control<TextBox>("OriginalPathBox").Text = "demo.zip(marker)/assets/game.droid";
                Click("PrimaryBrowseButton");
                Assert.Equal("merged.droid", saveOptions.SuggestedFileName);
                Assert.Equal(paths[0], Control<TextBox>("PrimaryPathBox").Text);

                Batch(true);
                window.GetVisualDescendants().OfType<Button>().First(button => Equals(button.Content, "Clear"))
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.Equal(ModdingOperation.MergePatches, Request().Operation);
                Assert.Equal("Data output (optional)", Control<TextBlock>("PrimaryLabel").Text);

                Batch(true);
                Select("Run a program");
                Assert.False(Control<CheckBox>("BatchModeCheck").IsVisible);
                Assert.Equal("Program", Control<TextBlock>("PrimaryLabel").Text);
                Control<TextBox>("OriginalPathBox").Text = "hidden-original.win";
                Control<TextBox>("OutputPathBox").Text = "hidden-output.win";
                Control<CheckBox>("SequentialMergeCheck").IsChecked = true;
                Assert.Empty(Request().OriginalPath);
                Assert.Empty(Request().OutputPath);
                Assert.False(Request().UseSequentialMerge);

                Select("Create XDelta patch");
                Control<TextBox>("XDeltaPathBox").Text = " C:\\tools\\xdelta.exe ";
                Control<TextBox>("TimeLimitBox").Text = "30";
                Assert.Equal("C:\\tools\\xdelta.exe", Request().XDeltaPath);
                Assert.Empty(Request().TimeLimit);
                Assert.False(Control<TextBox>("TimeLimitBox").IsVisible);
                Select("Run a script");
                Assert.True(Control<Expander>("AdvancedExpander").IsVisible);
                Assert.Equal("C:\\tools\\xdelta.exe", Request().XDeltaPath); // the program stays chosen when the operation changes
                Assert.Empty(Request().TimeLimit);
                Control<TextBox>("TimeLimitBox").Text = "30";
                Assert.Equal("30", Request().TimeLimit);
                Select("Merge patches");
                Assert.True(Control<TextBox>("ReportPathBox").IsVisible);
                Control<TextBox>("ReportPathBox").Text = " report.md ";
                Assert.Equal("report.md", Request().ReportPath);
                Select("Compare files");
                Assert.Empty(Request().ReportPath);
                Select("Inspect a file");
                Assert.True(Control<CheckBox>("FullListingCheck").IsVisible);
                Control<CheckBox>("FullListingCheck").IsChecked = true;
                Assert.True(Request().FullListing);
                Select("Compare files");
                Assert.False(Request().FullListing);
                Select("Inspect a file");
                Assert.False(Control<Expander>("AdvancedExpander").IsVisible);
                Assert.Empty(Request().XDeltaPath);

                foreach (var item in Control<ComboBox>("OperationPicker").Items.Cast<object>())
                {
                    Control<TextBox>("PrimaryPathBox").Text = "stale-input.win";
                    Control<ComboBox>("OperationPicker").SelectedItem = item;
                    Assert.Empty(Control<TextBox>("PrimaryPathBox").Text!);
                    foreach (var box in (string[])["OriginalPathBox", "PrimaryPathBox", "AdditionalPathsBox"])
                        Assert.True(!Control<TextBox>(box).IsVisible || Control<TextBox>(box).PlaceholderText is { Length: > 0 }, $"{item}: {box} has no hint");
                }
            }
            finally { window.Close(); }
        }, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task ResultOfAnOperationStaysAfterItsLastProgress()
    {
        var folder = Directory.CreateTempSubdirectory("g3mtool-window-").FullName;
        try
        {
            foreach (var name in (string[])["original.win", "modified.win"])
            {
                using var data = GameMakerData.CreateNew2026LTS();
                data.Strings.MakeString(name);
                await using var file = File.Create(Path.Combine(folder, name));
                await GameMakerIO.WriteAsync(file, data, cancellationToken: TestContext.Current.CancellationToken);
            }

            await using var session = HeadlessUnitTestSession.StartNew(typeof(MainWindowTests));
            await session.Dispatch(async () =>
            {
                using var window = new MainWindow();
                window.Show();
                window.FindControl<TextBox>("OriginalPathBox")!.Text = Path.Combine(folder, "original.win");
                window.FindControl<TextBox>("PrimaryPathBox")!.Text = Path.Combine(folder, "modified.win");
                window.FindControl<TextBox>("OutputPathBox")!.Text = Path.Combine(folder, "new.g3mpatch");
                await (Task)typeof(MainWindow).GetMethod("RunOperationAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, null)!;
                await Task.Delay(500, TestContext.Current.CancellationToken); // late messages would come now
                Assert.StartsWith("Patch created", window.FindControl<TextBlock>("ProgressText")!.Text, StringComparison.Ordinal);
                var log = window.FindControl<SelectableTextBlock>("LogBox")!.Inlines!.Cast<Run>().Select(run => run.Text!).ToList();
                Assert.Contains("Output: ", log[^1], StringComparison.Ordinal);
                window.Close();
                return true;
            }, TestContext.Current.CancellationToken);
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public async Task LogLinesOfABusyOperationAreShownTogetherAndInOrder()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(MainWindowTests));
        await session.Dispatch(async () =>
        {
            var window = new MainWindow();
            window.Show();
            try
            {
                var log = window.FindControl<SelectableTextBlock>("LogBox")!;
                var add = typeof(MainWindow).GetMethod("AddLog", BindingFlags.Instance | BindingFlags.NonPublic)!;
                void Add(int number, string rest = "") => add.Invoke(window, [new ModdingLogMessage { Level = ModdingLogLevel.Information, Message = "line " + number + rest }]);

                Add(-1);
                typeof(MainWindow).GetMethod("ClearLog", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, [null, null]);
                for (var number = 0; number < 300; number++) Add(number);
                Assert.Empty(log.Inlines!); // a layout for each line froze the window

                for (var wait = 0; log.Inlines!.Count == 0 && wait < 500; wait++) await Task.Delay(10, TestContext.Current.CancellationToken);
                Assert.Equal(Enumerable.Range(0, 300).Select(number => "line " + number), log.Inlines!.Cast<Run>().Select(run => run.Text!.Trim().Split(": ")[1]));

                // More than the log holds in one go: only the newest lines are kept
                for (var number = 0; number < 30; number++) Add(number, new string('x', 50_000));
                for (var wait = 0; log.Inlines!.Count == 300 && wait < 500; wait++) await Task.Delay(10, TestContext.Current.CancellationToken);
                Assert.Equal(Enumerable.Range(15, 15).Select(number => "line " + number), log.Inlines!.Cast<Run>().Select(run => run.Text!.Trim('x', '\r', '\n').Split(": ")[1]));
            }
            finally { window.Close(); }
            return true;
        }, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task ArchiveDialogsAskForTheEntryAndHideThePassword()
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(MainWindowTests));
        await session.Dispatch(async () =>
        {
            var window = new MainWindow();
            window.Show();
            try
            {
                Task<string?> Show(string method, params object[] arguments) => (Task<string?>)typeof(MainWindow)
                    .GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, arguments)!;
                void Click(string name) => window.OwnedWindows[0].GetVisualDescendants().OfType<Button>()
                    .Single(button => button.Name == name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

                string[] entries = ["data.win", "game.droid"];
                var entry = Show("ShowEntryChoiceAsync", [entries]);
                window.OwnedWindows[0].GetVisualDescendants().OfType<ListBox>().Single().SelectedIndex = 1;
                Click("EntryAccept");
                Assert.Equal("game.droid", await entry);

                var password = Show("ShowScriptInputAsync", "Archive password", "Password for pack.zip", "", false, false, true);
                var box = window.OwnedWindows[0].GetVisualDescendants().OfType<TextBox>().Single();
                Assert.NotEqual(default, box.PasswordChar);
                Click("ScriptCancel");
                Assert.Null(await password);
            }
            finally { window.Close(); }
            return true;
        }, TestContext.Current.CancellationToken);
    }

    private static T Mock<T>(Func<string, object?[]?, object?> invoke) where T : class
    {
        var proxy = DispatchProxy.Create<T, StorageProxy>();
        ((StorageProxy)(object)proxy).Handler = invoke;
        return proxy;
    }

#pragma warning disable CA1034 // DispatchProxy builds its proxy from a public type
    public class StorageProxy : DispatchProxy
    {
        public Func<string, object?[]?, object?> Handler { get; set; } = null!;
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => Handler(targetMethod!.Name, args);
#pragma warning restore CA1034
    }
}
