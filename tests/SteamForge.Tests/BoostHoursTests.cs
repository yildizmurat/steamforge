using System.Net;
using SteamForge.Core.Models;
using SteamForge.Core.Steam;
using SteamForge.Core.Storage;
using Xunit;

namespace SteamForge.Tests;

public sealed class BoostHoursTests
{
    private static DateTime At(int hour, int minute = 0) => new(2026, 12, 29, hour, minute, 0, DateTimeKind.Local);

    private static AppSettings Between(int from, int until) => new(BoostHoursOnly: true, BoostFromMinute: from * 60, BoostUntilMinute: until * 60);

    [Fact]
    public void Hours_IncludeTheStart_ButNotTheEnd()
    {
        var day = Between(9, 17);
        Assert.False(BoostHours.IsOpen(day, At(8, 59)));
        Assert.True(BoostHours.IsOpen(day, At(9)));
        Assert.True(BoostHours.IsOpen(day, At(16, 59)));
        Assert.False(BoostHours.IsOpen(day, At(17)));
    }

    [Fact]
    public void Hours_MayGoPastMidnight()
    {
        var night = Between(22, 6);
        foreach (var hour in new[] { 22, 23, 0, 5 }) Assert.True(BoostHours.IsOpen(night, At(hour)), $"{hour}:00");
        foreach (var hour in new[] { 6, 12, 21 }) Assert.False(BoostHours.IsOpen(night, At(hour)), $"{hour}:00");
        Assert.True(BoostHours.IsOpen(Between(22, 0), At(23, 59)));
        Assert.False(BoostHours.IsOpen(Between(22, 0), At(0)));
    }

    [Fact]
    public void WithoutTheSetting_OrWithTheSameTimeTwice_TheWholeDayCounts()
    {
        Assert.True(BoostHours.IsOpen(Between(9, 17) with { BoostHoursOnly = false }, At(3)));
        Assert.True(BoostHours.IsOpen(Between(9, 9), At(3)));
    }

