using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using SteamForge.Core.Localization;
using SteamForge.Core.Models;

namespace SteamForge.Core.Remote;

/// <summary>Who may use the bot: owners add and remove people by number, by @name or by choosing them in Telegram.</summary>
public sealed partial class TelegramBotService
{
    private const string AskUser = "user", AskAccount = "account";
    private static readonly TimeSpan QuestionFor = TimeSpan.FromMinutes(10), AwaitNameFor = TimeSpan.FromHours(24);

    /// <summary>What the bot has asked a person last, so that their next text is the answer to it.</summary>
    private readonly ConcurrentDictionary<long, (string Kind, DateTimeOffset Until)> _questions = new();
    private readonly ConcurrentDictionary<string, DateTimeOffset> _awaited = new(StringComparer.OrdinalIgnoreCase);

    private void Ask(Visitor who, string kind) => _questions[who.Id] = (kind, DateTimeOffset.UtcNow + QuestionFor);

    /// <summary>False when the bot is not waiting for an answer.</summary>
    private async Task<bool> TakeAnswerAsync(Visitor who, string text, CancellationToken ct)
    {
        if (!_questions.TryGetValue(who.Id, out var question) || question.Until < DateTimeOffset.UtcNow) return false;
        if (text == L.T("Vazgeç"))
        {
            _questions.TryRemove(who.Id, out _);
            await SendTextAsync(who.Token, who.Id, L.T("Vazgeçildi."), NoReplyKeyboard(), ct).ConfigureAwait(false);
            await ShowAsync(who, MainMenu(who), 0, ct).ConfigureAwait(false);
        }
        else if (question.Kind == AskUser && who.Role == TelegramRole.Owner) await FindPersonAsync(who, text, ct).ConfigureAwait(false);
        else if (question.Kind == AskAccount && who.Role >= TelegramRole.Full) await AddAccountAsync(who, text, ct).ConfigureAwait(false);
        else return false;
        return true;
    }

