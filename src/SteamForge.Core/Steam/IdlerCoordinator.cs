using SteamForge.Core.Models;
using SteamForge.Core.Storage;
using SteamForge.Core.Utils;
using SteamForge.Core.Web;

namespace SteamForge.Core.Steam;

/// <summary>
/// Coordinates card farming (with Smart/Solo/Multi/FastCycle, 12 ASF sort orders, early drop checks,
/// GamesPlayedWhileIdle fallback, timed pause) and hour boosting (up to 32 games + custom title).
/// </summary>
public sealed class IdlerCoordinator : IDisposable
{
    private const string OtherDevicePlays = "Başka cihazda oyun açıldı";
    private readonly ISteamGateway _gateway;
    private readonly SteamWebClient _webClient;
    private readonly SettingsStore _settings;
    private readonly IForegroundServiceController _service;
    private readonly LogBuffer _log;
    private readonly string _botTag;
    private readonly Func<IReadOnlyList<uint>, Task>? _onFarmingStarted;
    private readonly Func<uint, string, int, Task>? _onCardDropped;
    private readonly Func<int, bool, bool, Task>? _onFarmingFinished;

    private readonly object _gate = new();
    private CancellationTokenSource? _loopCts;
    private CancellationTokenSource? _tickerCts;
    private CancellationTokenSource? _resumeTimerCts;
    private TaskCompletionSource<bool>? _wakeCheckTcs;

    private readonly Dictionary<uint, double> _extraElapsedHours = new();
    private int _sessionCardsDropped;
    private int? _lastTotalCards;
    private long _activeStartMs;
    private long _accumulatedElapsedSec;
    private long _segmentStartMs;

    public IdlingStatus Status { get; private set; } = IdlingStatus.Inactive;
    public IReadOnlyList<BadgeInfo> Badges { get; private set; } = Array.Empty<BadgeInfo>();
    public bool IsLoadingBadges { get; private set; }
    public string? BadgesError { get; private set; }
    public IReadOnlyList<OwnedGame> OwnedGames { get; private set; } = Array.Empty<OwnedGame>();
    public bool IsLoadingGames { get; private set; }
    public string? GamesError { get; private set; }
    public int LastSessionDropped { get; private set; }
    /// <summary>The clock for the hours of the user. Tests set their own.</summary>
    public Func<DateTime> LocalNow { get; set; } = () => DateTime.Now;

    public event Action? StateChanged;
    public event Action<string>? MessageRaised;

    public IdlerCoordinator(
        ISteamGateway gateway,
        SteamWebClient webClient,
        SettingsStore settings,
        IForegroundServiceController service,
        LogBuffer log,
        string botTag = "main",
        Func<IReadOnlyList<uint>, Task>? onFarmingStarted = null,
        Func<uint, string, int, Task>? onCardDropped = null,
        Func<int, bool, bool, Task>? onFarmingFinished = null)
    {
        _gateway = gateway;
        _webClient = webClient;
        _settings = settings;
        _service = service;
        _log = log;
        _botTag = botTag;
        _onFarmingStarted = onFarmingStarted;
        _onCardDropped = onCardDropped;
        _onFarmingFinished = onFarmingFinished;

        _gateway.NewInventoryItemsReceived += OnNewInventoryItem;
        _gateway.OtherClientPlayingChanged += OnOtherClientChanged;
    }

