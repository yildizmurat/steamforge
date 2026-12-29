namespace SteamForge.UI;

public interface IPlatformServices
{
    bool ShowWakeLockOption { get; }
    string StorageSecurityLabel { get; }
    Task<bool> CopyTextAsync(string text);
    Task<bool> OpenUrlAsync(string url);
    /// <summary>Whether the user can add plugin files: a file picker and a folder they can reach.</summary>
    bool CanAddPlugins => false;
    Task<string?> PickPluginDllAsync() => Task.FromResult<string?>(null);
    void OpenBatterySettings() { }
    bool SupportsBatterySettings => false;
    void EnsureNotificationPermission() { }
    void RequestShutdown() { }
}
