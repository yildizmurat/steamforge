using QRCoder;
using SteamForge.Core.Models;

namespace SteamForge.Core.Steam;

public interface IForegroundServiceController
{
    void StartService();
    void StopService();
}

public sealed class NoOpForegroundServiceController : IForegroundServiceController
{
    public void StartService() { }
    public void StopService() { }
}

public interface IAlertNotifier
{
    void Notify(int id, string title, string message);
}

public sealed class NoOpAlertNotifier : IAlertNotifier
{
    public void Notify(int id, string title, string message) { }
}

public interface ISteamGateway
{
    AuthState AuthState { get; }
    ConnectionState ConnectionState { get; }
    bool IsLoggedOn { get; }
    bool HasSavedSession { get; }
    ulong? CurrentSteamId64 { get; }
    WalletInfo Wallet { get; }
    ConfirmedPlayingGame? ConfirmedPlaying { get; }
    bool IsPlayingOnOtherClient { get; }

    event Action? StateChanged;
    event Action? NewInventoryItemsReceived;
    event Action<bool>? OtherClientPlayingChanged;
    event Action? LoggedOnCompleted;
    event Action<string>? DisconnectedReason;

    void LoginWithCredentials(string username, string password, bool remember);
    void LoginWithQr(bool remember);
    void LoginWithSavedSession();
    void ChooseDeviceConfirmation(bool useMobilePush);
    void SubmitGuardCode(string code);
    void CancelAuth();
    /// <summary>Starts a reconnect and returns true, or returns false when there is no session to connect with.</summary>
    bool ReconnectNow();
    Task LogoutAsync(bool clearSaved, CancellationToken ct = default);
    void ClearSavedSessionOnly();
    void ApplyPersonaState(PersonaPreference pref);

    Task SetGamesPlayedAsync(IReadOnlyList<uint> appIds, string? customTitle = null, CancellationToken ct = default);
    Task<string?> GetWebAccessTokenAsync(bool forceRefresh = false, CancellationToken ct = default);
    Task<IReadOnlyList<OwnedGame>> FetchOwnedGamesAsync(CancellationToken ct = default);
    Task<FreeLicenseResult> RequestFreeLicensesAsync(IReadOnlyList<uint> appIds, CancellationToken ct = default);
    Task<KeyRedeemResult> RedeemCdKeyAsync(string cdKey, CancellationToken ct = default);
    void SetPersonaName(string name);
    Task<(GameAchievementsData? Data, string? Error)> FetchGameAchievementsAsync(uint appId, string fallbackName = "", CancellationToken ct = default);
    Task<(bool Success, string Message)> StoreGameStatsAsync(uint appId, uint crcStats, IReadOnlyDictionary<uint, uint> statsDelta, bool explicitReset = false, CancellationToken ct = default);
}

public static class QrCodeHelper
{
    public static byte[]? RenderPng(string content, int pixelsPerModule = 8)
    {
        if (string.IsNullOrWhiteSpace(content)) return null;
        try
        {
            using var gen = new QRCodeGenerator();
            using var data = gen.CreateQrCode(content, QRCodeGenerator.ECCLevel.M);
            var png = new PngByteQRCode(data);
            return png.GetGraphic(pixelsPerModule);
        }
        catch
        {
            return null;
        }
    }
}