    [Theory]
    [InlineData("22:00", 1320)]
    [InlineData(" 6:05 ", 365)]
    [InlineData("08.30", 510)]
    [InlineData("8", 480)]
    [InlineData("24:00", 0)]
    [InlineData("25:00", null)]
    [InlineData("12:60", null)]
    [InlineData("akşam", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void ATypedTime_IsReadOrRefused(string? text, int? minute) => Assert.Equal(minute, BoostHours.Parse(text));

    [Fact]
    public void MinutesOutsideTheDay_AreCorrected()
    {
        var clean = new AppSettings(BoostFromMinute: -5, BoostUntilMinute: 5000).Sanitize();
        Assert.Equal((0, 1439), (clean.BoostFromMinute, clean.BoostUntilMinute));
    }

    private static (BotInstance Bot, FakeSteamGateway Gateway, Action<DateTime> SetClock) Night()
    {
        var (bot, gateway, _) = BotTestKit.CreateBot(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        var now = At(12);
        bot.Idler.LocalNow = () => now;
        bot.SettingsStore.Update(s => s with { BoostHoursOnly = true, BoostFromMinute = 22 * 60, BoostUntilMinute = 6 * 60 });
        bot.SettingsStore.SetSelectedHourBoostIds([730]);
        gateway.SignIn(runPostLogin: false);
        return (bot, gateway, time => now = time);
    }

    private static uint[] Playing(FakeSteamGateway gateway) => gateway.PlayedCalls[^1];

    [Fact]
    public async Task Boosting_WaitsForItsHours_AndComesBackTheNextDay()
    {
        var (bot, gateway, setClock) = Night();
        using var _bot = bot;

        Assert.True(await bot.Idler.StartHourBoostingAsync());
        Assert.True(bot.Idler.Status is { Mode: IdlingMode.HourBoost, IsWaiting: true });
        Assert.Equal("22:00", bot.ToSummary(true).WaitsUntil);
        Assert.DoesNotContain(gateway.PlayedCalls, ids => ids.Length > 0);

        setClock(At(22));
        Assert.True(await BotTestKit.WaitUntilAsync(() => !bot.Idler.Status.IsPaused && Playing(gateway) is [730]), "Did not start at 22:00.");
        Assert.Equal("", bot.ToSummary(true).WaitsUntil);

        setClock(At(6));
        Assert.True(await BotTestKit.WaitUntilAsync(() => bot.Idler.Status.IsWaiting && Playing(gateway) is []), "Did not stop at 06:00.");

        setClock(At(22));
        Assert.True(await BotTestKit.WaitUntilAsync(() => !bot.Idler.Status.IsPaused && Playing(gateway) is [730]), "Did not start again.");
    }

    [Fact]
    public async Task APauseByTheUser_StaysWhenTheHoursBegin()
    {
        var (bot, gateway, setClock) = Night();
        using var _bot = bot;
        await bot.Idler.StartHourBoostingAsync();
        await bot.Idler.PauseIdlingAsync();
        Assert.False(bot.Idler.Status.IsWaiting);

        setClock(At(23));
        await Task.Delay(1500); // More than one tick.
        Assert.True(bot.Idler.Status.IsPaused);

        await bot.Idler.ResumeIdlingAsync();
        Assert.Equal([730u], Playing(gateway));

        // Resumed by hand outside the hours, it waits instead of playing.
        await bot.Idler.PauseIdlingAsync();
        setClock(At(12));
        await bot.Idler.ResumeIdlingAsync();
        Assert.True(bot.Idler.Status.IsWaiting);
        Assert.Empty(Playing(gateway));
    }

    [Fact]
    public async Task AGameOnAnotherDevice_IsNotInterruptedWhenTheHoursBegin()
    {
        var (bot, gateway, setClock) = Night();
        using var _bot = bot;
        await bot.Idler.StartHourBoostingAsync();
        gateway.RaiseOtherClient(true);
        Assert.True(bot.Idler.Status.IsWaiting);

        setClock(At(22));
        Assert.True(await BotTestKit.WaitUntilAsync(() => bot.Idler.Status is { IsPaused: true, IsWaiting: false }));
        Assert.DoesNotContain(gateway.PlayedCalls, ids => ids.Length > 0);

        gateway.RaiseOtherClient(false);
        Assert.True(await BotTestKit.WaitUntilAsync(() => !bot.Idler.Status.IsPaused && Playing(gateway) is [730]));
    }

    [Fact]
    public async Task TurningTheSettingOff_StartsAtOnce()
    {
        var (bot, gateway, _) = Night();
        using var _bot = bot;
        await bot.Idler.StartHourBoostingAsync();
        bot.SettingsStore.Update(s => s with { BoostHoursOnly = false });
        Assert.True(await BotTestKit.WaitUntilAsync(() => !bot.Idler.Status.IsPaused && Playing(gateway) is [730]));
    }

    [Fact]
    public async Task GamesNamedInACommand_ArePlayedAtAnyHour()
    {
        var (bot, gateway, _) = Night();
        using var _bot = bot;
        await bot.Idler.StartHourBoostingAsync([570]);
        await Task.Delay(1500); // More than one tick.
        Assert.False(bot.Idler.Status.IsPaused);
        Assert.Equal([570u], Playing(gateway));
    }

    [Fact]
    public async Task HoursAfterCardFarming_WaitToo()
    {
        var requests = 0;
        var (bot, gateway, log) = BotTestKit.CreateBot(req => !req.RequestUri!.AbsolutePath.Contains("/badges")
            ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
            : BotTestKit.Text(BotTestKit.BadgePage(570, cards: Interlocked.Increment(ref requests) == 1 ? 1 : 0, hours: 5)));
        using var _bot = bot;
        bot.Idler.LocalNow = () => At(12);
        bot.SettingsStore.Update(s => s with { BoostHoursOnly = true, BoostFromMinute = 22 * 60, BoostUntilMinute = 6 * 60 });
        bot.SettingsStore.SetSelectedHourBoostIds([730]);
        gateway.SignIn(runPostLogin: false);

        // Card farming itself does not care about the hours.
        Assert.True(await bot.Idler.StartCardFarmingAsync());
        Assert.False(bot.Idler.Status.IsPaused);
        Assert.Equal([570u], Playing(gateway));

        Assert.True(await BotTestKit.WaitUntilAsync(() => { bot.Idler.CheckCardDropsNow(); return bot.Idler.Status is { Mode: IdlingMode.HourBoost, IsWaiting: true }; }));
        Assert.True(await BotTestKit.WaitUntilAsync(() => Playing(gateway) is []));
        Assert.DoesNotContain(gateway.PlayedCalls, ids => ids is [730]);
    }
}
