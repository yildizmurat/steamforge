using SteamForge.Core.Models;
using SteamForge.Core.Plugins;
using SteamForge.Core.Security;
using SteamForge.Core.Storage;
using SteamForge.Core.Trading;
using SteamForge.Core.Utils;
using SteamForge.Core.Web;
using SteamForge.Sdk;
using SteamKit2;

namespace SteamForge.Core.Steam;

public sealed class BotInstance : IDisposable
{
    public const string DefaultBotId = "main";
    private const string AuthSecretKey = SecureStore.KeyAuthenticator;

    public string Id { get; }
    public string Name { get; }
    public SecureStore SecureStore { get; }
    public SettingsStore SettingsStore { get; }
    public LogBuffer LogBuffer { get; }
    public SteamWebClient WebClient { get; }
    public ISteamGateway Session { get; }
    public IdlerCoordinator Idler { get; }
    public BgrManager Bgr { get; }

    public AuthenticatorSecrets? Authenticator { get; private set; }
    public long? SteamPoints { get; private set; }
    public IReadOnlyList<SteamInventoryItem> CachedInventory { get; private set; } = Array.Empty<SteamInventoryItem>();

    private readonly Func<PluginHost?> _pluginHostProvider;
    private readonly Action<string, string>? _notify;
    private readonly SemaphoreSlim _offerRoundGate = new(1, 1);
    private int _postLoginRan;
    private ulong? _lastSteamId64;

    public event Action? Changed;

    public BotInstance(
        string id,
        string name,
        SecureStore secureStore,
        SettingsStore settingsStore,
        LogBuffer logBuffer,
        SteamWebClient webClient,
        IForegroundServiceController serviceController,
        string deviceName,
        EOSType clientOsType,
        Func<PluginHost?> pluginHostProvider,
        Action<string, string>? notify = null,
        ISteamGateway? gatewayOverride = null)
    {
        Id = id;
        Name = name;
        SecureStore = secureStore;
        SettingsStore = settingsStore;
        LogBuffer = logBuffer;
        WebClient = webClient;
        _pluginHostProvider = pluginHostProvider;
        _notify = notify;

        Authenticator = secureStore.LoadJson<AuthenticatorSecrets>(AuthSecretKey);

        if (gatewayOverride is not null)
        {
            Session = gatewayOverride;
        }
        else
        {
            var sm = new SteamSessionManager(secureStore, settingsStore, logBuffer, deviceName, clientOsType, name)
            {
                AutoGuardCodeProvider = () => Authenticator is { } a ? SteamGuardTotp.GenerateCode(a.SharedSecret) : null,
            };
            Session = sm;
        }

        Idler = new IdlerCoordinator(
            Session,
            webClient,
            settingsStore,
            serviceController,
            logBuffer,
            name,
            onFarmingStarted: appIds => _pluginHostProvider()?.NotifyFarmingEventAsync(p => p.OnFarmingStartedAsync(ToSnapshot(), appIds)) ?? Task.CompletedTask,
            onCardDropped: (appId, gameName, rem) => _pluginHostProvider()?.NotifyFarmingEventAsync(p => p.OnCardDroppedAsync(ToSnapshot(), appId, gameName, rem)) ?? Task.CompletedTask,
            onFarmingFinished: (cards, continues, waits) =>
            {
                _notify?.Invoke($"{Name}: kartlar bitti", waits
                    ? $"{cards} kart düştü. Saat kasma {BoostHours.Clock(settingsStore.Current.BoostFromMinute)} olunca başlar."
                    : continues
                    ? $"{cards} kart düştü. Saat kasmaya devam ediliyor."
                    : $"{cards} kart düştü. Hesap boşta bekliyor.");
                return _pluginHostProvider()?.NotifyFarmingEventAsync(p => p.OnFarmingFinishedAsync(ToSnapshot())) ?? Task.CompletedTask;
            });

        Bgr = new BgrManager(
            secureStore,
            (key, ct) => Session.RedeemCdKeyAsync(key, ct),
            () => Session.IsLoggedOn,
            logBuffer);

        Session.StateChanged += () =>
        {
            // A logout raises no DisconnectedReason, so the state is what re-arms the post-login steps.
            if (!Session.IsLoggedOn) Interlocked.Exchange(ref _postLoginRan, 0);
            Changed?.Invoke();
        };
        Session.LoggedOnCompleted += OnLoggedOn;
        Session.DisconnectedReason += reason =>
            _ = _pluginHostProvider()?.NotifyBotEventAsync(p => p.OnBotDisconnectedAsync(ToSnapshot(), reason));
        Idler.StateChanged += () => Changed?.Invoke();
        Bgr.Changed += () => Changed?.Invoke();
    }

