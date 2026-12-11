using Android.App;
using Android.Content.PM;
using Avalonia.Android;

namespace HardwareBenchmark.Android;

/// <summary>
/// The single activity: Avalonia hosts the shared main view in it. Rotation, resizing (split screen, foldables) and
/// theme changes are handled by the adaptive layout instead of recreating the activity, so a running measurement is
/// never interrupted by them. Leaving the app (background) stops a running stress test.
/// </summary>
[Activity(
    Label = "HardwareBenchmark",
    Theme = "@style/MyTheme.NoActionBar",
    Icon = "@drawable/icon",
    MainLauncher = true,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.SmallestScreenSize
        | ConfigChanges.ScreenLayout | ConfigChanges.UiMode | ConfigChanges.Density)]
public sealed class MainActivity : AvaloniaMainActivity
{
}
