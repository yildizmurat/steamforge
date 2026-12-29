using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using SteamForge.Core.Models;
using SteamForge.Core.Security;
using SteamForge.Core.Steam;

namespace SteamForge.Core.Ipc;

/// <summary>
/// The part of ArchiSteamFarm's `/Api` that tools for it use, with the same paths, field names and
/// `Success` / `Message` / `Result` wrapper. Values SteamForge does not have are left out or neutral.
/// </summary>
public sealed class AsfApi(BotManager bots, CommandProcessor commands)
{
    private static readonly JsonSerializerOptions Json = new();
    private static readonly DateTime ProcessStart = Process.GetCurrentProcess().StartTime.ToUniversalTime();

    /// <summary>Null when the path is not one of ours.</summary>
    public async Task<(int Code, string Json)?> HandleAsync(string method, string path, string body, CancellationToken ct)
    {
        var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries).Select(Uri.UnescapeDataString).ToArray();
        if (parts.Length < 2 || !Is(parts[0], "Api")) return null;
        if (parts.Length == 2 && Is(parts[1], "Command") && method == "POST") return await CommandAsync(body, ct).ConfigureAwait(false);
        if (parts.Length == 3 && Is(parts[1], "ASF") && Is(parts[2], "Exit") && method == "POST")
            return Reply(await commands.ExecuteAsync("!exit", ct).ConfigureAwait(false));
        if (parts.Length < 3 || !Is(parts[1], "Bot")) return null;

        var targets = bots.ResolveTargets(parts[2]);
        if (targets.Count == 0) return Fail($"Couldn't find any bot named {parts[2]}!");
        var spec = string.Join(',', targets.Select(b => b.Name));
        try
        {
            return (method, parts.Length > 3 ? string.Join('/', parts[3..]).ToLowerInvariant() : "") switch
            {
                ("GET", "") => Ok(PerBot(targets, Describe)),
                ("DELETE", "") => await DeleteAsync(targets, ct).ConfigureAwait(false),
                ("POST", "start") => await RunAsync($"!start {spec}").ConfigureAwait(false),
                ("POST", "stop") => await RunAsync($"!stop {spec}").ConfigureAwait(false),
                ("POST", "resume") => await RunAsync($"!resume {spec}").ConfigureAwait(false),
                ("POST", "pause") => await RunAsync($"!pause {spec} {ReadObject(body)?["ResumeInSeconds"]?.GetValue<int>() ?? 0}").ConfigureAwait(false),
                ("POST", "redeem") => await RedeemAsync(targets, body, ct).ConfigureAwait(false),
                ("GET", "gamestoredeeminbackground") => Ok(PerBot(targets, BackgroundKeys)),
                ("POST", "gamestoredeeminbackground") => AddBackgroundKeys(targets, body),
                ("GET", "twofactorauthentication/token") => Ok(PerBot(targets, Token)),
                ("GET", "twofactorauthentication/confirmations") => Ok(await PerBotAsync(targets, b => ConfirmationsAsync(b, null, ct)).ConfigureAwait(false)),
                ("POST", "twofactorauthentication/confirmations") => await AnswerConfirmationsAsync(targets, body, ct).ConfigureAwait(false),
                _ => null,
            };
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException or ArgumentException)
        {
            return Fail("Request body is invalid!");
        }

