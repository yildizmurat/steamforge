# SteamForge

Steam hesabınızdaki sahip olduğunuz oyunlarda **koleksiyon kartı düşürmek** ve **oyun saati kasmak** için **Android**, **Windows** ve **Linux** destekli yerel uygulama (Kotlin + Jetpack Compose / Compose Multiplatform + JavaSteam `1.8.0`).

## İndirme
Hazır derlenmiş paketleri [Releases](https://github.com/yildizmurat/steamforge/releases) sayfasından indirebilirsiniz:
- **Android:** `SteamForge-v<sürüm>-android.apk` (Android 8.0 / API 26+)
- **Windows:** `SteamForge-v<sürüm>-windows-x64.msi` (kurulum, yönetici izni gerektirmez) ve `SteamForge-v<sürüm>-windows-x64.zip` (taşınabilir, JRE dahil)
- **Linux:** `steamforge_<sürüm>_amd64.deb` (Debian/Ubuntu) ve `SteamForge-v<sürüm>-linux-x64.tar.gz` (taşınabilir, JRE dahil)

## Özellikler
- **Modern Steam Girişi:** Kullanıcı adı/şifre (Steam Guard mobil onay, 2FA 5 haneli kod, e-posta kodu) ve **QR kod** ile giriş.
- **Şifreli Oturum:** Şifreniz hiçbir zaman saklanmaz. Yalnızca *"Oturumu hatırla"* seçiliyse yenileme belirteci (`refreshToken`) şu şekilde şifrelenerek cihazda tutulur:
  - **Android:** `AndroidKeyStore` (AES-256-GCM)
  - **Windows / Linux:** AES-256-GCM ve yalnızca mevcut kullanıcıya açık anahtar dosyası (Linux'ta `0600` POSIX, Windows'ta sahip-özel ACL; `%LOCALAPPDATA%\SteamForge` / `~/.config/steamforge`)
- **Kart Düşürme:**
  - `Akıllı` (eşik üstü oyunları tekli düşürür, eşik altı oyunları 32'ye kadar toplu ısıtır), `Tekli` ve `Çoklu` stratejileri.
  - `/my/badges` ve `/my/gamecards/{appId}` uç noktaları, dil bağımsız (Türkçe dahil) kart hakkı ayrıştırma.
  - Ayarlanabilir eşik süresi (varsayılan 2 saat), kontrol aralığı (varsayılan 15 dk), yeni envanter öğesi bildiriminde erken kontrol ve iade edilecek oyunları hariç tutma.
- **Saat Kasma:**
  - Steam kütüphanenizi doğrudan CM bağlantısı üzerinden yükler (Web API anahtarı gerekmez).
  - Arama, sıralama, manuel AppID ekleme, aynı anda en fazla **32 oyun** seçimi ve hedef süre (otomatik durdurma).
  - Aktif oturumun sayacını sıfırlamadan canlı oyun listesi güncelleme.
- **Arka Plan & Otomasyon:**
  - Android'de `specialUse` ön plan servisi (kalıcı bildirimde Duraklat/Devam Et ve Durdur butonları).
  - Başka cihazda oyun açılınca otomatik duraklatma / kapanınca devam ettirme ve başka istemcide açık oyun uyarısı.
  - Bağlantı kopmasında artan bekleme süresiyle (exponential backoff) yeniden bağlanma.
  - Profil durumu seçimi (`Çevrimiçi` varsayılan, `Uzakta`, `Görünmez`, `Çevrimdışı`), sunucudan dönen canlı *"oynuyor"* doğrulaması ve günlüğü kopyalama/filtreleme.
  - Masaüstünde geniş ekrana uyumlu sol gezinme çubuğu (`NavigationRail`), dinamik pencere başlığı ve aktif oturum varken çıkış onayı.

## Proje Yapısı
- `:core` — Saf JVM Steam protokolü, rozet ayrıştırıcı, kart planlayıcı, depolama arayüzleri ve durum kontrolcüsü.
- `shared-ui` — Android ve masaüstü arasında paylaşılan Compose Material 3 ekranları ve bileşenleri.
- `:app` — Android uygulaması (`AndroidKeyStore`, ön plan servisi, `MainActivity`).
- `:desktop` — Windows ve Linux Compose Multiplatform masaüstü uygulaması ve `jpackage` paketleme yapılandırması.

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
