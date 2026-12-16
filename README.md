# Steam Idler (Android)

Steam hesabınızdaki sahip olduğunuz oyunlarda **koleksiyon kartı düşürmek** ve **oyun saati kasmak** için Kotlin + Jetpack Compose + JavaSteam (`1.8.0`) ile yazılmış yerel Android uygulamasıdır.

## Özellikler
- **Modern Steam Girişi**: Kullanıcı adı/şifre (Steam Guard Mobil Onay, 2FA 5 haneli kod, E-posta kodu) ve **QR kod** ile giriş.
- **Şifreli Oturum**: Şifre saklanmaz; yalnızca "Oturumu hatırla" seçiliyse yenileme belirteci (`refreshToken`) `AndroidKeyStore` (AES-256-GCM) ile şifrelenerek cihazda tutulur.
- **Kart Düşürme**:
  - `Akıllı` (eşik üstü oyunları tekli düşürür, eşik altı oyunları 32'ye kadar toplu ısıtır), `Tekli` ve `Çoklu` stratejileri.
  - Ayarlanabilir eşik süresi (varsayılan 2 saat) ve kontrol aralığı (varsayılan 15 dk).
  - Yeni envanter öğesi bildiriminde erken (debounce'lu) tek sayfa kart kontrolü.
  - İade etmeyi düşündüğünüz oyunları tek dokunuşla hariç tutma.
- **Saat Kasma**:
  - Steam kütüphanenizi doğrudan CM bağlantısı üzerinden yükler (Web API anahtarı gerekmez).
  - Arama, sıralama, manuel AppID ekleme, aynı anda en fazla **32 oyun** seçimi ve hedef süre (otomatik durdurma).
  - Aktif oturumun sayacını sıfırlamadan canlı oyun listesi güncelleme.
- **Arka Plan & Otomasyon**:
  - `specialUse` ön plan servisi (kalıcı bildirimde Duraklat/Devam Et ve Durdur butonları).
  - Başka cihazda oyun açılınca otomatik duraklatma / kapanınca devam ettirme.
  - Bağlantı kopmasında artan bekleme süresiyle (exponential backoff) yeniden bağlanma.
  - Profil durumu seçimi (`Çevrimiçi` varsayılan, `Uzakta`, `Görünmez`, `Çevrimdışı`), sunucudan dönen canlı "oynuyor" doğrulaması ve günlüğü kopyalama/filtreleme.

## Derleme
```powershell
.\gradlew.bat testDebugUnitTest lintDebug assembleDebug assembleRelease
```

Üretilen APK dosyaları:
- `app/build/outputs/apk/release/app-release.apk` (doğrudan yüklenebilir debug anahtarı ile imzalı sürüm APK'sı)
- `app/build/outputs/apk/debug/app-debug.apk` (hata ayıklama APK'sı)

> **Not:** `app-release.apk` telefona doğrudan yüklenebilmesi (`sideload`) için geliştirici debug anahtarıyla imzalanmıştır; mağaza dağıtımı için kendi `keystore` dosyanızı tanımlayın.
