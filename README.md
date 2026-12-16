# SteamForge

**Android**, **Windows**, **Linux** ve **başsız (headless) Raspberry Pi** için kapsamlı yerel Steam yardımcı aracı (Kotlin + Jetpack Compose / Compose Multiplatform + JavaSteam `1.8.0`).

## İndirme
Hazır derlenmiş paketleri [Releases](https://github.com/yildizmurat/steamforge/releases) sayfasından indirebilirsiniz:
- **Android:** `SteamForge-v<sürüm>-android.apk` (Android 8.0 / API 26+)
- **Windows:** `SteamForge-v<sürüm>-windows-x64.msi` (kurulum, yönetici izni gerektirmez) ve `SteamForge-v<sürüm>-windows-x64.zip` (taşınabilir, JRE dahil)
- **Linux:** `steamforge_<sürüm>_amd64.deb` (Debian/Ubuntu) ve `SteamForge-v<sürüm>-linux-x64.tar.gz` (taşınabilir, JRE dahil)

## Özellikler (`v2.0.0`)

### Kart Düşürme & Saat Kasma (ASF / Idle Master Extended / Steam-Card-Farmer)
- **4 Strateji:** `Akıllı` (eşik altı oyunları 32'ye kadar toplu ısıtır, eşik üstünü tekli düşürür), `Tekli`, `Çoklu` ve `Hızlı Döngü` (`FAST_CYCLE` — kart düşüşünü tetiklemek için kısa kapat/aç döngüsü).
- **12 ASF Sıralama Kuralı (`FarmingOrders`):** Süre, kalan kart, ad, AppID, rozet seviyesi (artan/azalan), rastgele ve sırasız.
- **Öncelik Kuyruğu & Kara Liste:** `!iqadd` / `!iqrm` (öncelik), `IdlePriorityQueueOnly`, `!bladd` / `!blrm` (kara liste), `IdleRefundableGames` (2 saat altı oyunları atlama) ve `IgnoreClientStatus`.
- **Saat Kasma & Özel Oyun Başlığı:** Doğrudan Steam CM üzerinden kütüphane çekme, 32 oyuna kadar eşzamanlı çalışma, hedef süre, canlı liste güncelleme, `GamesPlayedWhileIdle`, `CustomGamePlayedWhileIdle` ve özel saat kasma başlığı.
- **Otomasyon:** Girişte otomatik kart kasma (`AutoFarmOnLogin` + gecikme), bitince kapatma (`ShutdownOnFarmingFinished`), başka cihazda oyun açılınca duraklatma/devam etme, bağlantı kopmasında exponential backoff ile yeniden bağlanma.

### Çoklu Bot & ArchiSteamFarm (ASF) Araçları
- **Çoklu Hesap:** Ayrı şifreli oturum ve ayar depolarıyla sınırsız bot profili (`main` profili mevcut `v1.x` oturumlarını korur).
- **ASF Komut Konsolu:** `!help`, `!status`, `!sa`, `!bots`, `!start`, `!stop`, `!restart`, `!farm`, `!pause`, `!pause~`, `!resume`, `!play`, `!reset`, `!addlicense`, `!redeem`, `!bgr`, `!bgradd`, `!bgrstart`, `!bgrstop`, `!bgrclear`, `!owns`, `!2fa`, `!2faok`, `!2fano`, `!balance`, `!points`, `!bl`, `!bladd`, `!blrm`, `!iq`, `!iqadd`, `!iqrm`, `!nick`, `!unpack`, `!explore`, `!loot`, `!trades`, `!stats`, `!version`, `!exit`.
- **Steam Guard 2FA & Onaylar:** `.maFile` veya manuel `shared_secret` / `identity_secret` içe aktarma (şifreli saklanır), otomatik giriş kodu üretimi, mobil takas/pazar onaylarını listeleme ve kabul/iptal.
- **BGR (Background Games Redeemer) & Ücretsiz Lisans:** Şifreli CD anahtarı kuyruğu, hız limitli sırayla etkinleştirme ve `!addlicense` ile ücretsiz lisans ekleme.
- **Takas & Envanter:** Gelen takas teklifleri, isteğe bağlı (varsayılan kapalı) hediye takas otomatik kabul (`AutoAcceptDonations`), hızlandırma paketi (`booster`) açma, keşif kuyruğu tarama, cüzdan ve Steam Puanı görüntüleme.
- *Not:* ASF'nin C# eklenti ABI'si veya üçüncü parti SteamTradeMatcher otomatik 1:1 bot-bot kart takas ağı yerine, mevcut bir **ArchiSteamFarm** sunucusunu doğrudan IPC üzerinden uzaktan yönetme desteği sunulur.

### Steam Başarımları & İstatistikler (SAM Tarzı)
- `SteamUserStats` üzerinden başarım şeması ve istatistikleri (Türkçe/İngilizce yerelleştirme) yükleme.
- Gizli başarımları açma/gizleme, arama/filtreleme, toplu işaretleme ve `ClientStoreUserStats2` ile kaydetme/sıfırlama.
- Sunucu korumalı (`permission != 0`) başarımlar ve istatistikler açıkça **salt okunur** olarak işaretlenir ve korunur.

### İstek Listesi, Kur Çevirisi & Fiyat Alarmları
- Steam istek listesini eşitleme (`IWishlistService` + `IStoreBrowseService`) veya manuel AppID ekleme.
- Bölge/para birimi seçimi (`TR` MENA-USD dahil) ve Steam fiyatının yanında seçilen yerel kur karşılığı (`TRY`, `USD`, `EUR`, `GBP` — `open.er-api.com` + `frankfurter.app` yedekli).
- Oyun başına hedef fiyat belirleme ve arka planda periyodik indirim/hedef fiyat kontrolü ile işletim sistemi bildirimi.

### Yerel Ağ / Uzak Kontrol, Raspberry Pi & VPN (ZeroTier / Tailscale / WireGuard)
- Yerleşik hafif HTTP/1.1 + JSON IPC sunucusu (varsayılan port `1242`, ASF `POST /Api/Command` + `Authentication` uyumlu).
- `127.0.0.1` dışına bağlanırken en az **6 karakterli parola** zorunluluğu (sabit zamanlı karşılaştırma, joker CORS yok).
- UDP `12421` LAN cihaz keşfi, otomatik **ZeroTier** (`zt*`), **Tailscale** (`tailscale*` / `100.64.0.0/10`), **WireGuard** (`wg*`) ve `tun*`/`tap*` VPN arayüz algılama.
- Uzak SteamForge düğümlerine (ör. Raspberry Pi) komut gönderme, son günlükleri görme ve **ayarlarını doğrudan arayüzden düzenleme**; ayrıca mevcut **ArchiSteamFarm** IPC sunucularını yönetme.
- X11/Wayland gerektirmeyen `--headless` CLI/sunucu modu ve örnek `systemd` servisi için [docs/RASPBERRY_PI.md](docs/RASPBERRY_PI.md) dosyasına bakın.

### Düşük Veri Steam Yayını İzleyici
- Video çözmeden yalnızca Steam DASH manifesti, 30 sn `heartbeat` ve isteğe bağlı en düşük bit hızındaki tek küçük byte-range parçasıyla yayın takibi; canlı veri tüketimi sayacı ve yayın dizini.

### Twitch & Kick Dropları (Yalnızca Bilgilendirme)
- Aktif Twitch ve Kick drop kampanyalarını listeleme, sahip olduğunuz Steam oyunlarıyla eşleştirme (`dropsalerts.com`, ETag `304` + hız limiti koruması).
- *Yalnızca bilgilendirme amaçlıdır — Twitch veya Kick üzerinde otomatik izleme ya da ödül alma yapılmaz.*

### Güvenlik
- Steam şifreniz hiçbir zaman saklanmaz. Yalnızca yenileme belirteci (`refreshToken`), 2FA sırları, BGR anahtarları ve IPC parolaları cihazda AES-256-GCM ile şifrelenir (**Android:** `AndroidKeyStore`; **Windows/Linux:** sahip-özel anahtar dosyası).

## Proje Yapısı
- `:core` — Saf JVM Steam protokolü, çoklu bot/ASF motoru, SAM ayrıştırıcı, istek listesi/FX/yayın/drop istemcileri, IPC sunucusu ve kontrolcü.
- `shared-ui` — Android ve masaüstü arasında paylaşılan Compose Material 3 ekranları.
- `:app` — Android uygulaması (`AndroidKeyStore`, ön plan servisi, bildirim kanalları, `MainActivity`).
- `:desktop` — Windows ve Linux Compose Multiplatform masaüstü uygulaması, `--headless` modu ve `jpackage` paketleme yapılandırması.

## Kaynaktan Derleme (JDK 17)
```powershell
# Tüm testler ve Android lint
.\gradlew.bat :core:test :desktop:test :app:testDebugUnitTest :app:lintDebug

# Android APK (Android SDK gerekir)
.\gradlew.bat :app:assembleRelease :app:assembleDebug

# Masaüstü taşınabilir paket (çalıştırılan işletim sistemi için)
.\gradlew.bat :desktop:createDistributable

# Windows MSI (WiX 3 gerekir) / Linux DEB (Linux üzerinde dpkg-deb/fakeroot gerekir)
.\gradlew.bat :desktop:packageMsi
./gradlew :desktop:packageDeb
```

> **Not:** `app-release.apk` telefona doğrudan yüklenebilmesi (`sideload`) için geliştirici debug anahtarıyla imzalanmıştır; mağaza dağıtımı için kendi `keystore` dosyanızı tanımlayın. `v*` etiketi push edildiğinde `.github/workflows/release.yml` Android, Windows ve Linux paketlerini otomatik derler.
