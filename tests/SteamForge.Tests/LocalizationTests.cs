using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using SteamForge.Core;
using SteamForge.Core.Localization;
using SteamForge.Core.Models;
using SteamForge.Core.Steam;
using SteamForge.Core.Storage;
using SteamKit2;
using Xunit;

namespace SteamForge.Tests;

/// <summary>Finding 12: the app can be used in English as well.</summary>
public sealed class TranslationTests
{
    [Theory]
    [InlineData("Kaydet", "Save")]
    [InlineData("Açık @{x}", "On @{x}")]
    [InlineData("  Kaydet ", "  Save ")]
    [InlineData("Half-Life 2", "Half-Life 2")]
    [InlineData("", "")]
    [InlineData("Kaydet\n\n  \nSil", "Save\n\n  \nDelete")]
    [InlineData("<main> Boşta • 5 kart (2 oyun) | 12,50 TL\n<yedek> Kayıtlı oturum yok, önce giriş yapın.",
        "<main> Idle • 5 cards (2 games) | 12,50 TL\n<yedek> There is no saved session, sign in first.")]
    [InlineData("Başlatılamadı: Bağlı değil.", "Could not start: Not connected.")]
    [InlineData("Saat kasma başladı (3 oyun (+2 oyun)).", "Hour boosting started (3 games (+2 games)).")]
    [InlineData("1 sa 30 dk", "1 h 30 min")]
    [InlineData("0.0 sa • 5 kart", "0.0 h • 5 cards")]
    [InlineData("Boşta (10 dk)", "Idle (10 min)")]
    [InlineData("* main (giriş yok) — Çevrimdışı", "* main (not signed in) — Offline")]
    [InlineData("4 indirimde • Son: 12:30:00", "4 on sale • Last: 12:30:00")]
    [InlineData("Eklendi: 730 • Zaten listede: 440", "Added: 730 • Already on the list: 440")]
    [InlineData("App 730 ({0}) — kart", "App 730 ({0}) — kart")]
    public void TranslatesWholeTexts_FilledInTexts_AndTheirParts(string turkish, string english) => Assert.Equal(english, L.ToEnglish(turkish));

    [Theory]
    [InlineData("en", "en"), InlineData("en-US", "en"), InlineData("EN", "en"), InlineData("tr", "tr"), InlineData("de", "tr"), InlineData(null, "tr")]
    public void OnlyKnownLanguagesAreUsed(string? wanted, string used)
    {
        Assert.Equal(used, L.Normalize(wanted));
        Assert.Equal(used, new AppSettings(Language: wanted!).Sanitize().Language);
    }

    [Fact]
    public void EveryTextOfTheApp_HasATranslation()
    {
        var missing = new List<string>();
        foreach (var file in SourceFiles())
        {
            var root = CSharpSyntaxTree.ParseText(File.ReadAllText(file)).GetRoot();
            foreach (var node in root.DescendantNodes())
            {
                // Texts in attributes cannot be translated: Android reads them before the app starts.
                if (node.Ancestors().Any(a => a is AttributeSyntax)) continue;
                // Parts joined with + reach the translation as one text.
                if (node.Parent.IsKind(SyntaxKind.AddExpression)) continue;
                var text = TextOf(node) ?? "";
                if (text != "Türkçe" && L.ToEnglish(text).Any("çğıöşüÇĞİÖŞÜ".Contains))
                    missing.Add($"{Path.GetFileName(file)}: {text}");
            }
        }
        Assert.True(missing.Count == 0, $"Add these to {nameof(EnglishTexts)}:\n{string.Join('\n', missing.Distinct())}");
    }

    private static string? TextOf(SyntaxNode node)
    {
        switch (node)
        {
            case LiteralExpressionSyntax l when l.IsKind(SyntaxKind.StringLiteralExpression):
                return l.Token.ValueText;
            case InterpolatedStringExpressionSyntax i:
                return string.Concat(i.Contents.Select(c => c is InterpolatedStringTextSyntax t ? t.TextToken.ValueText : "7"));
            case BinaryExpressionSyntax b when b.IsKind(SyntaxKind.AddExpression):
                var (left, right) = (TextOf(b.Left), TextOf(b.Right));
                return left is null && right is null ? null : (left ?? "7") + (right ?? "7");
            default:
                return null;
        }
    }

    [Fact]
    public void WhatIsFilledIn_AppearsInTheTranslation()
    {
        static string[] Holes(string text) => Regex.Matches(text, @"\{\d\}").Select(m => m.Value).ToArray();
        foreach (var (turkish, english) in EnglishTexts.All)
        {
            var holes = Holes(turkish);
            Assert.True(holes.SequenceEqual(Enumerable.Range(0, holes.Length).Select(i => $"{{{i}}}")), $"Number the parts in order: {turkish}");
            Assert.True(holes.Order().SequenceEqual(Holes(english).Distinct().Order()), $"A part is missing: {english}");
        }
    }

    private static IEnumerable<string> SourceFiles([CallerFilePath] string here = "")
    {
        var src = Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src");
        // MatchHub is a separate program for servers, the sample plugin is an example to copy.
        return new[] { "SteamForge.Core", "SteamForge.UI", "SteamForge.Desktop", "SteamForge.Headless", "SteamForge.Android" }
            .SelectMany(p => Directory.EnumerateFiles(Path.Combine(src, p), "*.cs", SearchOption.AllDirectories))
            .Where(f => !f.Split('/', '\\').Any(part => part is "bin" or "obj") && Path.GetFileName(f) != $"{nameof(EnglishTexts)}.cs");
    }
}

/// <summary>The language exists once for the whole program, so these tests must not run next to others.</summary>
[CollectionDefinition(nameof(LanguageSwitchTests), DisableParallelization = true)]
[Collection(nameof(LanguageSwitchTests))]
public sealed class LanguageSwitchTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("sf-lang-").FullName;

    [Fact]
    public async Task TheSettingSwitchesRepliesAndNotifications_AtOnceAndAfterARestart()
    {
        var (secure, prefs, seen) = (new InMemoryKeyValueStorage(), new InMemoryKeyValueStorage(), new List<string>());
        AppContainer Open() => new(_dir, secure, prefs, new PlainCipher(), new NoOpForegroundServiceController(), new NoOpAlertNotifier(), "Test", "Test", EOSType.Win11);
        await using (var app = Open())
        {
            app.AlertNotifier.Raised += (title, message) => seen.Add($"{title} | {message}");
            Assert.Contains("Kayıtlı oturum yok", (await app.CommandProcessor.ExecuteAsync("!start")).Message);
            app.ApplyIpcOptions(LaunchOptions.Parse(["--language=en"]));
            Assert.Equal("<main> There is no saved session, sign in first.", (await app.CommandProcessor.ExecuteAsync("!start")).Message);
            app.AlertNotifier.Notify(1, "main: kartlar bitti", "12 kart düştü. Hesap boşta bekliyor.");
            Assert.Equal(["main: no cards left | 12 cards dropped. The account is idle now."], seen);
            Assert.DoesNotContain((await app.CommandProcessor.ExecuteAsync("!help")).Message, "çğıöşüÇĞİÖŞÜ".Contains);
        }
        L.Use("tr");
        await using (var app = Open()) Assert.Equal(L.English, L.Language);
    }

    public void Dispose()
    {
        L.Use(L.Turkish);
        Directory.Delete(_dir, recursive: true);
    }

    private sealed class PlainCipher : IValueCipher
    {
        public string Encrypt(string plaintext) => plaintext;
        public string? Decrypt(string ciphertext) => ciphertext;
    }
}