    public async Task RefreshBadgesAsync(bool forceTokenRefresh = false, CancellationToken ct = default)
    {
        if (!_gateway.IsLoggedOn || _gateway.CurrentSteamId64 is not { } sid) return;
        IsLoadingBadges = true;
        BadgesError = null;
        Notify();
        try
        {
            var token = await _gateway.GetWebAccessTokenAsync(forceTokenRefresh, ct).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(token))
            {
                BadgesError = "Steam web erişim belirteci alınamadı.";
                return;
            }
            var prevById = Badges.ToDictionary(b => b.AppId);
            var (badges, err) = await _webClient.FetchAllBadgesAsync(sid, token, ct).ConfigureAwait(false);
            if (err is not null && !forceTokenRefresh && err.Contains("kabul edilmedi", StringComparison.OrdinalIgnoreCase))
            {
                var fresh = await _gateway.GetWebAccessTokenAsync(true, ct).ConfigureAwait(false);
                if (!string.IsNullOrWhiteSpace(fresh))
                    (badges, err) = await _webClient.FetchAllBadgesAsync(sid, fresh, ct).ConfigureAwait(false);
            }
            if (_gateway.CurrentSteamId64 is { } current && current != sid) return; // Account changed meanwhile.
            BadgesError = err;
            if (err is null)
            {
                Badges = badges.OrderByDescending(b => b.CardsRemaining).ThenByDescending(b => b.PlaytimeHours).ToArray();
                if (Status.Mode == IdlingMode.CardFarm)
                {
                    var nowTotal = Badges.Where(b => !b.IsFoil).Sum(b => b.CardsRemaining);
                    if (_lastTotalCards is { } prevTotal && nowTotal < prevTotal)
                    {
                        var diff = prevTotal - nowTotal;
                        _sessionCardsDropped += diff;
                        LastSessionDropped = _sessionCardsDropped;
                        foreach (var b in Badges)
                        {
                            if (prevById.TryGetValue(b.AppId, out var pb) && b.CardsRemaining < pb.CardsRemaining && _onCardDropped is not null)
                                _ = _onCardDropped(b.AppId, b.Name, b.CardsRemaining);
                        }
                        _log.Success($"Yeni kart düştü (+{diff})! Kalan: {nowTotal}", _botTag);
                    }
                    _lastTotalCards = nowTotal;
                }
                _extraElapsedHours.Clear();
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            // One failed request must not end the farming loop or the post-login steps; the next check retries.
            BadgesError = ex.Message;
        }
        finally
        {
            IsLoadingBadges = false;
            Notify();
        }
    }

    public async Task RefreshOwnedGamesAsync(CancellationToken ct = default)
    {
        if (!_gateway.IsLoggedOn) return;
        IsLoadingGames = true;
        GamesError = null;
        Notify();
        try
        {
            var games = await _gateway.FetchOwnedGamesAsync(ct).ConfigureAwait(false);
            OwnedGames = games;
            if (games.Count == 0)
                GamesError = "Kütüphane boş döndü veya gizli (manuel AppID ekleyebilirsiniz).";
        }
        catch (Exception ex)
        {
            GamesError = ex.Message;
        }
        finally
        {
            IsLoadingGames = false;
            Notify();
        }
    }

    /// <summary>Forgets library and badge data that belongs to the previously signed-in account.</summary>
    public void ResetAccountData()
    {
        Badges = Array.Empty<BadgeInfo>();
        OwnedGames = Array.Empty<OwnedGame>();
        BadgesError = null;
        GamesError = null;
        _lastTotalCards = null;
        _extraElapsedHours.Clear();
        Notify();
    }

    public void UpdateOwnedGameHeaders(IReadOnlyDictionary<uint, string> headersByAppId)
    {
        if (headersByAppId.Count == 0 || OwnedGames.Count == 0) return;
        OwnedGames = OwnedGames.Select(g => headersByAppId.TryGetValue(g.AppId, out var url) ? g with { HeaderUrl = url } : g).ToArray();
        Notify();
    }

    public async Task<bool> AddManualGameAsync(uint appId, string customName, CancellationToken ct = default)
    {
        var name = string.IsNullOrWhiteSpace(customName)
            ? (await _webClient.FetchStoreAppNameAsync(appId, ct).ConfigureAwait(false)) ?? $"App {appId}"
            : customName.Trim();
        _settings.AddOrUpdateManualGame(new OwnedGame(appId, name, 0, IsManual: true));
        Notify();
        return true;
    }