    public void SaveAuthenticator(AuthenticatorSecrets secrets)
    {
        Authenticator = secrets;
        SecureStore.SaveJson(AuthSecretKey, secrets);
        Changed?.Invoke();
    }

    public (bool Ok, string Message) ImportAuthenticator(string maFile)
    {
        var (secrets, error) = SteamGuardTotp.ParseMaFile(maFile);
        if (secrets is null) return (false, error ?? "Geçersiz .maFile.");
        SaveAuthenticator(secrets);
        return (true, "2FA (.maFile) şifreli kaydedildi.");
    }

    public (bool Ok, string Message) SetAuthenticator(string sharedSecret, string identitySecret, string deviceId)
    {
        if (SteamGuardTotp.GenerateCode(sharedSecret) is null) return (false, "Geçersiz shared_secret (Base64).");
        var steamId = Session.CurrentSteamId64 ?? 0;
        var device = string.IsNullOrWhiteSpace(deviceId) && steamId > 0 ? SteamGuardTotp.GenerateDeviceId(steamId) : deviceId.Trim();
        SaveAuthenticator(new AuthenticatorSecrets(sharedSecret.Trim(), identitySecret.Trim(), device, SteamId64: steamId));
        return (true, "Steam Guard anahtarı kaydedildi.");
    }

    public void RemoveAuthenticator()
    {
        Authenticator = null;
        SecureStore.Remove(AuthSecretKey);
        Changed?.Invoke();
    }

    public async Task<(IReadOnlyList<SteamInventoryItem> Items, string? Error)> RefreshInventoryAsync(CancellationToken ct = default)
    {
        if (!Session.IsLoggedOn || Session.CurrentSteamId64 is not { } sid)
            return (CachedInventory, "Steam bağlı değil.");
        var token = await Session.GetWebAccessTokenAsync(false, ct).ConfigureAwait(false);
        var (items, err) = await WebClient.FetchCommunityInventoryAsync(sid, token, ct).ConfigureAwait(false);
        if (err is null)
        {
            CachedInventory = items;
            Changed?.Invoke();
        }
        return (CachedInventory, err);
    }