    /// <summary>Buttons: `u` list, `un` add, `ug:<id>` one person, `ua:` ask, `uy:` add, `uf:` change rights, `ur:` remove, `ui:` ignore.</summary>
    private async Task<bool> HandleUserButtonAsync(Visitor who, string data, JsonNode? callback, long messageId, CancellationToken ct)
    {
        if (data.Length == 0 || data[0] != 'u') return false;
        var parts = data.Split(':');
        var id = parts.Length == 2 && long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var given) ? given : 0;
        var guest = Settings.TelegramGuests?.FirstOrDefault(g => g.Id == id);
        var notice = "";
        var page = UsersPage();
        switch (parts[0])
        {
            case "un":
                await AnswerButtonAsync(who.Token, callback, "", alert: false, ct).ConfigureAwait(false);
                Ask(who, AskUser);
                await SendTextAsync(who.Token, who.Id, L.T("Eklenecek kişinin Telegram numarasını veya @adını yazın ya da alttaki düğmeyle Telegram'dan seçin."), PersonChooser(), ct).ConfigureAwait(false);
                return true;
            case "ug" when guest is not null: page = GuestPage(guest); break;
            case "ua" when id > 0 && !IsAllowed(id): page = AskToAdd(id); break;
            case "uy" when id > 0 && Settings.TelegramRoleOf(id) == TelegramRole.None:
                notice = AddGuest(who, id);
                page = Settings.TelegramGuests?.FirstOrDefault(g => g.Id == id) is { } added ? GuestPage(added) : UsersPage();
                break;
            case "uf" when guest is not null:
                ChangeGuests(all => all.Select(g => g.Id == id ? g with { Full = !g.Full } : g));
                Note(who, $"Yetki değişti: {id}");
                page = GuestPage(guest with { Full = !guest.Full });
                break;
            case "ur" when guest is not null:
                ChangeGuests(all => all.Where(g => g.Id != id));
                Note(who, $"Kullanıcı kaldırıldı: {id}");
                (notice, page) = ("Artık botu kullanamaz.", UsersPage());
                break;
            case "ui": Forget(id); page = UsersPage(); break;
        }
        await AnswerButtonAsync(who.Token, callback, notice, alert: false, ct).ConfigureAwait(false);
        await ShowAsync(who, page, messageId, ct).ConfigureAwait(false);
        return true;
    }

    private void ChangeGuests(Func<IReadOnlyList<TelegramGuest>, IEnumerable<TelegramGuest>> change)
    {
        bots.PrimarySettingsStore.Update(s => s with { TelegramGuests = change(s.TelegramGuests ?? []).ToArray() });
        Sync(); // The Mini App button and the list of strangers follow the rights.
    }

    private string AddGuest(Visitor who, long id)
    {
        if (Settings.TelegramGuests is { Count: >= 50 }) return "En fazla 50 kullanıcı eklenebilir.";
        var name = NameOf(id);
        ChangeGuests(all => all.Where(g => g.Id != id).Append(new TelegramGuest(id, name)));
        Forget(id);
        Note(who, $"Kullanıcı eklendi: {id}");
        // Telegram lets a bot write only to people who wrote to it first.
        _ = Task.Run(async () =>
        {
            try { await SendTextAsync(who.Token, id, L.T("Artık bu botu kullanabilirsiniz. Başlamak için /menu yazın."), null, CancellationToken.None).ConfigureAwait(false); }
            catch (Exception ex) when (ex is TelegramException or HttpRequestException or TimeoutException) { }
        });
        return "Eklendi. Bot ilk yazan olamaz, kişi bota /menu yazsın.";
    }

    private (string Text, JsonObject Keyboard) UsersPage()
    {
        var (owners, guests, strangers) = (Settings.TelegramAllowedUserIds ?? [], Settings.TelegramGuests ?? [], State.Strangers ?? []);
        var lines = new List<string> { L.T("Botu kullanabilenler") };
        lines.AddRange(owners.Select(id => $"👑 {id} — {L.T("sahip")}"));
        lines.AddRange(guests.Select(g => $"👤 {Describe(g.Name, g.Id)} — {L.T(RightsOf(g))}"));
        if (Controls?.OwnersAreFixed() == true) lines.Add("\n" + L.T("Sahipler kurulum dosyasından veya .env dosyasından gelir, yalnız orada değişir."));
        if (Settings.TelegramOwnersOnly && guests.Count > 0) lines.Add("\n" + L.T("Eklenen kullanıcılar şu an engelli (/guvenlik)."));
        if (strangers.Count > 0) lines.Add("\n" + L.T("Bota yazan izinsiz kişiler aşağıda ➕ ile gösterilir. Adları kendileri seçer, eklemeden önce numarayı doğrulayın."));

        var rows = new JsonArray();
        foreach (var g in guests) rows.Add(new JsonArray(Button("👤 " + Describe(g.Name, g.Id), $"ug:{g.Id}")));
        foreach (var s in strangers.TakeLast(8)) rows.Add(new JsonArray(Button("➕ " + Describe(s.Name, s.UserId), $"ua:{s.UserId}")));
        rows.Add(new JsonArray(Button(L.T("Kullanıcı ekle"), "un")));
        rows.Add(new JsonArray(Button(L.T("Yenile"), "u"), Button(L.T("Hesaplar"), "m")));
        return (string.Join('\n', lines), Keyboard(rows));
    }

    private static string RightsOf(TelegramGuest guest) => guest.Full ? "tam yetkili" : "sınırlı";

    private static (string Text, JsonObject Keyboard) GuestPage(TelegramGuest guest) => (
        string.Join('\n', $"{Describe(guest.Name, guest.Id)} — {L.T(RightsOf(guest))}", "",
            L.T("Sınırlı: hesapların durumunu görür, kart düşürme ve saat kasmayı yönetir."),
            L.T("Tam yetkili: bunların yanında Mini App'i açar, 2FA kodu alır, komut çalıştırır, Steam hesabı bağlar ve tüneli yönetir. Kullanıcı ekleyemez, güvenlik ayarlarını değiştiremez.")),
        Keyboard(new JsonArray(
            new JsonArray(Button(L.T(guest.Full ? "Yetkiyi sınırla" : "Tam yetki ver"), $"uf:{guest.Id}")),
            new JsonArray(Button(L.T("Kullanıcıyı kaldır"), $"ur:{guest.Id}")),
            new JsonArray(Button(L.T("Kullanıcılar"), "u")))));

    private (string Text, JsonObject Keyboard) AskToAdd(long id) => (
        string.Join('\n', L.T("Bu kişi botu kullanabilsin mi?"), Describe(NameOf(id), id), "", L.T("Sınırlı yetkiyle eklenir, sonra değiştirebilirsiniz.")),
        Keyboard(new JsonArray(new JsonArray(Button(L.T("Evet, ekle"), $"uy:{id}"), Button(L.T("Vazgeç"), "u")))));

    private readonly ConcurrentDictionary<long, string> _chosenNames = new();

    private string NameOf(long id) => State.Strangers?.FirstOrDefault(s => s.UserId == id)?.Name ?? _chosenNames.GetValueOrDefault(id) ?? "";
    private static string Describe(string name, long id) => name.Length == 0 ? id.ToString(CultureInfo.InvariantCulture) : $"{name} ({id})";

    // --- Finding a person ---

    /// <summary>
    /// Telegram does not tell a bot the number behind a @name. The name is therefore looked up among the people who wrote to
    /// the bot, and an unknown one is remembered: the owner is asked as soon as that person writes.
    /// </summary>
    private async Task FindPersonAsync(Visitor who, string text, CancellationToken ct)
    {
        Task Say(string message) => SendTextAsync(who.Token, who.Id, L.T(message), null, ct);
        var wanted = text.Trim();
        if (long.TryParse(wanted, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0)
        {
            await OfferPersonAsync(who, id, ct).ConfigureAwait(false);
            return;
        }
        var strangers = State.Strangers ?? [];
        var byUserName = wanted.TrimStart('@');
        var found = strangers.Where(s => s.UserName.Equals(byUserName, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (found.Length == 0 && !wanted.StartsWith('@') && wanted.Length > 1)
            found = strangers.Where(s => s.Name.Contains(wanted, StringComparison.CurrentCultureIgnoreCase)).ToArray();
        if (found.Length == 1)
        {
            await OfferPersonAsync(who, found[0].UserId, ct).ConfigureAwait(false);
            return;
        }
        if (found.Length > 1)
        {
            var rows = new JsonArray(found.Select(s => (JsonNode)new JsonArray(Button(Describe(s.Name, s.UserId), $"ua:{s.UserId}"))).ToArray());
            await SendTextAsync(who.Token, who.Id, L.T("Birden çok kişi bulundu, hangisi?"), Keyboard(rows), ct).ConfigureAwait(false);
            return;
        }
        if (!UserNameRegex().IsMatch(wanted))
        {
            await Say("Bu adla bota yazan kimse yok. Numarasını veya @adını yazın ya da alttaki düğmeyle seçin.").ConfigureAwait(false);
            return;
        }
        foreach (var old in _awaited.Where(a => a.Value < DateTimeOffset.UtcNow)) _awaited.TryRemove(old.Key, out _);
        if (_awaited.Count >= 20) _awaited.Clear();
        _awaited[byUserName] = DateTimeOffset.UtcNow + AwaitNameFor;
        _questions.TryRemove(who.Id, out _);
        await SendTextAsync(who.Token, who.Id, L.T($"Telegram botlara @{byUserName} adının numarasını vermiyor. Bu kişi 24 saat içinde bota /start yazsın, yazınca size sorulur."), NoReplyKeyboard(), ct).ConfigureAwait(false);
    }

    private async Task OfferPersonAsync(Visitor who, long id, CancellationToken ct)
    {
        _questions.TryRemove(who.Id, out _);
        var known = Settings.TelegramAllowedUserIds?.Contains(id) == true || Settings.TelegramGuests?.Any(g => g.Id == id) == true;
        await SendTextAsync(who.Token, who.Id, L.T(known ? "Bu kişi zaten ekli." : "Kişi bulundu."), NoReplyKeyboard(), ct).ConfigureAwait(false);
        await ShowAsync(who, known ? UsersPage() : AskToAdd(id), 0, ct).ConfigureAwait(false);
    }

    /// <summary>The answer to the button that opens Telegram's own list of people.</summary>
    private async Task TakeSharedPersonAsync(Visitor who, JsonArray people, CancellationToken ct)
    {
        if (who.Role != TelegramRole.Owner || people.FirstOrDefault() is not { } person || person["user_id"]?.GetValue<long>() is not (> 0 and var id)) return;
        if (_chosenNames.Count > 100) _chosenNames.Clear();
        _chosenNames[id] = ReadName(person);
        await OfferPersonAsync(who, id, ct).ConfigureAwait(false);
    }

    private static JsonObject PersonChooser() => new()
    {
        ["keyboard"] = new JsonArray(
            new JsonArray(new JsonObject
            {
                ["text"] = L.T("Telegram'dan kişi seç"),
                ["request_users"] = new JsonObject { ["request_id"] = 1, ["user_is_bot"] = false, ["max_quantity"] = 1, ["request_name"] = true, ["request_username"] = true },
            }),
            new JsonArray(new JsonObject { ["text"] = L.T("Vazgeç") })),
        ["resize_keyboard"] = true, ["one_time_keyboard"] = true,
    };

    private static JsonObject NoReplyKeyboard() => new() { ["remove_keyboard"] = true };

    // --- People without permission ---

    private async Task MeetStrangerAsync(long userId, JsonNode from)
    {
        var isNew = Remember(userId, from, out var stranger);
        if (stranger.UserName.Length > 0 && _awaited.TryRemove(stranger.UserName, out var until) && until >= DateTimeOffset.UtcNow)
        {
            await NotifyAsync(L.T("Beklediğiniz kişi yazdı"), Describe(stranger.Name, userId), () => Keyboard(new JsonArray(new JsonArray(
                Button(L.T("Ekle"), $"ua:{userId}"), Button(L.T("Yok Say"), $"ui:{userId}"))))).ConfigureAwait(false);
            return;
        }
        if (isNew) await WarnOwnersAsync("Bota izinsiz biri yazdı", $"Kullanıcı numarası {userId}. Yanıt verilmedi.", () => Keyboard(new JsonArray(new JsonArray(Button(L.T("Kullanıcılar"), "u"))))).ConfigureAwait(false);
    }

    /// <summary>True when this person wrote for the first time.</summary>
    private bool Remember(long userId, JsonNode from, out TelegramStranger stranger)
    {
        stranger = new TelegramStranger(userId, ReadName(from), from["username"]?.GetValue<string>() ?? "");
        lock (_gate)
        {
            var known = State.Strangers ?? [];
            if (known.Any(s => s.UserId == userId))
            {
                // People can change their names, so the newest one is shown.
                var now = stranger;
                if (now.Name.Length > 0 && !known.Contains(now)) SetState(State with { Strangers = known.Select(s => s.UserId == userId ? now : s).ToArray() });
                return false;
            }
            SetState(State with { Strangers = known.Append(stranger).TakeLast(20).ToArray() });
        }
        log.Warn($"Telegram: izinli olmayan {userId} yazdı, yanıt verilmedi.", Tag);
        return true;
    }

    /// <summary>First name, last name and @name, without characters that could hide or turn around what is shown.</summary>
    private static string ReadName(JsonNode person)
    {
        var name = string.Join(' ', new[] { person["first_name"]?.GetValue<string>(), person["last_name"]?.GetValue<string>() }.Where(s => !string.IsNullOrWhiteSpace(s)));
        if (person["username"]?.GetValue<string>() is { Length: > 0 } user) name = $"{name} @{user}".Trim();
        return Shorten(new string(name.Where(c => char.GetUnicodeCategory(c) is not (UnicodeCategory.Control or UnicodeCategory.Format)).ToArray()), 60);
    }

    [GeneratedRegex(@"^@[A-Za-z0-9_]{4,32}$")]
    private static partial Regex UserNameRegex();
}
