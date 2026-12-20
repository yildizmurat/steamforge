using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using AndroidX.Core.App;
using AndroidX.Core.Content;
using SteamForge.Core.Models;
using SteamForge.Core.Steam;
using SteamForge.Core.Utils;

namespace SteamForge.Android;

[Service(Enabled = true, Exported = false, ForegroundServiceType = ForegroundService.TypeSpecialUse)]
[Property("android.app.PROPERTY_SPECIAL_USE_FGS_SUBTYPE", Value = "User-initiated persistent Steam session for trading card farming and hour boosting")]
public sealed class IdlerForegroundService : Service
{
    public const string ChannelId = "steam_idler_session_channel";
    public const int NotificationId = 1042;
    public const string ActionStop = "com.steamidler.app.action.STOP";
    public const string ActionToggle = "com.steamidler.app.action.TOGGLE";

    private PowerManager.WakeLock? _wakeLock;
    private bool _started;

    public override void OnCreate()
    {
        base.OnCreate();
        var nm = GetSystemService(NotificationService) as NotificationManager;
        nm?.CreateNotificationChannel(new NotificationChannel(ChannelId, "Aktif SteamForge Oturumu", NotificationImportance.Low)
        {
            Description = "Kart düşürme ve saat kasma oturumunun arka planda çalışması için gereklidir.",
        });
    }

    public override StartCommandResult OnStartCommand(Intent? intent, StartCommandFlags flags, int startId)
    {
        var container = MainApplication.SharedContainer;
        if (container is null) { StopSelf(); return StartCommandResult.NotSticky; }

        if (intent?.Action == ActionStop)
        {
            _ = container.PrimaryBot.Idler.StopIdlingAsync("Bildirimden durduruldu.");
            StopSafely();
            return StartCommandResult.NotSticky;
        }
        if (intent?.Action == ActionToggle)
        {
            var idler = container.PrimaryBot.Idler;
            _ = idler.Status.IsPaused ? idler.ResumeIdlingAsync() : idler.PauseIdlingAsync("Bildirimden duraklatıldı");
        }

        var st = container.PrimaryBot.Idler.Status;
        var notif = BuildNotification(st);
        if (OperatingSystem.IsAndroidVersionAtLeast(34))
            StartForeground(NotificationId, notif, ForegroundService.TypeSpecialUse);
        else
            StartForeground(NotificationId, notif);
        _started = true;

        var anyActive = container.BotManager.AllBots.Any(b => b.Idler.Status.IsActive);
        if (!anyActive)
        {
            StopSafely();
            return StartCommandResult.NotSticky;
        }
        UpdateWakeLock(container.PrimarySettingsStore.Current.KeepWakeLock && st.IsRunningUnpaused);
        return StartCommandResult.Sticky;
    }

    public override IBinder? OnBind(Intent? intent) => null;

    public override void OnDestroy()
    {
        ReleaseWakeLock();
        _started = false;
        base.OnDestroy();
    }

    private Notification BuildNotification(IdlingStatus st)
    {
        var openIntent = new Intent(this, typeof(MainActivity));
        openIntent.AddFlags(ActivityFlags.SingleTop | ActivityFlags.ClearTop);
        var openPending = PendingIntent.GetActivity(this, 0, openIntent, PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable);

        var stopIntent = new Intent(this, typeof(IdlerForegroundService)).SetAction(ActionStop);
        var stopPending = PendingIntent.GetService(this, 1, stopIntent, PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable);

        var toggleIntent = new Intent(this, typeof(IdlerForegroundService)).SetAction(ActionToggle);
        var togglePending = PendingIntent.GetService(this, 2, toggleIntent, PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable);

        var mode = st.Mode == IdlingMode.CardFarm ? "Kart Düşürme" : st.Mode == IdlingMode.HourBoost ? "Saat Kasma" : "SteamForge";
        var title = st.IsPaused ? $"{mode} • Duraklatıldı" : mode;
        var text = st.Games.Count > 0
            ? st.Games[0].Name + (st.Games.Count > 1 ? $" +{st.Games.Count - 1} oyun" : "")
            : (st.CustomTitle ?? "Aktif");

        var b = new NotificationCompat.Builder(this, ChannelId);
        b.SetSmallIcon(Resource.Drawable.ic_stat_idler);
        b.SetContentTitle(title);
        b.SetContentText(text);
        b.SetContentIntent(openPending);
        b.SetOngoing(true);
        b.SetSilent(true);
        b.AddAction(0, st.IsPaused ? "Devam Et" : "Duraklat", togglePending);
        b.AddAction(0, "Durdur", stopPending);
        return b.Build()!;
    }

    private void UpdateWakeLock(bool hold)
    {
        if (hold)
        {
            if (_wakeLock is null || !_wakeLock.IsHeld)
            {
                var pm = GetSystemService(PowerService) as PowerManager;
                _wakeLock = pm?.NewWakeLock(WakeLockFlags.Partial, "SteamForge::IdleWakeLock");
                _wakeLock?.SetReferenceCounted(false);
                _wakeLock?.Acquire(24L * 60 * 60 * 1000);
            }
        }
        else ReleaseWakeLock();
    }

    private void ReleaseWakeLock()
    {
        try { if (_wakeLock is { IsHeld: true }) _wakeLock.Release(); } catch { }
        _wakeLock = null;
    }

    private void StopSafely()
    {
        ReleaseWakeLock();
        if (_started)
        {
            ServiceCompat.StopForeground(this, ServiceCompat.StopForegroundRemove);
            _started = false;
        }
        StopSelf();
    }

    public static IForegroundServiceController CreateController(Context ctx, LogBuffer log) =>
        new Controller(ctx.ApplicationContext!, log);

    private sealed class Controller(Context ctx, LogBuffer log) : IForegroundServiceController
    {
        public void StartService()
        {
            try { ContextCompat.StartForegroundService(ctx, new Intent(ctx, typeof(IdlerForegroundService))); }
            catch (Exception ex) { log.Warn($"Ön plan servisi başlatılamadı: {ex.Message}", "Android"); }
        }

        public void StopService()
        {
            try { ctx.StopService(new Intent(ctx, typeof(IdlerForegroundService))); } catch { }
        }
    }
}