    public async Task<bool> StartCardFarmingAsync(CancellationToken ct = default)
    {
        if (!_gateway.IsLoggedOn)
        {
            MessageRaised?.Invoke("Önce Steam'e bağlanın.");
            return false;
        }
        if (Badges.Count == 0)
        {
            await RefreshBadgesAsync(false, ct).ConfigureAwait(false);
        }
        var plan = ComputeCurrentPlan();
        if (plan.Phase == FarmPhase.Completed)
        {
            MessageRaised?.Invoke("Düşürülecek kart hakkı bulunamadı.");
            return false;
        }

        await StopInternalAsync(clearGames: false, ct).ConfigureAwait(false);
        _sessionCardsDropped = 0;
        LastSessionDropped = 0;
        _lastTotalCards = Badges.Where(b => !b.IsFoil).Sum(b => b.CardsRemaining);
        _activeStartMs = NowMs();
        _segmentStartMs = _activeStartMs;
        _accumulatedElapsedSec = 0;

        _loopCts = new CancellationTokenSource();
        var loopCt = _loopCts.Token;
        _service.StartService();

        var activeGames = ResolveActiveGames(plan.SelectedAppIds);
        Status = new IdlingStatus(
            Mode: IdlingMode.CardFarm,
            StartedAtMs: _activeStartMs,
            ActiveGames: activeGames,
            CardStats: new CardFarmStats(plan.Phase, plan.TotalGamesWithDrops, plan.EligibleGamesCount, plan.TotalCardsRemaining, 0, plan.SkippedRefundableCount));
        Notify();

        await _gateway.SetGamesPlayedAsync(plan.SelectedAppIds, null, loopCt).ConfigureAwait(false);
        _log.Success($"Kart düşürme başladı ({plan.Phase.Label()}): {string.Join(", ", activeGames.Take(3).Select(g => g.Name))}", _botTag);
        if (_onFarmingStarted is not null) _ = _onFarmingStarted(plan.SelectedAppIds);

        StartTicker();
        _ = Task.Run(() => CardFarmLoopAsync(loopCt), loopCt);
        return true;
    }

    public async Task<bool> StartHourBoostingAsync(IReadOnlyList<uint>? overrideAppIds = null, string? overrideCustomTitle = null, CancellationToken ct = default)
    {
        if (!_gateway.IsLoggedOn)
        {
            MessageRaised?.Invoke("Önce Steam'e bağlanın.");
            return false;
        }
        var ids = (overrideAppIds ?? _settings.SelectedHourBoostIds.ToArray()).Where(i => i > 0).Distinct().Take(32).ToArray();
        var title = overrideCustomTitle ?? _settings.Current.CustomHourBoostTitle;
        if (ids.Length == 0 && string.IsNullOrWhiteSpace(title))
        {
            MessageRaised?.Invoke("En az bir oyun seçin veya özel oyun başlığı girin.");
            return false;
        }

        await StopInternalAsync(clearGames: false, ct).ConfigureAwait(false);
        _service.StartService();
        // Games named in a command are played at once: whoever types them means now.
        var keepsHours = overrideAppIds is null && overrideCustomTitle is null;
        await PlayHoursAsync(ids, title, _settings.Current.TargetDurationMinutes, keepsHours, null, ct).ConfigureAwait(false);
        if (!Status.IsWaiting)
            _log.Success($"Saat kasma başladı ({ids.Length} oyun{(string.IsNullOrWhiteSpace(title) ? "" : $" • {title}")}).", _botTag);
        StartTicker();
        return true;
    }

    private bool HoursOpen => BoostHours.IsOpen(_settings.Current, LocalNow());

    private async Task PlayHoursAsync(IReadOnlyList<uint> ids, string? title, int targetMinutes, bool keepsHours, CardFarmStats? stats, CancellationToken ct)
    {
        title = string.IsNullOrWhiteSpace(title) ? null : title;
        var waits = keepsHours && !HoursOpen;
        _activeStartMs = NowMs();
        _segmentStartMs = _activeStartMs;
        _accumulatedElapsedSec = 0;
        Status = new IdlingStatus(
            Mode: IdlingMode.HourBoost,
            IsPaused: waits,
            PauseReason: waits ? IdlingStatus.OutsideHours : null,
            StartedAtMs: _activeStartMs,
            TargetDurationMinutes: targetMinutes,
            ActiveGames: ResolveActiveGames(ids),
            CustomTitle: title,
            CardStats: stats,
            KeepsHours: keepsHours);
        Notify();
        await _gateway.SetGamesPlayedAsync(waits ? Array.Empty<uint>() : ids, waits ? null : title, ct).ConfigureAwait(false);
        if (waits) LogWaiting();
    }

    private void LogWaiting() => _log.Info($"Saat aralığı dışında, saat kasma {BoostHours.Clock(_settings.Current.BoostFromMinute)} olunca başlar.", _botTag);

    /// <summary>Waits outside the hours of the user and goes on when they begin. A pause by the user or by another device stays.</summary>
    private async Task FollowHoursAsync()
    {
        if (!Status.KeepsHours) return;
        if (!HoursOpen)
        {
            if (!Status.IsPaused) await PauseIdlingAsync(IdlingStatus.OutsideHours).ConfigureAwait(false);
            return;
        }
        if (!Status.IsWaiting) return;
        var s = _settings.Current;
        if (_gateway.IsPlayingOnOtherClient && s.AutoPauseOnOtherSession && !s.IgnoreClientStatus)
        {
            Status = Status with { PauseReason = OtherDevicePlays };
            Notify();
        }
        else await ResumeIdlingAsync().ConfigureAwait(false);
    }

