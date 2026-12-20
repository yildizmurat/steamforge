using Android;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Runtime;
using AndroidX.Core.App;
using AndroidX.Core.Content;
using Avalonia;
using Avalonia.Android;
using SteamForge.Core;
using SteamForge.Core.Steam;
using SteamForge.Core.Storage;
using SteamForge.Core.Utils;
using SteamKit2;

namespace SteamForge.Android;

[Application(Label = "SteamForge", Icon = "@mipmap/ic_launcher", RoundIcon = "@mipmap/ic_launcher_round", AllowBackup = false)]
public sealed class MainApplication : AvaloniaAndroidApplication<SteamForge.UI.App>
{
    public const string AlertsChannelId = "steam_forge_alerts_channel";
    public static AppContainer? SharedContainer { get; private set; }
    public static AndroidPlatformServices? SharedPlatform { get; private set; }

    public MainApplication(IntPtr handle, JniHandleOwnership ownership) : base(handle, ownership) { }

    public override void OnCreate()
    {
        EnsureInitialized();
        base.OnCreate();
    }

    protected override AppBuilder CustomizeAppBuilder(AppBuilder builder)
    {
        EnsureInitialized();
        return base.CustomizeAppBuilder(builder).WithInterFont();
    }

    private void EnsureInitialized()
    {
        if (SharedContainer is not null) return;
        CreateAlertsChannel();

        var log = new LogBuffer();
        log.EntryAdded += e => global::Android.Util.Log.Info("SteamForge", $"[{e.Source}] [{e.Tag}] {e.Message}");
        var dataDir = FilesDir?.AbsolutePath ?? FilePermissions.ResolveDefaultDataDir();
        var securePrefs = GetSharedPreferences(SecureStore.AndroidPrefsName, FileCreationMode.Private)!;
        var settingsPrefs = GetSharedPreferences(SettingsStore.AndroidPrefsName, FileCreationMode.Private)!;
        var model = $"{Build.Manufacturer} {Build.Model}".Trim();
        var deviceName = $"{(string.IsNullOrEmpty(model) ? "Android" : model)} ({AppInfo.Name})";

        SharedContainer = new AppContainer(
            dataDirectory: dataDir,
            baseSecureStorage: new SharedPrefsKeyValueStorage(securePrefs),
            basePrefsStorage: new SharedPrefsKeyValueStorage(settingsPrefs),
            cipher: new AndroidKeyStoreCipher(),
            serviceController: IdlerForegroundService.CreateController(this, log),
            alertNotifier: new AndroidAlertNotifier(this),
            deviceName: deviceName,
            platformLabel: $"Android {Build.VERSION.Release ?? ((int)Build.VERSION.SdkInt).ToString()}",
            clientOsType: EOSType.LinuxUnknown,
            logBuffer: log);

        SharedPlatform = new AndroidPlatformServices(this);
        SteamForge.UI.App.Container = SharedContainer;
        SteamForge.UI.App.Platform = SharedPlatform;
    }

    private void CreateAlertsChannel()
    {
        var nm = GetSystemService(NotificationService) as NotificationManager;
        nm?.CreateNotificationChannel(new NotificationChannel(AlertsChannelId, "İndirim ve Fiyat Alarmları", NotificationImportance.Default)
        {
            Description = "İstek listesindeki oyunlar indirime girdiğinde veya hedef fiyata düştüğünde bildirir.",
        });
    }

    private sealed class AndroidAlertNotifier(Context ctx) : IAlertNotifier
    {
        public void Notify(int id, string title, string message)
        {
            if (OperatingSystem.IsAndroidVersionAtLeast(33) &&
                ContextCompat.CheckSelfPermission(ctx, Manifest.Permission.PostNotifications) != Permission.Granted)
                return;

            var intent = new Intent(ctx, typeof(MainActivity));
            intent.AddFlags(ActivityFlags.SingleTop | ActivityFlags.ClearTop);
            var pending = PendingIntent.GetActivity(ctx, id, intent, PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable);
            var b = new NotificationCompat.Builder(ctx, AlertsChannelId);
            b.SetSmallIcon(Resource.Drawable.ic_stat_idler);
            b.SetContentTitle(title);
            b.SetContentText(message);
            b.SetStyle(new NotificationCompat.BigTextStyle().BigText(message));
            b.SetAutoCancel(true);
            b.SetContentIntent(pending);
            var notif = b.Build();
            if (notif is null) return;
            try
            {
                var mgr = NotificationManagerCompat.From(ctx);
                mgr?.Notify(id, notif);
            }
            catch { }
        }
    }
}
