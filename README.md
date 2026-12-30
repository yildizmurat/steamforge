<div align="center">
  <img src="src/SteamForge.UI/Assets/icon.png" alt="SteamForge" width="88" height="88" />
  <h1>SteamForge</h1>
  <p><strong>Cross-platform Steam companion for Android, Windows, Linux &amp; Raspberry Pi</strong></p>
  <p>
    <a href="https://github.com/yildizmurat/steamforge/releases"><img src="https://img.shields.io/badge/release-v3.2.0-66C0F4?style=flat-square" alt="Release v3.2.0" /></a>
    <img src="https://img.shields.io/badge/.NET-10%20LTS-512BD4?style=flat-square" alt=".NET 10 LTS" />
    <img src="https://img.shields.io/badge/SteamKit2-3.5.0-1B2838?style=flat-square" alt="SteamKit2 3.5.0" />
    <img src="https://img.shields.io/badge/Avalonia%20UI-12.2.2-8B44AC?style=flat-square" alt="Avalonia UI 12.2.2" />
    <img src="https://img.shields.io/badge/platforms-Android%20%7C%20Windows%20%7C%20Linux%20%7C%20ARM64-4ADE80?style=flat-square" alt="Platforms" />
  </p>
  <p>
    <a href="#english"><strong>🇬🇧 English</strong></a> &nbsp;·&nbsp;
    <a href="#türkçe"><strong>🇹🇷 Türkçe</strong></a> &nbsp;·&nbsp;
    <a href="https://github.com/yildizmurat/steamforge/wiki"><strong>📚 Wiki</strong></a> &nbsp;·&nbsp;
    <a href="https://github.com/yildizmurat/steamforge/releases"><strong>📦 Releases</strong></a>
  </p>
</div>

---

<a id="english"></a>

## 🇬🇧 English

**SteamForge** is a clean-room, cross-platform Steam utility written in **C# (.NET 10 LTS)**, **SteamKit2 3.5.0**, and **Avalonia UI 12.2.2** for **Android, Windows, Linux, and headless Raspberry Pi (ARM64)**.

It brings together trading card farming, hour boosting, multi-bot management, an ASF-style command console, a **dynamic C# plugin SDK**, a **self-contained 1:1 card trade matcher + self-hosted MatchHub**, an achievement/stats editor, a multi-currency wishlist discount tracker, remote LAN/VPN device control, a low-bandwidth Steam broadcast watcher, and an informational-only Twitch/Kick drops tracker — all in one codebase.

> **Originality:** All application code on `main` (`v3.0.0+`) is authored from scratch in C# (relying on standard open-source NuGet libraries for protocol/UI plumbing). Ideas for features and workflows are inspired by ArchiSteamFarm, Idle Master Extended, Steam-Card-Farmer, and SteamAchievementManager without copying their source code.