    public async Task UpdateHourBoostGamesAsync(CancellationToken ct = default)
    {
        if (Status.Mode != IdlingMode.HourBoost) return;
        var ids = _settings.SelectedHourBoostIds.Where(i => i > 0).Distinct().Take(32).ToArray();
        var title = _settings.Current.CustomHourBoostTitle;
        if (ids.Length == 0 && string.IsNullOrWhiteSpace(title)) return;

        Status = Status with { ActiveGames = ResolveActiveGames(ids), CustomTitle = string.IsNullOrWhiteSpace(title) ? null : title, KeepsHours = true };
        Notify();
        if (!Status.IsPaused)
            await _gateway.SetGamesPlayedAsync(ids, title, ct).ConfigureAwait(false);
        _log.Info($"Saat kasma listesi güncellendi ({ids.Length} oyun).", _botTag);
    }

    public void CheckCardDropsNow() => _wakeCheckTcs?.TrySetResult(true);

    public async Task PauseIdlingAsync(string reason = "Kullanıcı duraklattı", long resumeAfterSeconds = 0, CancellationToken ct = default)
    {
        if (!Status.IsActive || (Status.IsPaused && !Status.IsWaiting)) return;
        _accumulatedElapsedSec = ComputeElapsedSeconds();
        Status = Status with { IsPaused = true, PauseReason = reason, ElapsedSeconds = _accumulatedElapsedSec };
        Notify();
        await _gateway.SetGamesPlayedAsync(Array.Empty<uint>(), null, ct).ConfigureAwait(false);
        _log.Info($"Duraklatıldı: {reason}", _botTag);

        _resumeTimerCts?.Cancel();
        if (resumeAfterSeconds > 0)
        {
            _resumeTimerCts = new CancellationTokenSource();
            var rct = _resumeTimerCts.Token;
            _ = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(resumeAfterSeconds), rct).ConfigureAwait(false);
                    await ResumeIdlingAsync().ConfigureAwait(false);
                }
                catch (OperationCanceledException) { }
            }, rct);
        }
    }

    public async Task ResumeIdlingAsync(CancellationToken ct = default)
    {
        if (!Status.IsActive || !Status.IsPaused) return;
        _resumeTimerCts?.Cancel();
        if (Status.KeepsHours && !HoursOpen)
        {
            if (Status.IsWaiting) return;
            Status = Status with { PauseReason = IdlingStatus.OutsideHours };
            Notify();
            LogWaiting();
            return;
        }
        _segmentStartMs = NowMs();
        Status = Status with { IsPaused = false, PauseReason = null };
        Notify();
        await _gateway.SetGamesPlayedAsync(Status.Games.Select(g => g.AppId).ToArray(), Status.CustomTitle, ct).ConfigureAwait(false);
        _log.Info("Oturum devam ettirildi.", _botTag);
    }

    public async Task StopIdlingAsync(string reason = "Durduruldu.", CancellationToken ct = default)
    {
        var wasActive = Status.IsActive;
        await StopInternalAsync(clearGames: true, ct).ConfigureAwait(false);
        if (wasActive)
        {
            _log.Info(reason, _botTag);
        }
    }

    private async Task CardFarmLoopAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested && Status.Mode == IdlingMode.CardFarm)
            {
                var plan = ComputeCurrentPlan();
                var s = _settings.Current;
                var delayMs = CardFarmPlanner.ComputeNextCheckDelayMs(plan, Badges, _extraElapsedHours, s.CardDropThresholdHours, s.CardCheckIntervalMinutes);
                var nextAt = NowMs() + delayMs;
                Status = Status with { CardStats = Status.Stats with { NextCheckAtMs = nextAt } };
                Notify();

                var wake = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                _wakeCheckTcs = wake;
                var elapsedBefore = ComputeElapsedSeconds();
                try
                {
                    await Task.WhenAny(Task.Delay((int)Math.Min(delayMs, int.MaxValue), ct), wake.Task).ConfigureAwait(false);
                }
                catch (OperationCanceledException) { break; }
                if (ct.IsCancellationRequested) break;
                if (Status.IsPaused || !_gateway.IsLoggedOn) continue;

                // Track elapsed warmup hours in case Steam hasn't updated badge HTML playtime yet.
                // Uses the time really played: the wait can end early or contain a pause.
                var deltaHours = Math.Max(0, ComputeElapsedSeconds() - elapsedBefore) / 3600.0;
                foreach (var g in Status.Games)
                    _extraElapsedHours[g.AppId] = _extraElapsedHours.GetValueOrDefault(g.AppId) + deltaHours;

                // FAST_CYCLE: briefly stop and restart game to flush Steam's card drop timer.
                if (plan.UsesFastCycleFlush && plan.SelectedAppIds.Count == 1)
                {
                    await _gateway.SetGamesPlayedAsync(Array.Empty<uint>(), null, ct).ConfigureAwait(false);
                    await Task.Delay(TimeSpan.FromSeconds(s.FastCycleFlushSeconds), ct).ConfigureAwait(false);
                }

                await RefreshBadgesAsync(false, ct).ConfigureAwait(false);
                var nextPlan = ComputeCurrentPlan();
                if (nextPlan.Phase == FarmPhase.Completed)
                {
                    _log.Success($"Tüm kart hakları tamamlandı! (Bu oturum: {_sessionCardsDropped} kart)", _botTag);
                    var next = GamesAfterFarming(s);
                    if (_onFarmingFinished is not null) _ = _onFarmingFinished(_sessionCardsDropped, next is not null, next is { KeepsHours: true } && !HoursOpen);
                    if (next is { } hours) await ContinueWithHoursAsync(hours.Ids, hours.Title, hours.TargetMinutes, hours.KeepsHours, ct).ConfigureAwait(false);
                    else await StopInternalAsync(clearGames: true, ct).ConfigureAwait(false);
                    return;
                }

                var currentIds = Status.Games.Select(g => g.AppId).ToArray();
                var changed = !currentIds.SequenceEqual(nextPlan.SelectedAppIds) || plan.UsesFastCycleFlush;
                var nextGames = ResolveActiveGames(nextPlan.SelectedAppIds);
                Status = Status with
                {
                    ActiveGames = nextGames,
                    CardStats = new CardFarmStats(nextPlan.Phase, nextPlan.TotalGamesWithDrops, nextPlan.EligibleGamesCount, nextPlan.TotalCardsRemaining, _sessionCardsDropped, nextPlan.SkippedRefundableCount),
                };
                Notify();
                if (changed && !Status.IsPaused)
                {
                    await _gateway.SetGamesPlayedAsync(nextPlan.SelectedAppIds, null, ct).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException) { }
    }

    /// <summary>What to play once every card has dropped: the idle games if set, else the hour boost selection. Null means stay idle.</summary>
    private (IReadOnlyList<uint> Ids, string? Title, int TargetMinutes, bool KeepsHours)? GamesAfterFarming(AppSettings s)
    {
        var idle = s.GamesPlayedWhileIdle ?? Array.Empty<uint>();
        if (idle.Count > 0 || !string.IsNullOrWhiteSpace(s.CustomGamePlayedWhileIdle))
            return (idle, s.CustomGamePlayedWhileIdle, 0, false);
        var selected = _settings.SelectedHourBoostIds.ToArray();
        if (s.HourBoostAfterFarming && (selected.Length > 0 || !string.IsNullOrWhiteSpace(s.CustomHourBoostTitle)))
            return (selected, s.CustomHourBoostTitle, s.TargetDurationMinutes, true);
        return null;
    }

    /// <summary>Changes the running session in place: stopping it first would end the Android service, which cannot be started again in the background.</summary>
    private async Task ContinueWithHoursAsync(IReadOnlyList<uint> ids, string? title, int targetMinutes, bool keepsHours, CancellationToken ct)
    {
        await PlayHoursAsync(ids, title, targetMinutes, keepsHours, new CardFarmStats(FarmPhase.IdleWhileEmpty, SessionCardsDropped: _sessionCardsDropped), ct).ConfigureAwait(false);
        if (!Status.IsWaiting)
            _log.Info($"Kartlar bitti, saat kasmaya geçildi: {string.Join(", ", Status.Games.Take(3).Select(g => g.Name).Append(Status.CustomTitle).Where(n => n is not null))}", _botTag);
    }

    private void StartTicker()
    {
        _tickerCts?.Cancel();
        _tickerCts = new CancellationTokenSource();
        var ct = _tickerCts.Token;
        _ = Task.Run(async () =>
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
            try
            {
                while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
                {
                    if (!Status.IsActive) continue;
                    await FollowHoursAsync().ConfigureAwait(false);
                    if (Status.IsPaused) continue;
                    var elapsed = ComputeElapsedSeconds();
                    Status = Status with { ElapsedSeconds = elapsed };

                    if (Status.Mode == IdlingMode.HourBoost && Status.TargetDurationMinutes > 0 &&
                        elapsed >= Status.TargetDurationMinutes * 60L)
                    {
                        await StopIdlingAsync($"Hedef süre ({Formatters.FormatTargetMinutes(Status.TargetDurationMinutes)}) doldu.").ConfigureAwait(false);
                        break;
                    }
                }
            }
            catch (OperationCanceledException) { }
        }, ct);
    }

    private async Task StopInternalAsync(bool clearGames, CancellationToken ct)
    {
        _loopCts?.Cancel();
        _loopCts?.Dispose();
        _loopCts = null;
        _tickerCts?.Cancel();
        _tickerCts?.Dispose();
        _tickerCts = null;
        _resumeTimerCts?.Cancel();
        _wakeCheckTcs?.TrySetCanceled();
        Status = IdlingStatus.Inactive;
        Notify();
        _service.StopService();
        if (clearGames)
        {
            // Also sent while offline, so the gateway does not resume these games after reconnecting.
            try { await _gateway.SetGamesPlayedAsync(Array.Empty<uint>(), null, ct).ConfigureAwait(false); } catch { }
        }
    }

    private CardFarmPlan ComputeCurrentPlan()
    {
        var s = _settings.Current;
        return CardFarmPlanner.ComputePlan(
            badges: Badges,
            strategy: s.CardStrategy,
            sortOrder: s.CardSortOrder,
            thresholdHours: s.CardDropThresholdHours,
            excludedAppIds: _settings.ExcludedCardIds.ToHashSet(),
            extraElapsedHours: _extraElapsedHours,
            priorityQueueAppIds: _settings.PriorityQueueIds.ToArray(),
            idlePriorityQueueOnly: s.IdlePriorityQueueOnly,
            idleRefundableGames: s.IdleRefundableGames);
    }

    private IReadOnlyList<ActiveGame> ResolveActiveGames(IReadOnlyList<uint> ids)
    {
        var ownedById = OwnedGames.ToDictionary(g => g.AppId, g => g.Name);
        var manualById = _settings.ManualGames.ToDictionary(g => g.AppId, g => g.Name);
        var badgeById = Badges.ToDictionary(b => b.AppId, b => b.Name);
        return ids.Select(id =>
        {
            var name = ownedById.GetValueOrDefault(id)
                ?? badgeById.GetValueOrDefault(id)
                ?? manualById.GetValueOrDefault(id)
                ?? $"App {id}";
            return new ActiveGame(id, name);
        }).ToArray();
    }

    private void OnNewInventoryItem()
    {
        if (Status.Mode == IdlingMode.CardFarm && !Status.IsPaused)
        {
            _log.Info("Yeni envanter öğesi bildirimi — kartlar erken kontrol ediliyor...", _botTag);
            CheckCardDropsNow();
        }
    }

    private void OnOtherClientChanged(bool playingElsewhere)
    {
        var s = _settings.Current;
        if (s.IgnoreClientStatus || !Status.IsActive) return;
        if (playingElsewhere && s.AutoPauseOnOtherSession && !Status.IsPaused)
            _ = PauseIdlingAsync(OtherDevicePlays);
        else if (!playingElsewhere && s.AutoResumeAfterOtherSession && Status.IsPaused &&
                 Status.PauseReason == OtherDevicePlays)
            _ = ResumeIdlingAsync();
    }

    private long ComputeElapsedSeconds()
    {
        if (Status.IsPaused) return _accumulatedElapsedSec;
        return _accumulatedElapsedSec + Math.Max(0, (NowMs() - _segmentStartMs) / 1000L);
    }

    private static long NowMs() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    private void Notify() { lock (_gate) { } StateChanged?.Invoke(); }

    public void Dispose()
    {
        _gateway.NewInventoryItemsReceived -= OnNewInventoryItem;
        _gateway.OtherClientPlayingChanged -= OnOtherClientChanged;
        _loopCts?.Cancel();
        _tickerCts?.Cancel();
        _resumeTimerCts?.Cancel();
    }
}
