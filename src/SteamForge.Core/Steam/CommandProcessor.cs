using System.Text;
using SteamForge.Core.Models;
using SteamForge.Core.Plugins;
using SteamForge.Core.Security;
using SteamForge.Core.Trading;
using SteamForge.Core.Utils;
using SteamForge.Sdk;

namespace SteamForge.Core.Steam;

public sealed record CommandResult(bool Success, string Message);

/// <summary>
/// Clean-room ASF-style `!command` engine shared across the UI console, headless CLI REPL,
/// remote IPC (`POST /api/v1/command` & `POST /Api/Command`), and dynamically loaded `ICommandPlugin`s.
/// </summary>
public sealed class CommandProcessor(
    BotManager botManager,
    Func<TradeMatcherCoordinator?> matcherProvider,
    Func<PluginHost?> pluginHostProvider,
    Action? onExitRequested = null,
    Func<Diagnostics.SelfCheck?>? selfCheckProvider = null)
{
    private const int MaxHistory = 150;
    private readonly object _gate = new();
    private readonly List<CommandHistoryEntry> _history = new();
    private long _seq;

    public event Action? HistoryChanged;

    public IReadOnlyList<CommandHistoryEntry> History
    {
        get { lock (_gate) return _history.ToArray(); }
    }

    public void ClearHistory()
    {
        lock (_gate) _history.Clear();
        HistoryChanged?.Invoke();
    }

    /// <summary>The command and its arguments exactly as they will be run, for code that has to decide whether it may run.</summary>
    public static IReadOnlyList<string> Split(string? rawInput)
    {
        var trimmed = (rawInput ?? "").Trim('\uFEFF', ' ', '\t', '\r', '\n');
        var parts = Tokenize(trimmed.StartsWith('!') ? trimmed[1..].Trim() : trimmed);
        if (parts.Count > 0) parts[0] = parts[0].ToLowerInvariant();
        return parts;
    }

    public async Task<CommandResult> ExecuteAsync(string rawInput, CancellationToken ct = default)
    {
        var trimmed = (rawInput ?? "").Trim('\uFEFF', ' ', '\t', '\r', '\n');
        if (string.IsNullOrEmpty(trimmed)) return new CommandResult(false, "Boş komut.");
        var parts = Split(trimmed);
        if (parts.Count == 0) return new CommandResult(false, "Boş komut.");

        var cmd = parts[0];
        var args = parts.Skip(1).ToArray();

        CommandResult result;
        try
        {
            result = await DispatchAsync(cmd, args, trimmed, ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            result = new CommandResult(false, $"Komut hatası: {ex.Message}");
        }
        result = result with { Message = Localization.L.T(result.Message) };

        lock (_gate)
        {
            _history.Add(new CommandHistoryEntry(
                ++_seq,
                trimmed.StartsWith('!') ? trimmed : "!" + trimmed,
                result.Message,
                !result.Success,
                DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()));
            if (_history.Count > MaxHistory) _history.RemoveRange(0, _history.Count - MaxHistory);
        }
        HistoryChanged?.Invoke();
        return result;
    }

    private async Task<CommandResult> DispatchAsync(string cmd, string[] args, string raw, CancellationToken ct)
    {
        switch (cmd)
        {
            case "help":
            case "h":
            case "?":
            {
                var sb = new StringBuilder(BaseHelp);
                var pluginCmds = pluginHostProvider()?.ListPluginCommands();
                if (pluginCmds is { Count: > 0 })
                {
                    sb.AppendLine("\nEklenti komutları:");
                    foreach (var pc in pluginCmds)
                        sb.AppendLine($"  !{pc.Name} — {pc.Description}");
                }
                return new CommandResult(true, sb.ToString().TrimEnd());
            }

            case "version":
            case "v":
                return new CommandResult(true, $"{AppInfo.Name} v{AppInfo.Version} (.NET {Environment.Version})");

            case "bots":
            {
                var lines = botManager.AllBots.Select(b =>
                {
                    var s = b.ToSummary(b.Id == botManager.ActiveBotId);
                    var mark = s.IsActiveSelection ? "*" : " ";
                    return $"{mark} {s.Name} ({(string.IsNullOrEmpty(s.AccountName) ? "giriş yok" : s.AccountName)}) — {DescribeConnection(s)}";
                });
                return new CommandResult(true, string.Join("\n", lines));
            }

            case "status":
                return FormatStatus(botManager.ResolveTargets(args.FirstOrDefault()));

            case "sa":
            case "statusall":
                return FormatStatus(botManager.AllBots);

            case "start":
            {
                var targets = botManager.ResolveTargets(args.FirstOrDefault());
                var offline = targets.Where(b => !b.Session.IsLoggedOn && b.Session.HasSavedSession).ToArray();
                if (offline.Length < 2)
                    return await ForEachListAsync(targets, b => Task.FromResult(
                        b.Session.IsLoggedOn ? "Zaten bağlı." : b.Session.ReconnectNow() ? "Bağlantı başlatıldı." : NoSavedSession));
                _ = botManager.AutoLoginAllSaved(only: offline);
                return await ForEachListAsync(targets, b => Task.FromResult(Array.IndexOf(offline, b) switch
                {
                    0 => "Bağlantı başlatıldı.",
                    > 0 and var place => $"{place * 10} sn sonra bağlanacak.",
                    _ => b.Session.IsLoggedOn ? "Zaten bağlı." : NoSavedSession,
                }));
            }

            case "stop":
                return await ForEachAsync(args.FirstOrDefault(), async b =>
                {
                    await b.Idler.StopIdlingAsync("Komutla durduruldu.", ct);
                    await b.Session.LogoutAsync(false, ct);
                    return "Durduruldu.";
                });

            case "restart":
                return await ForEachAsync(args.FirstOrDefault(), b => Task.FromResult(b.Session.ReconnectNow() ? "Yeniden bağlanılıyor." : NoSavedSession));

            case "farm":
                return await ForEachAsync(args.FirstOrDefault(), async b =>
                    await b.Idler.StartCardFarmingAsync(ct) ? "Kart düşürme başlatıldı." : "Başlatılamadı (bağlantı veya kart hakkı yok).");

            case "pause":
            case "pause~":
            {
                var (targets, rest) = SplitTargets(args);
                long secs = 0;
                if (rest.Length > 0 && (!long.TryParse(rest[0], out secs) || secs is < 0 or > MaxPauseSeconds))
                    return new CommandResult(false, $"Kullanım: !pause [bot] [saniye] (0-{MaxPauseSeconds}, boş veya 0 = süresiz)");
                return await ForEachListAsync(targets, async b =>
                {
                    if (!b.Idler.Status.IsActive) return "Duraklatılacak bir işlem çalışmıyor.";
                    if (b.Idler.Status is { IsPaused: true, IsWaiting: false }) return "Zaten duraklatılmış.";
                    await b.Idler.PauseIdlingAsync(secs > 0 ? $"Komutla duraklatıldı ({secs} sn)" : "Komutla duraklatıldı", secs, ct);
                    return secs > 0 ? $"Duraklatıldı ({secs} sn)." : "Süresiz duraklatıldı.";
                });
            }

            case "resume":
                return await ForEachAsync(args.FirstOrDefault(), async b =>
                {
                    if (!b.Idler.Status.IsActive) return "Devam ettirilecek bir işlem yok.";
                    await b.Idler.ResumeIdlingAsync(ct);
                    return Waiting(b) ?? "Devam ettirildi.";
                });

            case "boost":
                return await ForEachAsync(args.FirstOrDefault(), async b =>
                {
                    if (!b.Session.IsLoggedOn) return $"Başlatılamadı: {NotConnected}";
                    if (!await b.Idler.StartHourBoostingAsync(ct: ct)) return "Başlatılamadı: Saat Kas sayfasında seçili oyun veya başlık yok.";
                    return Waiting(b) ?? "Saat kasma başlatıldı.";
                });

            case "select":
            {
                var target = args.Length == 1 ? botManager.ResolveTargets(args[0]) : Array.Empty<BotInstance>();
                if (target.Count != 1) return new CommandResult(false, "Kullanım: !select <bot>");
                botManager.SelectBot(target[0].Id);
                return new CommandResult(true, $"Seçili bot: {target[0].Name}");
            }

            case "addbot":
            {
                if (args.Length != 1) return new CommandResult(false, "Kullanım: !addbot <ad>");
                var (added, error) = botManager.AddBot(args[0]);
                return added is null ? new CommandResult(false, error!) : new CommandResult(true, $"{added.Name} eklendi. Giriş için: !qr {added.Name}");
            }

            case "removebot":
            {
                if (args.Length is 0 or > 2) return new CommandResult(false, "Kullanım: !removebot <bot> onayla");
                if (args[0] == "*" || args[0].Contains(',') || botManager.ResolveTargets(args[0]) is not [var target])
                    return new CommandResult(false, "Tek bir bot adı yazın.");
                if (target.Id == BotInstance.DefaultBotId) return new CommandResult(false, "Ana bot silinemez.");
                if (args.Length != 2 || !IsConfirmation(args[1]))
                    return new CommandResult(false, $"{target.Name} botunun oturumu, 2FA anahtarları, CD anahtarları ve ayarları kalıcı olarak silinir, geri alınamaz. Onaylamak için: !removebot {target.Name} onayla");
                await botManager.RemoveBotAsync(target.Id, ct);
                return new CommandResult(true, $"{target.Name} ve diskteki tüm verisi silindi.");
            }

            case "purge":
            {
                var leftovers = botManager.FindLeftoverBotIds();
                if (leftovers.Count == 0) return new CommandResult(true, "Silinmiş botlardan kalan veri yok.");
                if (args.Length != 1 || !IsConfirmation(args[0]))
                    return new CommandResult(false, $"Silinmiş botlardan kalan veri: {string.Join(", ", leftovers)}. Oturum, 2FA ve CD anahtarlarıyla birlikte kalıcı silmek için: !purge onayla");
                return new CommandResult(true, $"Kalıcı olarak silindi: {string.Join(", ", botManager.PurgeLeftovers())}");
            }

            case "qr":
                return await StartQrLoginAsync(args.FirstOrDefault(), ct);

            case "reset":
                return await ForEachAsync(args.FirstOrDefault(), async b => { await b.Idler.StopIdlingAsync("Sıfırlandı.", ct); return "Oyun durumu temizlendi."; });

            case "play":
            {
                var (targets, rest) = SplitTargets(args);
                if (rest.Length == 0) return new CommandResult(false, "Kullanım: !play [bot] <appId1,appId2|\"Özel Başlık\">");
                var ids = new List<uint>();
                var titleParts = new List<string>();
                foreach (var tok in rest)
                {
                    foreach (var sub in tok.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    {
                        if (uint.TryParse(sub, out var id) && id > 0) ids.Add(id);
                        else titleParts.Add(sub);
                    }
                }
                var custom = string.Join(" ", titleParts).Trim();
                return await ForEachListAsync(targets, async b =>
                {
                    if (!b.Session.IsLoggedOn) return $"Başlatılamadı: {NotConnected}";
                    if (!await b.Idler.StartHourBoostingAsync(ids, string.IsNullOrEmpty(custom) ? null : custom, ct))
                        return "Başlatılamadı: geçerli bir AppID veya özel başlık yok.";
                    // Text that is not an AppID is played as a custom title, so say so instead of "0 oyun".
                    var parts = new List<string>();
                    if (ids.Count > 0) parts.Add($"{ids.Count} oyun");
                    if (custom.Length > 0) parts.Add($"özel başlık \"{custom}\"");
                    return $"Çalıştırılıyor: {string.Join(" • ", parts)}.";
                });
            }

            case "addlicense":
            {
                var (targets, rest) = SplitTargets(args);
                var ids = ParseUints(rest);
                if (ids.Count == 0) return new CommandResult(false, "Kullanım: !addlicense [bot] <appId1,appId2>");
                return await ForEachListAsync(targets, async b => (await b.Session.RequestFreeLicensesAsync(ids, ct)).Message);
            }

            case "redeem":
            {
                var (targets, rest) = SplitTargets(args);
                var keys = BgrManager.ParseKeys(string.Join("\n", rest));
                if (keys.Count == 0) return new CommandResult(false, "Kullanım: !redeem [bot] <KEY1,KEY2>");
                return await ForEachListAsync(targets, async b =>
                {
                    var partsOut = new List<string>();
                    foreach (var (k, _) in keys)
                    {
                        var r = await b.Session.RedeemCdKeyAsync(k, ct);
                        partsOut.Add($"{BgrManager.MaskKey(k)}: {r.Detail}");
                    }
                    return string.Join("; ", partsOut);
                });
            }

            case "bgr":
                return await ForEachAsync(args.FirstOrDefault(), b =>
                {
                    var list = b.Bgr.Snapshot();
                    return Task.FromResult($"BGR: {list.Count(e => e.Status == BgrKeyStatus.Unused)} bekliyor, {list.Count(e => e.Status == BgrKeyStatus.Used)} kullanıldı, toplam {list.Count} ({(b.Bgr.IsRunning ? "çalışıyor" : "durdu")}).");
                });

            case "bgradd":
            {
                var (targets, rest) = SplitTargets(args);
                var text = string.Join("\n", rest);
                return await ForEachListAsync(targets, b =>
                {
                    var n = b.Bgr.AddKeysFromText(text);
                    return Task.FromResult($"{n} anahtar eklendi (bekleyen: {b.Bgr.UnusedCount}).");
                });
            }

            case "bgrstart":
                return await ForEachAsync(args.FirstOrDefault(), b => Task.FromResult(b.Bgr.Start() ? "BGR başlatıldı." : "BGR başlatılamadı."));

            case "bgrstop":
                return await ForEachAsync(args.FirstOrDefault(), b => { b.Bgr.Stop(); return Task.FromResult("BGR durduruldu."); });

            case "bgrclear":
                return await ForEachAsync(args.FirstOrDefault(), b => Task.FromResult($"{b.Bgr.ClearCompleted()} tamamlanan anahtar silindi."));

            case "2fa":
                return await ForEachAsync(args.FirstOrDefault(), b =>
                {
                    if (b.Authenticator is null) return Task.FromResult("2FA (.maFile) ekli değil.");
                    var code = SteamGuardTotp.GenerateCode(b.Authenticator.SharedSecret);
                    return Task.FromResult(code is null ? "Geçersiz shared_secret." : $"{code} ({SteamGuardTotp.SecondsRemainingInWindow()} sn)");
                });

            case "2faok":
                return await ForEachAsync(args.FirstOrDefault(), async b =>
                {
                    if (b.Authenticator is null) return "2FA (.maFile) ekli değil.";
                    if (b.Authenticator.IdentitySecret.Length == 0) return "identity_secret ekli değil, onaylar kabul edilemez.";
                    return b.Session.IsLoggedOn ? $"{await b.ConfirmAllPendingAsync(ct)} onay kabul edildi." : NotConnected;
                });

            case "balance":
                return await ForEachAsync(args.FirstOrDefault(), b => Task.FromResult(b.Session.Wallet.HasWallet ? b.Session.Wallet.Formatted : "Cüzdan yok / yüklenmedi."));

            case "points":
                return await ForEachAsync(args.FirstOrDefault(), b => Task.FromResult(b.SteamPoints.HasValue ? $"{b.SteamPoints.Value:N0} Steam Puanı" : "Puan alınamadı."));

            case "owns":
            {
                var (targets, rest) = SplitTargets(args);
                var ids = ParseUints(rest);
                if (ids.Count == 0) return new CommandResult(false, "Kullanım: !owns [bot] <appId>");
                return await ForEachListAsync(targets, b =>
                {
                    if (b.Idler.OwnedGames.Count == 0)
                        return Task.FromResult(b.Session.IsLoggedOn ? "Kütüphane henüz yüklenmedi." : NotConnected);
                    var owned = new HashSet<uint>(b.Idler.OwnedGames.Select(g => g.AppId));
                    return Task.FromResult(string.Join(", ", ids.Select(id => $"{id}: {(owned.Contains(id) ? "VAR" : "YOK")}")));
                });
            }

            case "bl":
                return await ForEachAsync(args.FirstOrDefault(), b =>
                {
                    var ids = b.SettingsStore.ExcludedCardIds.OrderBy(x => x).ToArray();
                    return Task.FromResult(ids.Length == 0 ? "Kara liste boş." : $"Kara liste: {string.Join(", ", ids)}");
                });

            case "bladd":
            {
                var (targets, rest) = SplitTargets(args);
                var ids = ParseUints(rest);
                if (ids.Count == 0) return new CommandResult(false, "Kullanım: !bladd [bot] <appId...>");
                return await ForEachListAsync(targets, b =>
                {
                    var cur = b.SettingsStore.ExcludedCardIds.ToHashSet();
                    var added = ids.Where(cur.Add).ToArray();
                    if (added.Length > 0) b.SettingsStore.SetExcludedCardIds(cur);
                    return Task.FromResult(DescribeChange(ids, added, "Eklendi", "Zaten listede"));
                });
            }

            case "blrm":
            {
                var (targets, rest) = SplitTargets(args);
                var ids = ParseUints(rest);
                if (ids.Count == 0) return new CommandResult(false, "Kullanım: !blrm [bot] <appId...>");
                return await ForEachListAsync(targets, b =>
                {
                    var cur = b.SettingsStore.ExcludedCardIds.ToHashSet();
                    var removed = ids.Where(cur.Remove).ToArray();
                    if (removed.Length > 0) b.SettingsStore.SetExcludedCardIds(cur);
                    return Task.FromResult(DescribeChange(ids, removed, "Kaldırıldı", "Listede yok"));
                });
            }

            case "iq":
                return await ForEachAsync(args.FirstOrDefault(), b =>
                {
                    var ids = b.SettingsStore.PriorityQueueIds.ToArray();
                    return Task.FromResult(ids.Length == 0 ? "Öncelik kuyruğu boş." : $"Öncelik kuyruğu: {string.Join(", ", ids)}");
                });

            case "iqadd":
            {
                var (targets, rest) = SplitTargets(args);
                var ids = ParseUints(rest);
                if (ids.Count == 0) return new CommandResult(false, "Kullanım: !iqadd [bot] <appId...>");
                return await ForEachListAsync(targets, b =>
                {
                    var cur = b.SettingsStore.PriorityQueueIds.ToList();
                    var added = ids.Where(id => !cur.Contains(id)).ToArray();
                    if (added.Length > 0) b.SettingsStore.SetPriorityQueueIds(cur.Concat(added));
                    return Task.FromResult(DescribeChange(ids, added, "Öncelik eklendi", "Zaten kuyrukta"));
                });
            }

            case "iqrm":
            {
                var (targets, rest) = SplitTargets(args);
                var ids = ParseUints(rest);
                if (ids.Count == 0) return new CommandResult(false, "Kullanım: !iqrm [bot] <appId...>");
                return await ForEachListAsync(targets, b =>
                {
                    var cur = b.SettingsStore.PriorityQueueIds.ToList();
                    var removed = ids.Where(cur.Contains).ToArray();
                    if (removed.Length > 0) b.SettingsStore.SetPriorityQueueIds(cur.Except(removed));
                    return Task.FromResult(DescribeChange(ids, removed, "Öncelik kaldırıldı", "Kuyrukta yok"));
                });
            }

            case "nick":
            {
                var (targets, rest) = SplitTargets(args);
                var name = string.Join(" ", rest).Trim();
                if (string.IsNullOrEmpty(name)) return new CommandResult(false, "Kullanım: !nick [bot] <yeni ad>");
                return await ForEachListAsync(targets, b => { b.Session.SetPersonaName(name); return Task.FromResult($"Profil adı güncellendi: {name}"); });
            }

            case "unpack":
                return await ForEachAsync(args.FirstOrDefault(), async b =>
                    b.Session.IsLoggedOn ? $"{await b.UnpackAllBoostersAsync(ct)} hızlandırma paketi açıldı." : NotConnected);

            case "explore":
            {
                var (targets, rest) = SplitTargets(args);
                var count = rest.Length > 0 && int.TryParse(rest[0], out var c) ? c : 1;
                return await ForEachListAsync(targets, async b =>
                {
                    if (b.Session.CurrentSteamId64 is not { } sid) return "Bağlı değil.";
                    var tok = await b.Session.GetWebAccessTokenAsync(false, ct);
                    if (string.IsNullOrEmpty(tok)) return "Token yok.";
                    var (cleared, err) = await b.WebClient.ExploreDiscoveryQueueAsync(sid, tok, count, ct);
                    return err ?? $"Keşif kuyruğu tamamlandı ({cleared} oyun).";
                });
            }

            case "trades":
                return await ForEachAsync(args.FirstOrDefault(), async b =>
                {
                    if (!b.Session.IsLoggedOn) return NotConnected;
                    if (b.SettingsStore.Current is { AutoAcceptDonations: false, AutoAcceptFairMatches: false })
                        return "Otomatik takas kabulü kapalı (Eşleştirme Kuralları).";
                    return $"{await b.ProcessIncomingOffersAutoAsync(ct)} gelen takas otomatik kabul edildi.";
                });

            case "inventory":
                return await ForEachAsync(args.FirstOrDefault(), async b =>
                {
                    var (items, err) = await b.RefreshInventoryAsync(ct);
                    if (err is not null) return err;
                    var summary = TradeMatcherEngine.SummarizeInventory(items);
                    return $"{items.Count} öğe, {summary.Sum(s => s.TradableDuplicateCount)} takas edilebilir çift kart.";
                });

            case "match":
            {
                var matcher = matcherProvider();
                if (matcher is null) return new CommandResult(false, "Eşleştirici hazır değil.");
                var bot = botManager.ResolveTargets(args.FirstOrDefault()).FirstOrDefault() ?? botManager.ActiveBot;
                var (_, summary) = await matcher.ScanMatchesAsync(bot, refreshInventories: false, ct: ct);
                return new CommandResult(true, $"<{bot.Name}> {summary}");
            }

            case "matchrun":
            {
                var matcher = matcherProvider();
                if (matcher is null) return new CommandResult(false, "Eşleştirici hazır değil.");
                var bot = botManager.ResolveTargets(args.FirstOrDefault()).FirstOrDefault() ?? botManager.ActiveBot;
                var (plans, summary) = await matcher.ScanMatchesAsync(bot, refreshInventories: true, ct: ct);
                if (plans.Count == 0) return new CommandResult(true, $"<{bot.Name}> {summary}");
                var sent = 0;
                foreach (var p in plans.Take(5))
                {
                    var (ok, _) = await matcher.ExecutePlanAsync(bot, p, ct);
                    if (ok) sent++;
                    await Task.Delay(1500, ct);
                }
                return new CommandResult(true, $"<{bot.Name}> {summary} — {sent}/{Math.Min(5, plans.Count)} teklif gönderildi.");
            }

            case "plugins":
            {
                var host = pluginHostProvider();
                if (host is null) return new CommandResult(false, "Eklenti motoru kapalı.");
                var list = host.ListPlugins();
                if (list.Count == 0) return new CommandResult(true, $"Yüklü eklenti yok ({host.PluginsDirectory}).");
                return new CommandResult(true, string.Join("\n", list.Select(p =>
                    $"[{(p.IsLoaded ? "AKTİF" : p.IsEnabled ? "HATA" : "PASİF")}] {p.Name} v{p.Version} ({p.Id}) — {string.Join(", ", p.Capabilities)}{(p.Error is null ? "" : $" | {p.Error}")}")));
            }

            case "plugin":
            {
                var host = pluginHostProvider();
                if (host is null) return new CommandResult(false, "Eklenti motoru kapalı.");
                if (args.Length == 0) return new CommandResult(false, "Kullanım: !plugin reload | enable <id> | disable <id>");
                var sub = args[0].ToLowerInvariant();
                if (sub == "reload")
                {
                    await host.ReloadAllAsync(ct);
                    return new CommandResult(true, $"Eklentiler yeniden yüklendi ({host.ListPlugins().Count(p => p.IsLoaded)} aktif).");
                }
                if (sub is "enable" or "disable" && args.Length >= 2)
                {
                    var ok = await host.SetEnabledAsync(args[1], sub == "enable", ct);
                    return new CommandResult(ok, ok ? $"{args[1]} {(sub == "enable" ? "etkinleştirildi" : "devre dışı bırakıldı")}." : "Eklenti bulunamadı.");
                }
                return new CommandResult(false, "Kullanım: !plugin reload | enable <id> | disable <id>");
            }

            case "check":
            case "denetim":
            {
                if (selfCheckProvider?.Invoke() is not { } check) return new CommandResult(false, "Hata denetimi burada kullanılamıyor.");
                var repair = args.Length == 1 && args[0].ToLowerInvariant() is "onar" or "repair";
                if (args.Length > 0 && !repair) return new CommandResult(false, "Kullanım: !check [onar]");
                var report = repair ? await check.RepairAsync(ct) : await check.RunAsync(ct);
                return new CommandResult(!report.HasErrors, report.Describe());
            }

            case "exit":
                onExitRequested?.Invoke();
                return new CommandResult(true, "Kapatma isteği gönderildi.");
        }

        // Delegate unknown commands to loaded C# plugins!
        var pHost = pluginHostProvider();
        if (pHost is not null)
        {
            var handled = await pHost.TryHandleCommandAsync(new PluginCommandRequest(cmd, args, raw, botManager.ActiveBotId), ct);
            if (handled is not null) return new CommandResult(handled.Success, handled.Message);
        }

        return new CommandResult(false, $"Bilinmeyen komut: !{cmd} (liste için !help).");
    }

    private static bool IsConfirmation(string word) => word.ToLowerInvariant() is "onayla" or "confirm";

    /// <summary>Starts a QR login and waits for the code, so a bot can be signed in from the console, Telegram or the web page.</summary>
    private async Task<CommandResult> StartQrLoginAsync(string? spec, CancellationToken ct)
    {
        if (botManager.ResolveTargets(spec) is not [var bot]) return new CommandResult(false, "Kullanım: !qr <bot>");
        if (bot.Session.IsLoggedOn) return new CommandResult(false, $"<{bot.Name}> Zaten bağlı. Başka hesapla girmek için önce !stop {bot.Name}");
        bot.Session.LoginWithQr(true);
        var deadline = Environment.TickCount64 + 20_000;
        while (Environment.TickCount64 < deadline)
        {
            var auth = bot.Session.AuthState;
            if (auth.Stage == AuthStage.Error) return new CommandResult(false, $"<{bot.Name}> {auth.Message}");
            if (auth is { Stage: AuthStage.AwaitingQrScan, QrChallengeUrl: { Length: > 0 } url })
                return new CommandResult(true, $"<{bot.Name}> Steam mobil uygulamasıyla okutun: {url}");
            await Task.Delay(100, ct).ConfigureAwait(false);
        }
        return new CommandResult(false, $"<{bot.Name}> QR kod alınamadı, Steam'e bağlanılamıyor.");
    }

    private const string NotConnected = "Steam bağlı değil.";
    private const string NoSavedSession = "Kayıtlı oturum yok, önce giriş yapın.";
    private const long MaxPauseSeconds = 30 * 24 * 60 * 60;

    private static string DescribeChange(IReadOnlyList<uint> requested, IReadOnlyList<uint> changed, string done, string unchanged)
    {
        var rest = requested.Except(changed).ToArray();
        var parts = new List<string>();
        if (changed.Count > 0) parts.Add($"{done}: {string.Join(", ", changed)}");
        if (rest.Length > 0) parts.Add($"{unchanged}: {string.Join(", ", rest)}");
        return string.Join(" • ", parts);
    }

    private static CommandResult FormatStatus(IReadOnlyList<BotInstance> targets) =>
        targets.Count == 0 ? new CommandResult(false, "Eşleşen bot bulunamadı.") : new CommandResult(true, DescribeStatus(targets));

    /// <summary>One line per bot, in Turkish.</summary>
    private static string DescribeConnection(BotSummary s) => s switch
    {
        { IsLoggedIn: true } => "Bağlı",
        { ConnectionState: ConnectionState.Disconnected } => "Çevrimdışı",
        { ConnectionState: ConnectionState.Reconnecting } => "Yeniden bağlanıyor",
        _ => "Bağlanıyor",
    };

    private static string? Waiting(BotInstance b) =>
        b.ToSummary(false).WaitsUntil is { Length: > 0 } from ? $"Saat aralığı dışında, saat kasma {from} olunca başlar." : null;

    public static string DescribeStatus(IReadOnlyList<BotInstance> targets, bool withWallet = true)
    {
        var lines = targets.Select(b =>
        {
            var s = b.ToSummary(false);
            string state;
            if (!s.IsLoggedIn) state = DescribeConnection(s);
            else if (s.Mode == IdlingMode.None) state = $"Boşta • {s.CardsRemaining} kart ({s.GamesWithCards} oyun)";
            else if (s.WaitsUntil.Length > 0) state = $"Saat {s.WaitsUntil} olunca başlar";
            else if (s.IsPaused) state = $"Duraklatıldı ({Formatters.FormatDurationSeconds(s.ElapsedSeconds)})";
            else state = $"Oynuyor: {string.Join(", ", s.ActiveGameNames.Take(3))} ({Formatters.FormatDurationSeconds(s.ElapsedSeconds)})";
            var wallet = !withWallet || string.IsNullOrEmpty(s.WalletFormatted) ? "" : $" | {s.WalletFormatted}";
            return $"<{s.Name}> {state}{wallet}";
        });
        return string.Join("\n", lines);
    }

    private Task<CommandResult> ForEachAsync(string? spec, Func<BotInstance, Task<string>> fn) =>
        ForEachListAsync(botManager.ResolveTargets(spec), fn);

    private static async Task<CommandResult> ForEachListAsync(IReadOnlyList<BotInstance> targets, Func<BotInstance, Task<string>> fn)
    {
        if (targets.Count == 0) return new CommandResult(false, "Eşleşen bot bulunamadı.");
        var lines = new List<string>(targets.Count);
        foreach (var b in targets)
            lines.Add($"<{b.Name}> {await fn(b).ConfigureAwait(false)}");
        return new CommandResult(true, string.Join("\n", lines));
    }

    private (IReadOnlyList<BotInstance> Targets, string[] Remaining) SplitTargets(string[] args)
    {
        if (args.Length == 0) return (new[] { botManager.ActiveBot }, Array.Empty<string>());
        return botManager.IsTargetSpec(args[0]) ? (botManager.ResolveTargets(args[0]), args[1..]) : (new[] { botManager.ActiveBot }, args);
    }

    private static List<uint> ParseUints(IEnumerable<string> tokens)
    {
        var list = new List<uint>();
        foreach (var t in tokens)
            foreach (var s in t.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                if (uint.TryParse(s, out var u) && u > 0) list.Add(u);
        return list.Distinct().ToList();
    }

    private static List<string> Tokenize(string input)
    {
        var list = new List<string>();
        var cur = new StringBuilder();
        var inQuote = false;
        foreach (var ch in input)
        {
            if (ch == '"') { inQuote = !inQuote; continue; }
            if (char.IsWhiteSpace(ch) && !inQuote)
            {
                if (cur.Length > 0) { list.Add(cur.ToString()); cur.Clear(); }
            }
            else cur.Append(ch);
        }
        if (cur.Length > 0) list.Add(cur.ToString());
        return list;
    }

    private const string BaseHelp =
        "[bot] yerine bot adı, virgüllü liste (ana,yedek) veya hepsi için ASF yazılabilir; boşsa seçili bot kullanılır.\n" +
        "Hesaplar: !bots, !select <bot>, !addbot <ad>, !qr <bot>, !removebot <bot> onayla, !purge [onayla]\n" +
        "Temel komutlar: !status [bot], !sa, !start, !stop, !restart, !farm, !boost, !pause [sn], !resume, !play <ids|\"başlık\">, !reset, " +
        "!addlicense <ids>, !redeem <keys>, !bgr, !bgradd <keys>, !bgrstart, !bgrstop, !bgrclear, !owns <id>, " +
        "!2fa, !2faok, !balance, !points, !bl, !bladd <ids>, !blrm <ids>, !iq, !iqadd <ids>, !iqrm <ids>, " +
        "!nick <ad>, !unpack, !explore [n], !trades, !inventory, !match, !matchrun, !plugins, !plugin reload|enable|disable <id>, !check [onar], !version, !exit";
}
