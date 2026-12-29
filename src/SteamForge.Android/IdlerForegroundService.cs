using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using AndroidX.Core.App;
using AndroidX.Core.Content;
using SteamForge.Core.Localization;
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

        // The notification stands for every account that is working, and so do its buttons.
        var active = container.BotManager.AllBots.Where(b => b.Idler.Status.IsActive).ToArray();
        if (intent?.Action == ActionStop)
        {
            foreach (var bot in active) _ = bot.Idler.StopIdlingAsync("Bildirimden durduruldu.");
            StopSafely();
            return StartCommandResult.NotSticky;
        }
        if (intent?.Action == ActionToggle)
        {
            var pause = active.Any(b => b.Idler.Status.IsRunningUnpaused);
            foreach (var bot in active) _ = pause ? bot.Idler.PauseIdlingAsync("Bildirimden duraklatıldı") : bot.Idler.ResumeIdlingAsync();
        }

        var notif = BuildNotification(active.Select(b => (b.Name, b.Idler.Status)).ToArray());
        if (OperatingSystem.IsAndroidVersionAtLeast(34))
            StartForeground(NotificationId, notif, ForegroundService.TypeSpecialUse);
        else
            StartForeground(NotificationId, notif);
        _started = true;

        if (active.Length == 0)
        {
            StopSafely();
            return StartCommandResult.NotSticky;
        }
        UpdateWakeLock(container.PrimarySettingsStore.Current.KeepWakeLock && active.Any(b => b.Idler.Status.IsRunningUnpaused));
        return StartCommandResult.Sticky;
    }

    public override IBinder? OnBind(Intent? intent) => null;

    public override void OnDestroy()
    {
        ReleaseWakeLock();
        _started = false;
        base.OnDestroy();
    }

    private Notification BuildNotification((string Name, IdlingStatus Status)[] active)
    {
        var st = active.Length > 0 ? active[0].Status : new IdlingStatus();
        var allPaused = active.Length > 0 && active.All(a => a.Status.IsPaused);
        var allWaiting = allPaused && active.All(a => a.Status.IsWaiting);
        var openIntent = new Intent(this, typeof(MainActivity));
        openIntent.AddFlags(ActivityFlags.SingleTop | ActivityFlags.ClearTop);
        var openPending = PendingIntent.GetActivity(this, 0, openIntent, PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable);

        var stopIntent = new Intent(this, typeof(IdlerForegroundService)).SetAction(ActionStop);
        var stopPending = PendingIntent.GetService(this, 1, stopIntent, PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable);

        var toggleIntent = new Intent(this, typeof(IdlerForegroundService)).SetAction(ActionToggle);
        var togglePending = PendingIntent.GetService(this, 2, toggleIntent, PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable);

        var mode = st.Mode == IdlingMode.CardFarm ? "Kart Düşürme" : st.Mode == IdlingMode.HourBoost ? "Saat Kasma" : "SteamForge";
        if (active.Length > 1) mode = $"{active.Length} hesap çalışıyor";
        var title = L.T(allWaiting ? $"{mode} • Bekliyor" : allPaused ? $"{mode} • Duraklatıldı" : mode);
        var text = active.Length > 1 ? string.Join(", ", active.Select(a => a.Name))
            : st.Games.Count > 0 ? st.Games[0].Name + (st.Games.Count > 1 ? $" +{st.Games.Count - 1}" : "")
            : st.CustomTitle ?? L.T("Aktif");

        var b = new NotificationCompat.Builder(this, ChannelId);
        b.SetSmallIcon(Resource.Drawable.ic_stat_idler);
        b.SetContentTitle(title);
        b.SetContentText(text);
        b.SetContentIntent(openPending);
        b.SetOngoing(true);
        b.SetSilent(true);
        if (!allWaiting) b.AddAction(0, L.T(allPaused ? "Devam Et" : "Duraklat"), togglePending);
        b.AddAction(0, L.T("Durdur"), stopPending);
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
