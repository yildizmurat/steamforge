🇬🇧 **English** · [🇹🇷 Türkçe (Ana Sayfa)](Home-TR)

# Welcome to the SteamForge Wiki

**SteamForge** (`v3.0.0`) is a clean-room, cross-platform Steam companion written from scratch in **C# (.NET 10 LTS)**, **SteamKit2 3.5.0**, and **Avalonia UI 12.2.2**. It runs on **Android**, **Windows**, **Linux**, and headless **Raspberry Pi (ARM64)**.

> **Turkish speakers / Türkçe okuyucular:** Tüm rehberlerin eksiksiz Türkçe sürümlerine [Ana Sayfa (TR)](Home-TR) üzerinden veya sağdaki kenar çubuğundan ulaşabilirsiniz.

## Documentation Index

### 🇬🇧 English Guides
| Guide | What it covers |
| :--- | :--- |
| [Getting Started](Getting-Started) | Release downloads, first sign-in (credentials / QR / 2FA), data directories, and Android upgrade notes. |
| [Card Farming & Hour Boosting](Card-Farming-and-Hour-Boosting) | 4 farming strategies, 12 `FarmingOrders`, priority queue, blacklist, refund protection, and 32-game boosting. |
| [Commands, Multi-Bot, 2FA & BGR](Commands-and-Multi-Bot) | Isolated multi-bot profiles, targeting (`ASF` / `*`), 35+ `!commands`, `.maFile` TOTP/confirmations, and BGR key queue. |
| [1:1 Trade Matcher & MatchHub](Trade-Matcher-and-MatchHub) | Convex `sum(count^2)` fairness scoring, 4 match sources, safety defaults, and self-hosting `SteamForge.MatchHub`. |
| [Plugin Development (C# SDK)](Plugin-Development) | `SteamForge.Sdk` (`PluginAbi v1.0.0`), `AssemblyLoadContext`, 7 extension interfaces, project template, and sample plugin. |
| [Remote Control, Raspberry Pi & VPN](Remote-Control-and-Raspberry-Pi) | HTTP/1.1 IPC server (port `1242`), ASF-compatible `/Api/Command`, UDP `12421` discovery, ZeroTier/Tailscale/WireGuard, and `systemd`. |
| [Achievements, Wishlist, Broadcast & Drops](Achievements-Wishlist-Broadcast-Drops) | SAM-style achievements/stats, multi-currency wishlist alerts, low-bandwidth broadcasts, and informational-only Twitch/Kick drops. |
| [Building & Security](Building-and-Security) | Building from source with `.NET 10`, AES-256-GCM storage, log redaction, external endpoints, `kotlin-v2` branch, and FAQ. |

### 🇹🇷 Türkçe Rehberler
| Rehber | İçerik |
| :--- | :--- |
| [Başlangıç & Kurulum](Baslangic-TR) | İndirme paketleri, ilk giriş (parola / QR / 2FA), veri klasörleri ve Android yükseltme notları. |
| [Kart Düşürme & Saat Kasma](Kart-Dusurme-ve-Saat-Kasma-TR) | 4 strateji, 12 `FarmingOrders`, öncelik kuyruğu, kara liste, iade koruması ve 32 oyunluk saat kasma. |
| [Komutlar, Çoklu Bot, 2FA & BGR](Komutlar-ve-Coklu-Bot-TR) | Yalıtılmış çoklu bot profilleri, hedefleme (`ASF` / `*`), 35+ `!komut`, `.maFile` TOTP/onayları ve BGR anahtar kuyruğu. |
| [1:1 Takas Eşleştirici & MatchHub](Takas-Eslestirici-ve-MatchHub-TR) | Dışbükey `sum(count^2)` adalet puanlaması, 4 kaynak, güvenlik varsayılanları ve kendi `SteamForge.MatchHub` sunucun. |
| [Eklenti Geliştirme (C# SDK)](Eklenti-Gelistirme-TR) | `SteamForge.Sdk` (`PluginAbi v1.0.0`), `AssemblyLoadContext`, 7 eklenti arayüzü, proje şablonu ve örnek eklenti. |
| [Uzak Ağ, Raspberry Pi & VPN](Uzak-Ag-ve-Raspberry-Pi-TR) | HTTP/1.1 IPC sunucusu (port `1242`), ASF uyumlu `/Api/Command`, UDP `12421` keşfi, ZeroTier/Tailscale/WireGuard ve `systemd`. |
| [Başarımlar, İstek, Yayın & Droplar](Basarimlar-Istek-Yayin-Droplar-TR) | SAM tarzı başarım/istatistik, çoklu kur istek listesi alarmları, düşük veri yayın ve yalnızca bilgilendirme amaçlı droplar. |
| [Derleme & Güvenlik](Derleme-ve-Guvenlik-TR) | `.NET 10` ile kaynaktan derleme, AES-256-GCM şifreleme, günlük maskeleme, dış uç noktalar, `kotlin-v2` ve SSS. |

## Architecture Overview

```mermaid
flowchart LR
  SDK["SteamForge.Sdk (Plugin ABI v1.0.0)"]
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

## Solution Projects
| Project | Purpose |
| :--- | :--- |
| `src/SteamForge.Sdk` | Public C# plugin contract assembly (`PluginAbi v1.0.0`). |
| `src/SteamForge.Core` | Shared headless engine: SteamKit2, farming, commands, matcher, plugins, IPC, web clients, and storage. |
| `src/SteamForge.UI` | Cross-platform Avalonia 12 user interface shared by Desktop and Android. |
| `src/SteamForge.Desktop` | Windows and Linux GUI executable (also supports `--headless`). |
| `src/SteamForge.Android` | Android APK (`com.steamidler.app`, API 26+, `targetSdk 36`) with foreground service and `AndroidKeyStore`. |
| `src/SteamForge.Headless` | Zero-UI / zero-Skia CLI & IPC binary for Raspberry Pi (`linux-arm64`) and servers. |
| `src/SteamForge.MatchHub` | Optional self-hosted 1:1 trade matching coordinator server (default port `12430`). |
| `src/SteamForge.SamplePlugin` | Reference C# plugin adding `!ping`, `!farmstats`, and `GET /api/plugins/com.steamforge.sample/stats`. |
| `tests/SteamForge.Tests` | xUnit test suite covering core logic, achievements, matcher fairness, plugins, IPC, and web clients. |

## Originality & Legacy Branch
All application source code on `main` (`v3.0.0+`) is authored from scratch in C# using standard open-source NuGet packages for protocol and UI plumbing. Workflows and features are inspired by ArchiSteamFarm, Idle Master Extended, Steam-Card-Farmer, and SteamAchievementManager without copying their source code.

The earlier Kotlin (`v2.0.0`) codebase remains preserved on the [`kotlin-v2`](https://github.com/yildizmurat/steamforge/tree/kotlin-v2) branch.
