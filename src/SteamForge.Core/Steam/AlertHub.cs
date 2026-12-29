using SteamForge.Core.Localization;

namespace SteamForge.Core.Steam;

/// <summary>Sends an alert to the system notification of the platform and to everyone who listens, in the chosen language.</summary>
public sealed class AlertHub(IAlertNotifier platform) : IAlertNotifier
{
    public event Action<string, string>? Raised;

    public void Notify(int id, string title, string message)
    {
        var (localTitle, localMessage) = (L.T(title), L.T(message));
        try { platform.Notify(id, localTitle, localMessage); } catch { }
        foreach (var listener in Raised?.GetInvocationList() ?? [])
        {
            try { ((Action<string, string>)listener)(localTitle, localMessage); } catch { }
        }
    }
}
