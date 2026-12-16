namespace SteamForge.UI;

public interface IPlatformServices
{
    bool ShowWakeLockOption { get; }
    string StorageSecurityLabel { get; }
    Task<bool> CopyTextAsync(string text);
    Task<bool> OpenUrlAsync(string url);
    Task<string?> PickPluginDllAsync() => Task.FromResult<string?>(null);
    void OpenBatterySettings() { }
    bool SupportsBatterySettings => false;
    void EnsureNotificationPermission() { }
    void RequestShutdown() { }
}
