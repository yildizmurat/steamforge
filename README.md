# SteamForge (v3.0.0 — C# / .NET 10)

**Android**, **Windows**, **Linux** ve **başsız (headless) Raspberry Pi** için sıfırdan özgün C# ile yazılmış Steam yardımcı aracı (**.NET 10 LTS** + **SteamKit2 3.5.0** + **Avalonia UI 12.2.2**).

> Önceki Kotlin (`v2.0.0`) sürümü `kotlin-v2` dalında yedekli olarak saklanmaktadır. `main` dalındaki tüm uygulama kodu (eklenti SDK/ABI, 1:1 takas eşleştirici, kart düşürme motoru, SAM ayrıştırıcı, IPC sunucusu, MatchHub ve arayüz) yalnızca SteamForge'a aittir; üçüncü parti projelerden yalnızca işlev ve arayüz fikirleri esinlenilmiştir.

## Çözüm Yapısı
- `src/SteamForge.Sdk` — Sıfır bağımlılıklı kamuya açık **C# Eklenti ABI** sözleşmeleri.
- `src/SteamForge.Core` — `SteamKit2` istemcisi, çoklu bot, ASF kart düşürme motoru, 2FA/BGR, SAM, **1:1 Trade Matcher**, dinamik `AssemblyLoadContext` eklenti motoru, IPC sunucusu, istek listesi/FX, yayın izleyici ve droplar istemcisi.
- `src/SteamForge.UI` — Android, Windows ve Linux arasında paylaşılan **Avalonia 12** karanlık arayüzü (13 bölüm, geniş ekranda yan menü, mobilde alt çubuk + `Araçlar` ızgarası).
- `src/SteamForge.Desktop` — Windows & Linux masaüstü uygulaması (`--headless` bayrağını da destekler).
- `src/SteamForge.Headless` — Avalonia/Skia içermeyen, **Raspberry Pi (ARM64) ve Linux sunucular** için ultra hafif başsız çalıştırıcı.
- `src/SteamForge.MatchHub` — İsteğe bağlı **kendi barındırdığınız** 1:1 kart takas eşleştirme koordinasyon sunucusu.
- `src/SteamForge.Android` — Android APK (`com.steamidler.app`, `AndroidKeyStore` AES-256-GCM, `specialUse` ön plan servisi).
- `src/SteamForge.SamplePlugin` — C# eklenti ABI'sini doğrulayan örnek `.dll` eklentisi (`!ping`, `!farmstats`, özel HTTP uç noktası).
- `tests/SteamForge.Tests` — xUnit birim ve entegrasyon testleri.

## Başlıca Özellikler
1. **Kart Düşürme & Saat Kasma:** `Akıllı`, `Tekli`, `Çoklu`, `Hızlı Döngü` (`FastCycle`); 12 ASF `FarmingOrders` sıralaması; öncelik kuyruğu (`IdlePriorityQueueOnly`), 2 saat altı iade koruması (`IdleRefundableGames`), `GamesPlayedWhileIdle`, `CustomGamePlayedWhileIdle`, özel saat kasma başlığı, 32 oyuna kadar eşzamanlı çalışma, yeni envanter öğesi bildiriminde erken kontrol.
2. **Çoklu Bot & ASF Komut Konsolu:** Ayrı şifreli depolara sahip sınırsız bot, 35+ `!komut` (`!status`, `!sa`, `!farm`, `!pause`, `!play`, `!addlicense`, `!redeem`, `!bgr*`, `!2fa*`, `!bl*`, `!iq*`, `!match`, `!plugins`, `!exit` vb.), `.maFile` / manuel 2FA TOTP ve mobil onaylar, BGR CD anahtarı kuyruğu, booster açma, keşif kuyruğu.
3. **Kendi 1:1 Kart Takas Eşleştiricimiz (Trade Matcher + MatchHub):** Üçüncü parti SteamTradeMatcher yerine dışbükey `sum(count^2)` puanlamasıyla aynı oyun/tür/nadirlikte adil 1:1 takaslar:
   - Kendi çoklu botlarınız arası,
   - LAN / ZeroTier / Tailscale / WireGuard üzerinden bağlı SteamForge düğümleri arası (`/api/v1/match/listings`),
   - İsteğe bağlı kendi barındırdığınız **MatchHub** sunucusu (`docs/MATCHHUB.md`),
   - Gelen takas tekliflerini adalet kontrolüyle otomatik değerlendirme ve isteğe bağlı kabul/2FA onayı.
4. **Kendi C# Eklenti Sistemimiz (`SteamForge.Sdk`):** `AssemblyLoadContext` ile dinamik `.dll` yükleme/kaldırma/yeniden yükleme; `ICommandPlugin`, `IBotLifecyclePlugin`, `IFarmingPlugin`, `ITradePlugin`, `IMatchingPlugin`, `IHttpEndpointPlugin` (`/api/plugins/{id}/...`), `IConfigurablePlugin` ([docs/PLUGINS.md](docs/PLUGINS.md)).
5. **Steam Başarımları & İstatistikler (SAM tarzı):** Türkçe/İngilizce şema, gizli başarımlar, toplu aç/kilitle/tersine çevir/sıfırla, `INT`/`FLOAT`/`AVGRATE` istatistikleri. Sunucu korumalı (`permission != 0`) öğeler **salt okunur** korunur.
6. **İstek Listesi, Kur Çevirisi & Alarmlar:** Steam istek listesi eşitleme + manuel AppID, `TR` (MENA-USD) dahil bölge seçimi, yanında yerel kur (`TRY`, `USD`, `EUR`, `GBP`), hedef fiyat ve periyodik işletim sistemi bildirimi.
7. **Uzak Ağ, Raspberry Pi & VPN:** Sıfır bağımlılıklı HTTP/1.1 IPC (`1242`, ASF `POST /Api/Command` uyumlu), `127.0.0.1` dışı bağlantıda en az 6 karakterli parola zorunluluğu, UDP `12421` LAN keşfi, otomatik **ZeroTier / Tailscale / WireGuard / VPN** arayüz algılama, uzak SteamForge ayar düzenleyici ve günlük görüntüleyici ([docs/RASPBERRY_PI.md](docs/RASPBERRY_PI.md)).
8. **Düşük Veri Steam Yayını İzleyici:** Video çözmeden DASH manifesti, 30 sn `heartbeat` ve isteğe bağlı en düşük bit hızında tek 64 KB byte-range örneği.
9. **Twitch & Kick Dropları (Yalnızca Bilgilendirme):** `dropsalerts.com` (ETag `304` + hız sınırı önbelleği) ile aktif kampanyaları listeler ve sahip olduğunuz oyunlarla eşleştirir. **Otomatik izleme veya ödül alma yapılmaz.**

## Derleme (.NET 10 SDK)
```bash
dotnet test tests/SteamForge.Tests/SteamForge.Tests.csproj
dotnet build src/SteamForge.Desktop/SteamForge.Desktop.csproj -c Release
dotnet publish src/SteamForge.Headless/SteamForge.Headless.csproj -c Release -r linux-arm64 --self-contained -p:PublishSingleFile=true
dotnet publish src/SteamForge.MatchHub/SteamForge.MatchHub.csproj -c Release -r linux-x64 --self-contained -p:PublishSingleFile=true
dotnet build src/SteamForge.Android/SteamForge.Android.csproj -c Release
```