### Key Features
- **Card Farming & Hour Boosting:** 4 strategies (`Smart`, `Solo`, `Multi`, `FastCycle`), all 12 ASF-style `FarmingOrders`, priority queue (`IdlePriorityQueueOnly`), 2-hour refund protection (`IdleRefundableGames`), `GamesPlayedWhileIdle`, `CustomGamePlayedWhileIdle`, custom non-Steam title, up to 32 concurrent games, live list updates, target duration, and early drop checks on `ClientItemAnnouncements`.
- **Multi-Bot & ASF-Style Console:** Several accounts at the same time, controlled one by one or all at once, isolated encrypted storage per bot (`main` + unlimited extra bots), 40+ `!commands` (`!status`, `!sa`, `!farm`, `!pause`, `!play`, `!addlicense`, `!redeem`, `!bgr*`, `!2fa*`, `!bl*`, `!iq*`, `!match`, `!plugins`, `!exit`, …), `.maFile` / manual 2FA TOTP with mobile confirmations, encrypted rate-limited BGR CD-key queue, booster unpacking, discovery queue exploration, wallet & Steam Points.
- **Built-in 1:1 Trade Matcher & Self-Hosted MatchHub:** Replaces third-party matchers using convex duplicate-potential scoring (`sum(count^2)`) per `(RealAppId, ItemType, Rarity)` bucket. Matches across local bots, federated SteamForge peers (LAN / ZeroTier / Tailscale / WireGuard), an optional self-hosted `SteamForge.MatchHub` server, and incoming trade offers. Strictly rejects non-`753` items, cross-game swaps, foil/normal mismatches, and set-degrading offers. All auto-accept / auto-confirm toggles are **off by default**.
- **Dynamic C# Plugin SDK (`SteamForge.Sdk`):** Collectible `AssemblyLoadContext` loader (`PluginAbi v1.0.0`) supporting hot load/unload/reload, `ICommandPlugin`, `IBotLifecyclePlugin`, `IFarmingPlugin`, `ITradePlugin`, `IMatchingPlugin`, `IHttpEndpointPlugin` (`/api/plugins/{id}/...`), and `IConfigurablePlugin`. Ships with a working `SteamForge.SamplePlugin`.
- **Achievements & Stats (SAM-Style):** Reads/writes via `CMsgClientGetUserStats` / `CMsgClientStoreUserStats2`, localized Turkish/English schema, hidden achievement reveal, batch toggle/reset, and `INT`/`FLOAT`/`AVGRATE` stats. Server-protected items (`permission != 0`) are strictly **read-only**.
- **Wishlist, FX Conversion & Price Alerts:** Syncs Steam wishlist (`IWishlistService` + `IStoreBrowseService` with hashed 2024+ headers) plus manual AppIDs, regional store pricing (including `TR` MENA-USD), side-by-side local currency conversion (`TRY`, `USD`, `EUR`, `GBP` via `open.er-api.com` with `frankfurter.app` fallback), per-game target prices, and periodic OS notifications.
- **Remote LAN / Raspberry Pi & VPN Control:** Zero-dependency `TcpListener` HTTP/1.1 IPC server (default port `1242`, compatible with ASF `POST /Api/Command`), mandatory 6+ character password for non-loopback binds (constant-time comparison, foreign websites and internet addresses refused), built-in **web interface** and ASF-tool support, a **Telegram bot** for allowed users only (owners fixed in a `.env` file, limited and full users, PIN lock, Steam sign-in by QR code) with a **Mini App** of the web interface, an **error check with repair** (`!check`), optional access from the internet through **cloudflared**, UDP `12421` LAN discovery, automatic **ZeroTier / Tailscale / WireGuard / VPN** interface detection, remote settings editor, and log viewer. Includes a dedicated UI-free `SteamForge.Headless` binary for Raspberry Pi (`linux-arm64`).
- **Low-Bandwidth Steam Broadcast Watcher:** Watches Steam broadcasts without decoding video (`HeartbeatOnly` or lowest-bitrate DASH manifest + single 64 KB byte-range sample) with a live data-usage counter and live directory browser.
- **Twitch & Kick Drops (Informational Only):** Lists active Twitch & Kick drop campaigns via `dropsalerts.com` (ETag `304` + rate-limit cache) and highlights games you own. **Never automates viewing or claiming on Twitch or Kick.**

- **English & Turkish:** The app, web interface, Telegram bot, command replies and notifications, switchable at any time.