        async Task<(int, string)?> RunAsync(string command) => Reply(await commands.ExecuteAsync(command, ct).ConfigureAwait(false));
    }

    /// <summary>`GET /Api/ASF`: ASF's fields next to the ones of our own status reply.</summary>
    public string WithAsfInfo(JsonObject status)
    {
        status["Success"] = true;
        status["Message"] = "OK";
        status["Result"] = new JsonObject
        {
            ["BuildVariant"] = AppInfo.Name,
            ["CanUpdate"] = false,
            ["GlobalConfig"] = new JsonObject { ["CommandPrefix"] = "!", ["IPC"] = true, ["Headless"] = true, ["s_SteamOwnerID"] = "0" },
            ["MemoryUsage"] = GC.GetTotalMemory(false) / 1024,
            ["ProcessStartTime"] = ProcessStart,
            ["Service"] = false,
            ["Version"] = AppInfo.ParsedVersion.ToString(),
        };
        return status.ToJsonString();
    }

    private async Task<(int, string)?> CommandAsync(string body, CancellationToken ct)
    {
        string? command;
        try { command = Text(ReadObject(body), "Command"); }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentException)
        {
            return Fail("Geçersiz JSON. Gövde {\"Command\":\"!status\"} biçiminde olmalı.");
        }
        if (string.IsNullOrWhiteSpace(command)) return Fail("Komut boş.");
        var result = await commands.ExecuteAsync(command, ct).ConfigureAwait(false);
        return (200, JsonSerializer.Serialize(new { result.Success, result.Message, Result = result.Message }, Json));
    }

    private async Task<(int, string)?> DeleteAsync(IReadOnlyList<BotInstance> targets, CancellationToken ct)
    {
        if (targets.Any(b => b.Id == BotInstance.DefaultBotId)) return Fail("Ana bot silinemez.");
        foreach (var bot in targets) await bots.RemoveBotAsync(bot.Id, ct).ConfigureAwait(false);
        return Wrap(true, "OK", null);
    }

    private async Task<(int, string)?> RedeemAsync(IReadOnlyList<BotInstance> targets, string body, CancellationToken ct)
    {
        var keys = (ReadObject(body)?["KeysToRedeem"] as JsonArray)?.Select(k => k?.GetValue<string>()?.Trim() ?? "").Where(k => k.Length > 0).Distinct().ToArray() ?? [];
        if (keys.Length == 0) return Fail("KeysToRedeem is empty!");
        var result = new JsonObject();
        var allTried = true;
        foreach (var bot in targets)
        {
            var perKey = new JsonObject();
            foreach (var key in keys)
            {
                if (!bot.Session.IsLoggedOn) { perKey[key] = null; allTried = false; continue; }
                var r = await bot.Session.RedeemCdKeyAsync(key, ct).ConfigureAwait(false);
                perKey[key] = new JsonObject { ["Result"] = r.Success ? 1 : 2, ["Detail"] = r.Detail };
            }
            result[bot.Name] = perKey;
        }
        return Wrap(allTried, allTried ? "OK" : "Steam bağlı değil.", result);
    }

    private static (int, string)? AddBackgroundKeys(IReadOnlyList<BotInstance> targets, string body)
    {
        if (ReadObject(body)?["GamesToRedeemInBackground"] is not JsonObject { Count: > 0 } wanted) return Fail("GamesToRedeemInBackground is empty!");
        // One line per key, so a line break or a tab in a name must not start another entry.
        var lines = string.Join('\n', wanted.Select(p => $"{Flat(p.Value?.GetValue<string>())}\t{Flat(p.Key)}"));
        foreach (var bot in targets) bot.Bgr.AddKeysFromText(lines);
        return Ok(PerBot(targets, _ => wanted.DeepClone()));

        static string Flat(string? text) => string.Join(' ', (text ?? "").Split(['\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries));
    }

    private static JsonNode BackgroundKeys(BotInstance bot)
    {
        JsonObject Pick(Func<BgrKeyEntry, bool> filter)
        {
            var picked = new JsonObject();
            foreach (var e in bot.Bgr.Snapshot().Where(filter)) picked[e.Key] = e.Note;
            return picked;
        }
        return new JsonObject
        {
            ["UnusedKeys"] = Pick(e => e.Status is not (BgrKeyStatus.Unused or BgrKeyStatus.Used)),
            ["UsedKeys"] = Pick(e => e.Status == BgrKeyStatus.Used),
        };
    }

    private static JsonNode Token(BotInstance bot)
    {
        var code = bot.Authenticator is { } auth ? SteamGuardTotp.GenerateCode(auth.SharedSecret) : null;
        return code is null ? Inner(false, "2FA (.maFile) ekli değil.", null) : Inner(true, "OK", code);
    }

    private static async Task<JsonNode> ConfirmationsAsync(BotInstance bot, Func<MobileConfirmation, bool?>? answer, CancellationToken ct)
    {
        var (list, error) = await bot.HandleConfirmationsAsync(answer, ct).ConfigureAwait(false);
        if (error is not null) return Inner(false, error, null);
        var items = list.Select(c => (JsonNode)new JsonObject
        {
            ["type"] = c.Type, ["type_name"] = c.TypeName, ["creator_id"] = c.CreatorId, ["id"] = c.Id,
        }).ToArray();
        return Inner(true, "OK", new JsonArray(items));
    }

    private static async Task<(int, string)?> AnswerConfirmationsAsync(IReadOnlyList<BotInstance> targets, string body, CancellationToken ct)
    {
        var request = ReadObject(body);
        if (request?["Accept"] is not { } accept) return Fail("Accept is invalid!");
        var allow = accept.GetValue<bool>();
        var type = request["AcceptedType"]?.GetValue<int>();
        var ids = ((request["AcceptedCreatorIDs"] ?? request["s_AcceptedCreatorIDs"]) as JsonArray)?.Select(i => i?.ToString() ?? "").ToHashSet(StringComparer.Ordinal) ?? [];
        return Ok(await PerBotAsync(targets, b => ConfirmationsAsync(b,
            c => (type is null || c.Type == type) && (ids.Count == 0 || ids.Contains(c.CreatorId)) ? allow : null, ct)).ConfigureAwait(false));
    }

    private static JsonNode Describe(BotInstance bot)
    {
        var status = bot.Idler.Status;
        var badges = bot.Idler.Badges.Where(b => !b.IsFoil && b.CardsRemaining > 0).ToArray();
        var farming = status is { Mode: IdlingMode.CardFarm, IsPaused: false };
        var playing = status.Games.Select(g => g.AppId).ToHashSet();
        var steamId = bot.Session.CurrentSteamId64 ?? 0;
        var wallet = bot.Session.Wallet;
        JsonArray Games(IEnumerable<BadgeInfo> source) => new(source.Select(b => (JsonNode)new JsonObject
        {
            ["AppID"] = b.AppId, ["GameName"] = b.Name, ["CardsRemaining"] = b.CardsRemaining, ["HoursPlayed"] = b.PlaytimeHours,
        }).ToArray());
        return new JsonObject
        {
            ["BotName"] = bot.Name,
            ["CardsFarmer"] = new JsonObject
            {
                ["CurrentGamesFarming"] = Games(farming ? badges.Where(b => playing.Contains(b.AppId)) : []),
                ["GamesToFarm"] = Games(badges),
                ["TimeRemaining"] = TimeSpan.FromMinutes(badges.Sum(b => b.CardsRemaining) * 30).ToString("c", CultureInfo.InvariantCulture),
                ["NowFarming"] = farming,
                ["Paused"] = status.IsPaused,
            },
            ["GamesToRedeemInBackgroundCount"] = bot.Bgr.UnusedCount,
            ["HasMobileAuthenticator"] = bot.Authenticator is not null,
            ["IsConnectedAndLoggedOn"] = bot.Session.IsLoggedOn,
            ["IsPlayingPossible"] = bot.Session.IsLoggedOn && !bot.Session.IsPlayingOnOtherClient,
            ["s_SteamID"] = steamId.ToString(CultureInfo.InvariantCulture),
            ["SteamID"] = steamId,
            ["AccountFlags"] = 0,
            ["BotConfig"] = new JsonObject { ["Enabled"] = true, ["Paused"] = !bot.SettingsStore.Current.AutoFarmOnLogin },
            ["KeepRunning"] = bot.Session.ConnectionState != ConnectionState.Disconnected,
            ["Nickname"] = bot.Session.AuthState.PersonaName is { Length: > 0 } persona ? persona : bot.Session.AuthState.AccountName,
            ["QrChallengeURL"] = bot.Session.AuthState.QrChallengeUrl,
            ["RequiredInput"] = 0,
            ["WalletBalance"] = wallet.BalanceCents,
            ["WalletBalanceDelayed"] = wallet.DelayedCents,
            ["WalletCurrency"] = wallet.HasWallet && Enum.TryParse<SteamKit2.ECurrencyCode>(wallet.CurrencyCode, out var currency) ? (int)currency : 0,
        };
    }

    private static bool Is(string part, string name) => part.Equals(name, StringComparison.OrdinalIgnoreCase);

    private static JsonObject? ReadObject(string body) =>
        string.IsNullOrWhiteSpace(body) ? null : JsonNode.Parse(body, new JsonNodeOptions { PropertyNameCaseInsensitive = true }) as JsonObject;

    private static string? Text(JsonObject? json, string name) => json?[name]?.GetValue<string>();

    private static JsonObject PerBot(IEnumerable<BotInstance> targets, Func<BotInstance, JsonNode> describe)
    {
        var result = new JsonObject();
        foreach (var bot in targets) result[bot.Name] = describe(bot);
        return result;
    }

    private static async Task<JsonObject> PerBotAsync(IEnumerable<BotInstance> targets, Func<BotInstance, Task<JsonNode>> describe)
    {
        var result = new JsonObject();
        foreach (var bot in targets) result[bot.Name] = await describe(bot).ConfigureAwait(false);
        return result;
    }

    private static JsonObject Inner(bool success, string message, JsonNode? result) => new() { ["Success"] = success, ["Message"] = Localization.L.T(message), ["Result"] = result };
    private static (int, string)? Wrap(bool success, string message, JsonNode? result) => (200, Inner(success, message, result).ToJsonString());
    private static (int, string)? Ok(JsonNode result) => Wrap(true, "OK", result);
    private static (int, string)? Reply(CommandResult result) => Wrap(result.Success, result.Message, null);
    private static (int, string)? Fail(string message) => (400, Inner(false, message, null).ToJsonString());
}