    public async Task<int> UnpackAllBoostersAsync(CancellationToken ct = default)
    {
        if (!Session.IsLoggedOn || Session.CurrentSteamId64 is not { } sid) return 0;
        var token = await Session.GetWebAccessTokenAsync(false, ct).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(token)) return 0;
        var packs = await WebClient.FetchBoosterPacksAsync(sid, token, ct).ConfigureAwait(false);
        var opened = 0;
        foreach (var p in packs)
        {
            if (await WebClient.UnpackBoosterPackAsync(sid, token, p, ct).ConfigureAwait(false)) opened++;
            await Task.Delay(400, ct).ConfigureAwait(false);
        }
        return opened;
    }

    public async Task<int> ProcessIncomingOffersAutoAsync(CancellationToken ct = default)
    {
        // Two rounds at once (post-login and `!trades`) would both count the same duplicate as spare.
        await _offerRoundGate.WaitAsync(ct).ConfigureAwait(false);
        try { return await RunOfferRoundAsync(ct).ConfigureAwait(false); }
        finally { _offerRoundGate.Release(); }
    }

    private async Task<int> RunOfferRoundAsync(CancellationToken ct)
    {
        var s = SettingsStore.Current;
        if (!s.AutoAcceptDonations && !s.AutoAcceptFairMatches) return 0;
        if (!Session.IsLoggedOn || Session.CurrentSteamId64 is not { } sid) return 0;
        var token = await Session.GetWebAccessTokenAsync(false, ct).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(token)) return 0;

        var (offers, err) = await WebClient.FetchIncomingTradeOffersAsync(token, ct).ConfigureAwait(false);
        if (err is not null || offers.Count == 0) return 0;

        // Fair matches are judged by our duplicates: an outdated inventory could give away the last copy of a card.
        var allowFairMatches = s.AutoAcceptFairMatches;
        if (allowFairMatches)
        {
            var (_, inventoryError) = await RefreshInventoryAsync(ct).ConfigureAwait(false);
            if (inventoryError is not null)
            {
                allowFairMatches = false;
                LogBuffer.Warn($"Envanter alınamadı, 1:1 takaslar bu turda atlandı: {inventoryError}", Name);
            }
        }
        var inventory = CachedInventory.ToList();

        var acceptedTypes = new HashSet<MatchableItemType>(s.MatchableTypes ?? new[] { MatchableItemType.TradingCard });
        var host = _pluginHostProvider();
        var accepted = 0;

        foreach (var offer in offers)
        {
            var eval = TradeMatcherEngine.EvaluateIncomingOffer(inventory, offer, acceptedTypes, s.AutoAcceptDonations, allowFairMatches);
            var pluginDecision = host is not null
                ? await host.EvaluateIncomingTradeAsync(ToSnapshot(), ToOfferSnapshot(offer), ct).ConfigureAwait(false)
                : TradeDecision.Abstain;

            if (pluginDecision == TradeDecision.Reject) continue;
            if (!eval.IsFair && pluginDecision != TradeDecision.Allow) continue;

            var (ok, msg) = await WebClient.AcceptTradeOfferAsync(sid, token, offer.TradeOfferId, offer.PartnerAccountId, ct).ConfigureAwait(false);
            if (ok)
            {
                accepted++;
                LogBuffer.Success($"Takas #{offer.TradeOfferId} otomatik kabul edildi: {eval.Reason}", Name);
                // The next offers of this round must be judged with these items already gone.
                var givenIds = (offer.ItemsToGive ?? Array.Empty<SteamInventoryItem>()).Select(i => i.AssetId).ToHashSet(StringComparer.Ordinal);
                inventory.RemoveAll(i => givenIds.Contains(i.AssetId));
                inventory.AddRange(offer.ItemsToReceive ?? Array.Empty<SteamInventoryItem>());
                CachedInventory = CachedInventory.Where(i => !givenIds.Contains(i.AssetId)).ToArray();
                if (s.AutoConfirmMatchTrades && Authenticator is { IdentitySecret.Length: > 0 } && msg.Contains("mobil onay", StringComparison.OrdinalIgnoreCase))
                {
                    await Task.Delay(1200, ct).ConfigureAwait(false);
                    await ConfirmTradeOfferAsync(offer.TradeOfferId, ct).ConfigureAwait(false);
                }
            }
        }
        return accepted;
    }

    /// <summary>Approves the mobile confirmation of one trade offer and leaves every other pending confirmation alone.</summary>
    public async Task<bool> ConfirmTradeOfferAsync(string tradeOfferId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(tradeOfferId) || Authenticator is not { IdentitySecret.Length: > 0 } auth) return false;
        if (!Session.IsLoggedOn || Session.CurrentSteamId64 is not { } sid) return false;
        var token = await Session.GetWebAccessTokenAsync(false, ct).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(token)) return false;
        var (list, err) = await WebClient.FetchConfirmationsAsync(sid, token, auth, ct).ConfigureAwait(false);
        var match = list.FirstOrDefault(c => c.Type == MobileConfirmation.TradeType && c.CreatorId == tradeOfferId);
        if (match is null)
        {
            LogBuffer.Warn($"Takas #{tradeOfferId} için mobil onay bulunamadı{(err is null ? "" : $" ({err})")}. Elle onaylayın.", Name);
            return false;
        }
        var (ok, error) = await WebClient.RespondConfirmationAsync(sid, token, auth, match, allow: true, ct).ConfigureAwait(false);
        if (!ok) LogBuffer.Warn($"Takas #{tradeOfferId} onaylanamadı: {error}", Name);
        return ok;
    }

    public async Task<int> ConfirmAllPendingAsync(CancellationToken ct = default) =>
        (await HandleConfirmationsAsync(_ => true, ct).ConfigureAwait(false)).Handled.Count;

    /// <summary>
    /// Fetches the pending mobile confirmations and accepts (true), declines (false) or leaves (null) each one.
    /// Returns the ones that were answered. Without <paramref name="decide"/> it only returns the pending ones.
    /// </summary>
    public async Task<(IReadOnlyList<MobileConfirmation> Handled, string? Error)> HandleConfirmationsAsync(
        Func<MobileConfirmation, bool?>? decide, CancellationToken ct = default)
    {
        if (Authenticator is not { IdentitySecret.Length: > 0 } auth) return ([], "identity_secret ekli değil, onaylar kabul edilemez.");
        if (!Session.IsLoggedOn || Session.CurrentSteamId64 is not { } sid) return ([], "Steam bağlı değil.");
        var token = await Session.GetWebAccessTokenAsync(false, ct).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(token)) return ([], "Token yok.");
        var (list, err) = await WebClient.FetchConfirmationsAsync(sid, token, auth, ct).ConfigureAwait(false);
        if (err is not null) return ([], err);
        if (decide is null) return (list, null);
        var handled = new List<MobileConfirmation>();
        foreach (var confirmation in list)
        {
            if (decide(confirmation) is not { } allow) continue;
            var (ok, _) = await WebClient.RespondConfirmationAsync(sid, token, auth, confirmation, allow, ct).ConfigureAwait(false);
            if (ok) handled.Add(confirmation);
            await Task.Delay(300, ct).ConfigureAwait(false);
        }
        return (handled, null);
    }

    public async Task ShutdownCleanlyAsync(bool clearSaved, CancellationToken ct = default)
    {
        Bgr.Stop();
        await Idler.StopIdlingAsync("Oturum kapatılıyor.", ct).ConfigureAwait(false);
        await Session.LogoutAsync(clearSaved, ct).ConfigureAwait(false);
    }

    public BotSummary ToSummary(bool isActiveSelection)
    {
        var st = Idler.Status;
        var badges = Idler.Badges;
        var cardsLeft = badges.Where(b => !b.IsFoil).Sum(b => b.CardsRemaining);
        var gamesLeft = badges.Count(b => !b.IsFoil && b.CardsRemaining > 0);
        return new BotSummary(
            Id, Name, Session.AuthState.AccountName, Session.CurrentSteamId64 ?? 0,
            Session.IsLoggedOn, isActiveSelection, Session.ConnectionState,
            st.Mode, st.IsPaused, cardsLeft, gamesLeft, st.ElapsedSeconds,
            st.Games.Select(g => g.Name).ToArray(),
            Session.Wallet.Formatted, Authenticator is not null, Bgr.UnusedCount,
            st.IsWaiting ? BoostHours.Clock(SettingsStore.Current.BoostFromMinute) : "");
    }

    public BotSnapshot ToSnapshot()
    {
        var s = ToSummary(false);
        return new BotSnapshot(
            s.Id, s.Name, s.AccountName, s.SteamId64, s.IsLoggedIn,
            s.ConnectionState.ToString(), s.Mode.ToString(), s.IsPaused,
            s.CardsRemaining, s.GamesWithCards, s.ElapsedSeconds,
            s.ActiveGameNames, s.WalletFormatted);
    }

    public static TradeOfferSnapshot ToOfferSnapshot(TradeOfferSummary o) => new(
        o.TradeOfferId, o.PartnerAccountId, o.Message, o.IsOurOffer, o.IsDonation,
        (o.ItemsToGive ?? Array.Empty<SteamInventoryItem>()).Select(ToAssetSnapshot).ToArray(),
        (o.ItemsToReceive ?? Array.Empty<SteamInventoryItem>()).Select(ToAssetSnapshot).ToArray());

    public static TradeAssetSnapshot ToAssetSnapshot(SteamInventoryItem i) => new(
        i.AppId, i.ContextId, i.AssetId, i.ClassId, i.InstanceId, i.Amount,
        i.RealAppId, i.ItemType.ToString(), i.MarketHashName, i.Name, i.Rarity);

    private void OnLoggedOn()
    {
        var steamId = Session.CurrentSteamId64;
        if (_lastSteamId64 is not null && _lastSteamId64 != steamId)
        {
            CachedInventory = Array.Empty<SteamInventoryItem>();
            SteamPoints = null;
            Idler.ResetAccountData();
        }
        _lastSteamId64 = steamId;

        _ = _pluginHostProvider()?.NotifyBotEventAsync(p => p.OnBotLoggedOnAsync(ToSnapshot()));
        if (Interlocked.Exchange(ref _postLoginRan, 1) == 1) return;

        _ = Task.Run(async () =>
        {
            try
            {
                await Idler.RefreshOwnedGamesAsync().ConfigureAwait(false);
                await Idler.RefreshBadgesAsync().ConfigureAwait(false);
                if (Session.CurrentSteamId64 is { } sid)
                {
                    var tok = await Session.GetWebAccessTokenAsync().ConfigureAwait(false);
                    if (!string.IsNullOrWhiteSpace(tok))
                    {
                        SteamPoints = await WebClient.FetchSteamPointsBalanceAsync(sid, tok).ConfigureAwait(false);
                        Changed?.Invoke();
                    }
                }
                var s = SettingsStore.Current;
                if (s.AutoUnpackBoosters) await UnpackAllBoostersAsync().ConfigureAwait(false);
                if (s.AutoAcceptDonations || s.AutoAcceptFairMatches) await ProcessIncomingOffersAutoAsync().ConfigureAwait(false);
                if (s.AutoStartBgr && Bgr.UnusedCount > 0) Bgr.Start();
                if (s.AutoFarmOnLogin && !Idler.Status.IsActive)
                {
                    if (s.FarmingDelayMinutes > 0)
                        await Task.Delay(TimeSpan.FromMinutes(s.FarmingDelayMinutes)).ConfigureAwait(false);
                    if (Session.IsLoggedOn && !Idler.Status.IsActive)
                        await Idler.StartCardFarmingAsync().ConfigureAwait(false);
                }
            }
            catch (Exception ex)
            {
                LogBuffer.Warn($"Giriş sonrası otomasyon: {ex.Message}", Name);
            }
        });
    }

    public void Dispose()
    {
        Bgr.Stop();
        Idler.Dispose();
        if (Session is IDisposable d) d.Dispose();
    }
}
