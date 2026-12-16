using Android;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Provider;
using AndroidX.Core.App;
using AndroidX.Core.Content;
using Avalonia.Android;
using SteamForge.Core;
using SteamForge.UI;
using Uri = Android.Net.Uri;

namespace SteamForge.Android;

[Activity(
    Label = "SteamForge",
    Theme = "@style/SteamForgeTheme",
    Icon = "@mipmap/ic_launcher",
    MainLauncher = true,
    LaunchMode = LaunchMode.SingleTop,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.UiMode | ConfigChanges.SmallestScreenSize | ConfigChanges.ScreenLayout)]
public sealed class MainActivity : AvaloniaMainActivity
{
    public static WeakReference<Activity>? CurrentActivity { get; private set; }

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        CurrentActivity = new WeakReference<Activity>(this);
    }

    protected override void OnResume()
    {
        base.OnResume();
        CurrentActivity = new WeakReference<Activity>(this);
    }
}

public sealed class AndroidPlatformServices(Context appCtx) : IPlatformServices
{
    public bool ShowWakeLockOption => true;
    public bool SupportsBatterySettings => true;
    public string StorageSecurityLabel => "Android Keystore (AES-256-GCM)";

    public Task<bool> CopyTextAsync(string text)
    {
        try
        {
            var cm = appCtx.GetSystemService(Context.ClipboardService) as ClipboardManager;
            if (cm is null) return Task.FromResult(false);
            cm.PrimaryClip = ClipData.NewPlainText(AppInfo.Name, text);
            return Task.FromResult(true);
        }
        catch { return Task.FromResult(false); }
    }

    public Task<bool> OpenUrlAsync(string url)
    {
        var clean = (url ?? "").Trim();
        if (!clean.StartsWith("https://", StringComparison.OrdinalIgnoreCase) &&
            !clean.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
            return Task.FromResult(false);
        try
        {
            var intent = new Intent(Intent.ActionView, Uri.Parse(clean));
            intent.AddFlags(ActivityFlags.NewTask);
            appCtx.StartActivity(intent);
            return Task.FromResult(true);
        }
        catch { return Task.FromResult(false); }
    }

    public void OpenBatterySettings()
    {
        try
        {
            var intent = new Intent(Settings.ActionIgnoreBatteryOptimizationSettings);
            intent.AddFlags(ActivityFlags.NewTask);
            appCtx.StartActivity(intent);
        }
        catch { }
    }

    public void EnsureNotificationPermission()
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(33)) return;
        if (ContextCompat.CheckSelfPermission(appCtx, Manifest.Permission.PostNotifications) == Permission.Granted) return;
        if (MainActivity.CurrentActivity?.TryGetTarget(out var act) == true)
        {
            ActivityCompat.RequestPermissions(act, [Manifest.Permission.PostNotifications], 101);
        }
    }
}