### Downloads (`v3.2.0`)
Download prebuilt binaries from [Releases](https://github.com/yildizmurat/steamforge/releases) (verify with `SHA256SUMS.txt`):

| Platform / Role | Artifact |
| :--- | :--- |
| **Android** (API 26+, multi-ABI) | `SteamForge-v3.2.0-android.apk` |
| **Windows x64** (Desktop GUI) | `SteamForge-v3.2.0-windows-x64.zip` |
| **Linux x64** (Desktop GUI) | `SteamForge-v3.2.0-linux-x64.tar.gz` |
| **Raspberry Pi / ARM64** (Headless CLI/IPC) | `SteamForge-v3.2.0-headless-linux-arm64.tar.gz` |
| **Linux x64** (Headless CLI/IPC) | `SteamForge-v3.2.0-headless-linux-x64.tar.gz` |
| **Windows x64** (Headless CLI/IPC) | `SteamForge-v3.2.0-headless-windows-x64.zip` |
| **MatchHub** (1:1 Swap Coordinator) | `SteamForge-v3.2.0-matchhub-{linux-arm64,linux-x64}.tar.gz` / `-windows-x64.zip` |
| **Sample C# Plugin** | `SteamForge.SamplePlugin-v3.2.0.dll` |
| **Checksums** | `SHA256SUMS.txt` |

> **Android upgrade note:** From `v3.1.1` on, every release APK carries the same signature and installs over the previous one. `v3.1.0` and older are signed differently: uninstall them once first. This erases their sign-in and settings on the phone. If you build it yourself, sign with your own release keystore.

### Architecture
```mermaid
flowchart LR
  SDK["SteamForge.Sdk (Plugin ABI)"]
  CORE["SteamForge.Core (.NET 10 + SteamKit2)"]
  UI["SteamForge.UI (Avalonia 12)"]
  DESK["SteamForge.Desktop (Win / Linux)"]
  AND["SteamForge.Android (APK)"]
  HEAD["SteamForge.Headless (RPi / Server)"]
  HUB["SteamForge.MatchHub (1:1 Server)"]
  PLUG["*.dll Plugins (ALC)"]

  SDK --> CORE
  SDK -.-> PLUG
  PLUG -.-> CORE
  CORE --> UI
  UI --> DESK
  UI --> AND
  CORE --> HEAD
  CORE --> HUB
```

### Build from Source (.NET 10 SDK)
```bash
dotnet test tests/SteamForge.Tests/SteamForge.Tests.csproj -c Release
dotnet build src/SteamForge.Desktop/SteamForge.Desktop.csproj -c Release
dotnet publish src/SteamForge.Headless/SteamForge.Headless.csproj -c Release -r linux-arm64 --self-contained -p:PublishSingleFile=true
dotnet publish src/SteamForge.MatchHub/SteamForge.MatchHub.csproj -c Release -r linux-x64 --self-contained -p:PublishSingleFile=true
dotnet build src/SteamForge.Android/SteamForge.Android.csproj -c Release -f net10.0-android
```

### Documentation (Wiki)
Full guides in both languages are available on the [SteamForge Wiki](https://github.com/yildizmurat/steamforge/wiki) (source mirrored in `wiki/` and `docs/`):
- [Getting Started](https://github.com/yildizmurat/steamforge/wiki/Getting-Started)
- [Card Farming & Hour Boosting](https://github.com/yildizmurat/steamforge/wiki/Card-Farming-and-Hour-Boosting)
- [Commands, Multi-Bot, 2FA & BGR](https://github.com/yildizmurat/steamforge/wiki/Commands-and-Multi-Bot)
- [1:1 Trade Matcher & MatchHub](https://github.com/yildizmurat/steamforge/wiki/Trade-Matcher-and-MatchHub)
- [Plugin Development (C# SDK)](https://github.com/yildizmurat/steamforge/wiki/Plugin-Development)
- [Remote Control, Raspberry Pi & VPN](https://github.com/yildizmurat/steamforge/wiki/Remote-Control-and-Raspberry-Pi)
- [Achievements, Wishlist, Broadcast & Drops](https://github.com/yildizmurat/steamforge/wiki/Achievements-Wishlist-Broadcast-Drops)
- [Building & Security](https://github.com/yildizmurat/steamforge/wiki/Building-and-Security)

### Security Summary
- Your Steam password is **never** stored. Only refresh tokens, 2FA secrets, BGR keys, and IPC/MatchHub passwords are encrypted locally with **AES-256-GCM** (`AndroidKeyStore` on Android; per-user key file with `0600` POSIX permissions on Linux/macOS and user-private `LocalAppData` on Windows).
- Sensitive values (`steamLoginSecure`, JWTs, `access_token`, `sessionid`, `shared_secret`, IPC headers) are automatically redacted from logs.
- `MatchHub` stores only public surplus/owned card metadata and trade tokens in memory (TTL-expiring) — never credentials.

---

<a id="türkçe"></a>

## 🇹🇷 Türkçe

**SteamForge**, **Android, Windows, Linux ve başsız Raspberry Pi (ARM64)** için **C# (.NET 10 LTS)**, **SteamKit2 3.5.0** ve **Avalonia UI 12.2.2** ile sıfırdan özgün olarak yazılmış çoklu platform Steam yardımcı aracıdır.

Koleksiyon kartı düşürme, saat kasma, çoklu bot yönetimi, ASF tarzı komut konsolu, **dinamik C# eklenti SDK'sı**, **kendi 1:1 kart takas eşleştiricisi + kendi barındırdığın MatchHub sunucusu**, başarım/istatistik düzenleyici, çoklu para birimli istek listesi indirim takipçisi, yerel ağ/VPN uzaktan yönetim, düşük veri Steam yayını izleyici ve yalnızca bilgilendirme amaçlı Twitch/Kick drop takipçisini tek çatı altında toplar.

> **Özgünlük:** `main` dalındaki (`v3.0.0+`) tüm uygulama kodu sıfırdan C# ile yazılmıştır (yalnızca protokol/arayüz temeli için standart açık kaynak NuGet paketleri kullanılır). İşlev ve arayüz fikirleri ArchiSteamFarm, Idle Master Extended, Steam-Card-Farmer ve SteamAchievementManager projelerinden esinlenilmiştir; kaynak kodu kopyalanmamıştır.

### Başlıca Özellikler
- **Kart Düşürme & Saat Kasma:** 4 strateji (`Akıllı`, `Tekli`, `Çoklu`, `Hızlı Döngü`), 12 ASF `FarmingOrders` sıralaması, öncelik kuyruğu (`IdlePriorityQueueOnly`), 2 saat altı iade koruması (`IdleRefundableGames`), `GamesPlayedWhileIdle`, `CustomGamePlayedWhileIdle`, özel Steam dışı oyun başlığı, aynı anda 32 oyuna kadar çalıştırma, canlı liste güncelleme, hedef süre ve `ClientItemAnnouncements` ile erken kart kontrolü.
- **Çoklu Bot & ASF Tarzı Konsol:** Aynı anda birden çok hesap, tek tek veya hepsi birden yönetim, bot başına ayrı şifreli depolama (`main` + sınırsız ek bot), 40+ `!komut` (`!status`, `!sa`, `!farm`, `!pause`, `!play`, `!addlicense`, `!redeem`, `!bgr*`, `!2fa*`, `!bl*`, `!iq*`, `!match`, `!plugins`, `!exit`, …), `.maFile` / manuel 2FA TOTP ve mobil onaylar, şifreli hız limitli BGR CD anahtarı kuyruğu, booster açma, keşif kuyruğu, cüzdan ve Steam Puanı.
- **Dahili 1:1 Takas Eşleştirici & Kendi MatchHub Sunucun:** Üçüncü parti SteamTradeMatcher yerine `(RealAppId, ItemType, Rarity)` bazında dışbükey `sum(count^2)` puanlamasıyla çalışır. Kendi botların, bağlı SteamForge düğümleri (LAN / ZeroTier / Tailscale / WireGuard), isteğe bağlı kendi barındırdığın `SteamForge.MatchHub` sunucusu ve gelen takas teklifleri arasında eşleştirme yapar. `753` dışı öğeleri (CS2/TF2 vb.), farklı oyunları, parlak/normal uyumsuzluklarını ve set dengesini bozan teklifleri reddeder. Tüm otomatik kabul ve 2FA onay anahtarları **varsayılan olarak kapalıdır**.
- **Dinamik C# Eklenti SDK'sı (`SteamForge.Sdk`):** Toplanabilir `AssemblyLoadContext` yükleyici (`PluginAbi v1.0.0`) ile canlı `.dll` yükleme/kaldırma/yeniden yükleme; `ICommandPlugin`, `IBotLifecyclePlugin`, `IFarmingPlugin`, `ITradePlugin`, `IMatchingPlugin`, `IHttpEndpointPlugin` (`/api/plugins/{id}/...`) ve `IConfigurablePlugin`. Çalışan `SteamForge.SamplePlugin` örneğiyle birlikte gelir.
- **Başarımlar & İstatistikler (SAM Tarzı):** `CMsgClientGetUserStats` / `CMsgClientStoreUserStats2` ile okuma/yazma, Türkçe/İngilizce şema, gizli başarımları açma/gizleme, toplu aç/kilitle/tersine çevir/sıfırla ve `INT`/`FLOAT`/`AVGRATE` istatistikleri. Sunucu korumalı (`permission != 0`) öğeler **salt okunur** korunur.
- **İstek Listesi, Kur Çevirisi & Fiyat Alarmları:** Steam istek listesi eşitleme (`IWishlistService` + `IStoreBrowseService`, 2024+ hash'li kapaklar) ve manuel AppID, mağaza bölgesi seçimi (`TR` MENA-USD dahil), yanında yerel kur karşılığı (`TRY`, `USD`, `EUR`, `GBP` — `open.er-api.com` + `frankfurter.app` yedekli), oyun başına hedef fiyat ve periyodik işletim sistemi bildirimleri.
- **Uzak Ağ / Raspberry Pi & VPN Kontrolü:** Sıfır bağımlılıklı `TcpListener` HTTP/1.1 IPC sunucusu (varsayılan port `1242`, ASF `POST /Api/Command` uyumlu), `127.0.0.1` dışı bağlantıda en az 6 karakterli parola zorunluluğu (sabit zamanlı doğrulama, yabancı siteler ve internet adresleri reddedilir), dahili **web arayüzü** ve ASF araçları desteği, yalnız izinli kullanıcılara açık **Telegram botu** (sahipler `.env` dosyasında sabitlenebilir, sınırlı ve tam yetkili kullanıcılar, PIN kilidi, QR kod ile Steam hesabı bağlama) ve web arayüzünün **Mini App** hâli, **hata denetimi ve onarım** (`!check`), isteğe bağlı **cloudflared** ile internetten erişim, UDP `12421` LAN keşfi, otomatik **ZeroTier / Tailscale / WireGuard / VPN** arayüz algılama, uzak ayar düzenleyici ve günlük görüntüleyici. Raspberry Pi (`linux-arm64`) için arayüzsüz `SteamForge.Headless` ikilisi içerir.
- **Düşük Veri Steam Yayını İzleyici:** Video çözmeden (`HeartbeatOnly` veya en düşük bit hızındaki DASH manifesti + tek 64 KB byte-range örneği) yayın takibi; canlı veri sayacı ve yayın dizini.
- **Twitch & Kick Dropları (Yalnızca Bilgilendirme):** `dropsalerts.com` (ETag `304` + hız sınırı önbelleği) üzerinden aktif Twitch & Kick drop kampanyalarını listeler ve sahip olduğunuz oyunları vurgular. **Twitch veya Kick üzerinde otomatik izleme ya da ödül alma yapılmaz.**

- **Türkçe & İngilizce:** Uygulama, web arayüzü, Telegram botu, komut yanıtları ve bildirimler; dil istenildiği an değişir.

### İndirme (`v3.2.0`)
Hazır paketleri [Releases](https://github.com/yildizmurat/steamforge/releases) sayfasından indirebilir (`SHA256SUMS.txt` ile doğrulayabilirsin):

| Platform / Görev | Dosya |
| :--- | :--- |
| **Android** (API 26+, çoklu-ABI) | `SteamForge-v3.2.0-android.apk` |
| **Windows x64** (Masaüstü GUI) | `SteamForge-v3.2.0-windows-x64.zip` |
| **Linux x64** (Masaüstü GUI) | `SteamForge-v3.2.0-linux-x64.tar.gz` |
| **Raspberry Pi / ARM64** (Başsız CLI/IPC) | `SteamForge-v3.2.0-headless-linux-arm64.tar.gz` |
| **Linux x64** (Başsız CLI/IPC) | `SteamForge-v3.2.0-headless-linux-x64.tar.gz` |
| **Windows x64** (Başsız CLI/IPC) | `SteamForge-v3.2.0-headless-windows-x64.zip` |
| **MatchHub** (1:1 Takas Sunucusu) | `SteamForge-v3.2.0-matchhub-{linux-arm64,linux-x64}.tar.gz` / `-windows-x64.zip` |
| **Örnek C# Eklenti** | `SteamForge.SamplePlugin-v3.2.0.dll` |
| **Doğrulama Özetleri** | `SHA256SUMS.txt` |

> **Android yükseltme notu:** `v3.1.1` ve sonrası aynı imzayı taşır, bir öncekinin üstüne kurulur. `v3.1.0` ve öncesi farklı imzalıdır: önce bir kez kaldır. Bu, telefondaki girişi ve ayarları siler. Kendin derliyorsan kendi release `keystore` dosyanla imzala.

### Kaynaktan Derleme (.NET 10 SDK)
```bash
dotnet test tests/SteamForge.Tests/SteamForge.Tests.csproj -c Release
dotnet build src/SteamForge.Desktop/SteamForge.Desktop.csproj -c Release
dotnet publish src/SteamForge.Headless/SteamForge.Headless.csproj -c Release -r linux-arm64 --self-contained -p:PublishSingleFile=true
dotnet publish src/SteamForge.MatchHub/SteamForge.MatchHub.csproj -c Release -r linux-x64 --self-contained -p:PublishSingleFile=true
dotnet build src/SteamForge.Android/SteamForge.Android.csproj -c Release -f net10.0-android
```

### Dokümantasyon (Wiki)
Tüm ayrıntılı rehberler [SteamForge Wiki](https://github.com/yildizmurat/steamforge/wiki) sayfasındadır (kaynak dosyaları `wiki/` ve `docs/` altında da tutulur):
- [Başlangıç & Kurulum](https://github.com/yildizmurat/steamforge/wiki/Baslangic-TR)
- [Kart Düşürme & Saat Kasma](https://github.com/yildizmurat/steamforge/wiki/Kart-Dusurme-ve-Saat-Kasma-TR)
- [Komutlar, Çoklu Bot, 2FA & BGR](https://github.com/yildizmurat/steamforge/wiki/Komutlar-ve-Coklu-Bot-TR)
- [1:1 Takas Eşleştirici & MatchHub](https://github.com/yildizmurat/steamforge/wiki/Takas-Eslestirici-ve-MatchHub-TR)
- [Eklenti Geliştirme (C# SDK)](https://github.com/yildizmurat/steamforge/wiki/Eklenti-Gelistirme-TR)
- [Uzak Ağ, Raspberry Pi & VPN](https://github.com/yildizmurat/steamforge/wiki/Uzak-Ag-ve-Raspberry-Pi-TR)
- [Başarımlar, İstek Listesi, Yayın & Droplar](https://github.com/yildizmurat/steamforge/wiki/Basarimlar-Istek-Yayin-Droplar-TR)
- [Derleme & Güvenlik](https://github.com/yildizmurat/steamforge/wiki/Derleme-ve-Guvenlik-TR)

### Güvenlik Özeti
- Steam parolan **hiçbir zaman** kaydedilmez. Yalnızca yenileme belirteçleri (`refreshToken`), 2FA sırları, BGR anahtarları ve IPC/MatchHub parolaları cihazda **AES-256-GCM** ile şifrelenir (Android'de `AndroidKeyStore`; Linux/macOS'ta `0600` POSIX izinli anahtar dosyası; Windows'ta kullanıcıya özel `LocalAppData`).
- Hassas değerler (`steamLoginSecure`, JWT'ler, `access_token`, `sessionid`, `shared_secret`, IPC başlıkları) günlüklerden otomatik olarak maskelenir.
- `MatchHub` yalnızca fazla/sahip olunan kart meta verisi ve takas token'ını bellekte (TTL süreli) tutar — hiçbir zaman parola veya oturum belirteci almaz.
