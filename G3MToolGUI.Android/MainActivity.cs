using Android.App;
using Android.Content.PM;
using Android.Runtime;
using Avalonia.Android;

[assembly: UsesPermission(global::Android.Manifest.Permission.Internet)]
[assembly: UsesPermission(global::Android.Manifest.Permission.RequestInstallPackages)]
[assembly: UsesPermission(global::Android.Manifest.Permission.ManageExternalStorage)]
[assembly: UsesPermission(global::Android.Manifest.Permission.ReadExternalStorage, MaxSdkVersion = 32)]
[assembly: UsesPermission(global::Android.Manifest.Permission.WriteExternalStorage, MaxSdkVersion = 29)]

namespace G3MToolGUI;

// Turning the screen, a keyboard or a new text size must not restart the activity. A new density must: Avalonia reads it only for a new view.
[Activity(Label = "G3MTool", Icon = "@mipmap/icon", MainLauncher = true, Exported = true, Theme = "@style/G3MTool.Theme",
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.UiMode | ConfigChanges.Keyboard | ConfigChanges.KeyboardHidden | ConfigChanges.Navigation | ConfigChanges.Touchscreen | ConfigChanges.FontScale | ConfigChanges.Locale | ConfigChanges.LayoutDirection,
    WindowSoftInputMode = global::Android.Views.SoftInput.AdjustResize)]
public sealed class MainActivity : AvaloniaMainActivity
{
    protected override void OnCreate(global::Android.OS.Bundle? savedInstanceState)
    {
        AndroidDevice.Activity = this;
        base.OnCreate(savedInstanceState);
    }
}

// Android 10 keeps plain file paths only with legacy storage; from 11 on the all-files permission gives them.
[Application(Icon = "@mipmap/icon", RequestLegacyExternalStorage = true)]
public sealed class ToolApplication(IntPtr javaReference, JniHandleOwnership transfer) : AvaloniaAndroidApplication<App>(javaReference, transfer)
{
    // The log asks for desktop fonts. Avalonia does not find the monospace family of the system by name.
    private const string MonoFile = "/system/fonts/DroidSansMono.ttf";
    private static readonly Uri MonoKey = new("fonts:system-mono");

    protected override Avalonia.AppBuilder CustomizeAppBuilder(Avalonia.AppBuilder builder)
    {
        builder = base.CustomizeAppBuilder(builder);
        if (!File.Exists(MonoFile)) return builder;
        var family = new Avalonia.Media.FontFamily(MonoKey.AbsoluteUri + "#Droid Sans Mono");
        return builder
            .With(new Avalonia.Media.FontManagerOptions { FontFamilyMappings = new Dictionary<string, Avalonia.Media.FontFamily> { ["Cascadia Mono"] = family } })
            .ConfigureFonts(manager => manager.AddFontCollection(new Avalonia.Media.Fonts.EmbeddedFontCollection(MonoKey, new Uri("file://" + MonoFile))));
    }
}

[global::Android.Content.ContentProviderAttribute(["space.y114.g3mtool.updates"], Exported = false, GrantUriPermissions = true)]
[MetaData("android.support.FILE_PROVIDER_PATHS", Resource = "@xml/update_paths")]
public sealed class UpdateFileProvider : AndroidX.Core.Content.FileProvider;
