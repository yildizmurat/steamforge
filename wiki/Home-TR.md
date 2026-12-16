[🇬🇧 English (Home)](Home) · 🇹🇷 **Türkçe**

# SteamForge Wiki'ye Hoş Geldiniz

**SteamForge** (`v3.0.0`), **C# (.NET 10 LTS)**, **SteamKit2 3.5.0** ve **Avalonia UI 12.2.2** kullanılarak sıfırdan özgün olarak yazılmış çoklu platform bir Steam yardımcı uygulamasıdır. **Android**, **Windows**, **Linux** ve başsız **Raspberry Pi (ARM64)** üzerinde çalışır.

## Türkçe Dokümantasyon Dizini

| Rehber | Ne Anlatır? |
| :--- | :--- |
| [Başlangıç & Kurulum](Baslangic-TR) | Sürüm indirmeleri, ilk giriş (kullanıcı adı-parola / QR / 2FA), veri klasörleri ve Android yükseltme notu. |
| [Kart Düşürme & Saat Kasma](Kart-Dusurme-ve-Saat-Kasma-TR) | 4 strateji (`Smart`, `Solo`, `Multi`, `FastCycle`), 12 sıralama (`FarmingOrders`), öncelik kuyruğu, kara liste, iade koruması ve 32 oyunluk saat kasma. |
| [Komutlar, Çoklu Bot, 2FA & BGR](Komutlar-ve-Coklu-Bot-TR) | Ayrı şifreli çoklu botlar, hedefleme (`ASF` / `*`), 35+ `!komut`, `.maFile` TOTP/mobil onaylar ve BGR CD anahtarı kuyruğu. |
| [1:1 Takas Eşleştirici & MatchHub](Takas-Eslestirici-ve-MatchHub-TR) | Dışbükey `sum(count^2)` adalet puanlaması, 4 kaynak, varsayılan güvenlik ayarları ve kendi `SteamForge.MatchHub` sunucun. |
| [Eklenti Geliştirme (C# SDK)](Eklenti-Gelistirme-TR) | `SteamForge.Sdk` (`PluginAbi v1.0.0`), `AssemblyLoadContext`, 7 eklenti arayüzü, `.csproj` şablonu ve örnek eklenti. |
| [Uzak Ağ, Raspberry Pi & VPN](Uzak-Ag-ve-Raspberry-Pi-TR) | HTTP/1.1 IPC sunucusu (port `1242`), ASF uyumlu `/Api/Command`, UDP `12421` keşfi, ZeroTier/Tailscale/WireGuard ve `systemd`. |
| [Başarımlar, İstek, Yayın & Droplar](Basarimlar-Istek-Yayin-Droplar-TR) | SAM tarzı başarım/istatistik, yerel kur çevirili istek listesi alarmları, düşük veri yayın ve yalnızca bilgilendirme amaçlı droplar. |
| [Derleme & Güvenlik](Derleme-ve-Guvenlik-TR) | `.NET 10` ile kaynaktan derleme, AES-256-GCM şifreleme, günlük maskeleme, dış uç noktalar, `kotlin-v2` dalı ve SSS. |

## Mimari Genel Bakış

```mermaid
flowchart LR
  SDK["SteamForge.Sdk (Eklenti ABI v1.0.0)"]
  CORE["SteamForge.Core (.NET 10 + SteamKit2)"]
  UI["SteamForge.UI (Avalonia 12)"]
  DESK["SteamForge.Desktop (Win / Linux)"]
  AND["SteamForge.Android (APK)"]
  HEAD["SteamForge.Headless (RPi / Sunucu)"]
  HUB["SteamForge.MatchHub (1:1 Sunucu)"]
  PLUG["*.dll Eklentiler (ALC)"]

  SDK --> CORE
  SDK -.-> PLUG
  PLUG -.-> CORE
  CORE --> UI
  UI --> DESK
  UI --> AND
  CORE --> HEAD
  CORE --> HUB
```

## Çözümdeki Projeler
| Proje | Görev |
| :--- | :--- |
| `src/SteamForge.Sdk` | Genel C# eklenti sözleşme kütüphanesi (`PluginAbi v1.0.0`). |
| `src/SteamForge.Core` | Ortak çekirdek motor: SteamKit2, kart/saat kasma, komutlar, eşleştirici, eklentiler, IPC, web istemcileri ve depolama. |
| `src/SteamForge.UI` | Masaüstü ve Android tarafından paylaşılan Avalonia 12 arayüzü. |
| `src/SteamForge.Desktop` | Windows ve Linux masaüstü uygulaması (`--headless` bayrağını da destekler). |
| `src/SteamForge.Android` | Android APK (`com.steamidler.app`, API 26+, `targetSdk 36`); ön plan servisi ve `AndroidKeyStore` ile. |
| `src/SteamForge.Headless` | Raspberry Pi (`linux-arm64`) ve sunucular için arayüzsüz / Skia'sız CLI ve IPC ikilisi. |
| `src/SteamForge.MatchHub` | İsteğe bağlı kendi barındıracağınız 1:1 takas koordinasyon sunucusu (varsayılan port `12430`). |
| `src/SteamForge.SamplePlugin` | `!ping`, `!farmstats` ve `GET /api/plugins/com.steamforge.sample/stats` ekleyen örnek C# eklentisi. |
| `tests/SteamForge.Tests` | Çekirdek motor, başarımlar, eşleştirici adaleti, eklentiler, IPC ve web istemcilerini doğrulayan xUnit testleri. |

## Özgünlük & Eski Dal
`main` dalındaki (`v3.0.0+`) tüm uygulama kaynak kodu sıfırdan C# ile yazılmıştır; yalnızca protokol ve arayüz için standart açık kaynak NuGet paketleri kullanılır. Özellik ve iş akışı fikirleri ArchiSteamFarm, Idle Master Extended, Steam-Card-Farmer ve SteamAchievementManager projelerinden esinlenilmiştir; kaynak kodu kopyalanmamıştır.

Önceki Kotlin (`v2.0.0`) sürümü [`kotlin-v2`](https://github.com/yildizmurat/steamforge/tree/kotlin-v2) dalında saklanmaktadır.
