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
    Action? onExitRequested = null)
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

    public async Task<CommandResult> ExecuteAsync(string rawInput, CancellationToken ct = default)
    {
        var trimmed = (rawInput ?? "").Trim('\uFEFF', ' ', '\t', '\r', '\n');
        if (string.IsNullOrEmpty(trimmed)) return new CommandResult(false, "Boş komut.");
        var normalized = trimmed.StartsWith('!') ? trimmed[1..].Trim() : trimmed;
        var parts = Tokenize(normalized);
        if (parts.Count == 0) return new CommandResult(false, "Boş komut.");

        var cmd = parts[0].ToLowerInvariant();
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

        var entry = new CommandHistoryEntry(
            ++_seq,
            trimmed.StartsWith('!') ? trimmed : "!" + trimmed,
            result.Message,
            !result.Success,
            DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        lock (_gate)
        {
            _history.Add(entry);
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
                    return $"{mark} {s.Name} ({(string.IsNullOrEmpty(s.AccountName) ? "giriş yok" : s.AccountName)}) — {s.ConnectionState}";
                });
                return new CommandResult(true, string.Join("\n", lines));
            }

            case "status":
                return FormatStatus(botManager.ResolveTargets(args.FirstOrDefault()));

            case "sa":
            case "statusall":
                return FormatStatus(botManager.AllBots);

            case "start":
                return await ForEachAsync(args.FirstOrDefault(), b => { b.Session.ReconnectNow(); return Task.FromResult("Bağlantı başlatıldı."); });

            case "stop":
                return await ForEachAsync(args.FirstOrDefault(), async b =>
                {
                    await b.Idler.StopIdlingAsync("Komutla durduruldu.", ct);
                    await b.Session.LogoutAsync(false, ct);
                    return "Durduruldu.";
                });

            case "restart":
                return await ForEachAsync(args.FirstOrDefault(), b => { b.Session.ReconnectNow(); return Task.FromResult("Yeniden bağlanılıyor."); });

            case "farm":
                return await ForEachAsync(args.FirstOrDefault(), async b =>
                    await b.Idler.StartCardFarmingAsync(ct) ? "Kart düşürme başlatıldı." : "Başlatılamadı (bağlantı veya kart hakkı yok).");

            case "pause":
            case "pause~":
            {
                var (targets, rest) = SplitTargets(args);
                long secs = rest.Length > 0 && long.TryParse(rest[0], out var sv) ? sv : 0;
                return await ForEachListAsync(targets, async b =>
                {
                    await b.Idler.PauseIdlingAsync(secs > 0 ? $"Komutla duraklatıldı ({secs} sn)" : "Komutla duraklatıldı", secs, ct);
                    return secs > 0 ? $"Duraklatıldı ({secs} sn)." : "Duraklatıldı.";
                });
            }

            case "resume":
                return await ForEachAsync(args.FirstOrDefault(), async b => { await b.Idler.ResumeIdlingAsync(ct); return "Devam ettirildi."; });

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
                    await b.Idler.StartHourBoostingAsync(ids, string.IsNullOrEmpty(custom) ? null : custom, ct)
                        ? $"Çalıştırılıyor: {ids.Count} oyun{(string.IsNullOrEmpty(custom) ? "" : $" • {custom}")}."
                        : "Başlatılamadı.");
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
                return await ForEachAsync(args.FirstOrDefault(), async b => $"{await b.ConfirmAllPendingAsync(ct)} onay kabul edildi.");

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
                    foreach (var id in ids) cur.Add(id);
                    b.SettingsStore.SetExcludedCardIds(cur);
                    return Task.FromResult($"Eklendi: {string.Join(", ", ids)}");
                });
            }

            case "blrm":
            {
                var (targets, rest) = SplitTargets(args);
                var ids = ParseUints(rest);
                return await ForEachListAsync(targets, b =>
                {
                    var cur = b.SettingsStore.ExcludedCardIds.ToHashSet();
                    foreach (var id in ids) cur.Remove(id);
                    b.SettingsStore.SetExcludedCardIds(cur);
                    return Task.FromResult($"Kaldırıldı: {string.Join(", ", ids)}");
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
                    foreach (var id in ids) if (!cur.Contains(id)) cur.Add(id);
                    b.SettingsStore.SetPriorityQueueIds(cur);
                    return Task.FromResult($"Öncelik eklendi: {string.Join(", ", ids)}");
                });
            }

            case "iqrm":
            {
                var (targets, rest) = SplitTargets(args);
                var ids = ParseUints(rest);
                return await ForEachListAsync(targets, b =>
                {
                    var cur = b.SettingsStore.PriorityQueueIds.Where(i => !ids.Contains(i)).ToList();
                    b.SettingsStore.SetPriorityQueueIds(cur);
                    return Task.FromResult($"Öncelik kaldırıldı: {string.Join(", ", ids)}");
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
                return await ForEachAsync(args.FirstOrDefault(), async b => $"{await b.UnpackAllBoostersAsync(ct)} hızlandırma paketi açıldı.");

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
                return await ForEachAsync(args.FirstOrDefault(), async b => $"{await b.ProcessIncomingOffersAutoAsync(ct)} gelen takas otomatik kabul edildi.");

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

    private static CommandResult FormatStatus(IReadOnlyList<BotInstance> targets)
    {
        if (targets.Count == 0) return new CommandResult(false, "Eşleşen bot bulunamadı.");
        var lines = targets.Select(b =>
        {
            var s = b.ToSummary(false);
            string state;
            if (!s.IsLoggedIn) state = $"Çevrimdışı ({s.ConnectionState})";
            else if (s.Mode == IdlingMode.None) state = $"Boşta • {s.CardsRemaining} kart ({s.GamesWithCards} oyun)";
            else if (s.IsPaused) state = $"Duraklatıldı ({Formatters.FormatDurationSeconds(s.ElapsedSeconds)})";
            else state = $"Oynuyor: {string.Join(", ", s.ActiveGameNames.Take(3))} ({Formatters.FormatDurationSeconds(s.ElapsedSeconds)})";
            var wallet = string.IsNullOrEmpty(s.WalletFormatted) ? "" : $" | {s.WalletFormatted}";
            return $"<{s.Name}> {state}{wallet}";
        });
        return new CommandResult(true, string.Join("\n", lines));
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
        var first = args[0];
        var looksLikeBot = first.Equals("ASF", StringComparison.OrdinalIgnoreCase)
            || first == "*"
            || botManager.AllBots.Any(b => b.Name.Equals(first, StringComparison.OrdinalIgnoreCase) || b.Id.Equals(first, StringComparison.OrdinalIgnoreCase));
        return looksLikeBot ? (botManager.ResolveTargets(first), args[1..]) : (new[] { botManager.ActiveBot }, args);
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
        "Temel komutlar: !status [bot], !sa, !bots, !start, !stop, !restart, !farm, !pause [sn], !resume, !play <ids|\"başlık\">, !reset, " +
        "!addlicense <ids>, !redeem <keys>, !bgr, !bgradd <keys>, !bgrstart, !bgrstop, !bgrclear, !owns <id>, " +
        "!2fa, !2faok, !balance, !points, !bl, !bladd <ids>, !blrm <ids>, !iq, !iqadd <ids>, !iqrm <ids>, " +
        "!nick <ad>, !unpack, !explore [n], !trades, !inventory, !match, !matchrun, !plugins, !plugin reload|enable|disable <id>, !version, !exit";
}
