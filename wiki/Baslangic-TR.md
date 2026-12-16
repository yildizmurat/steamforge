[🇬🇧 English](Getting-Started) · 🇹🇷 **Türkçe**

# Başlangıç & Kurulum

Bu rehber **SteamForge v3.0.0** sürümünü indirmeyi, doğrulama özetini (`SHA256SUMS.txt`) kontrol etmeyi, platformlara göre kurmayı, Steam'e ilk kez giriş yapmayı ve veri klasörlerini bulmayı anlatır.

## 1. Sürümü İndirin (`v3.0.0`)

Cihazınıza uygun hazır paketi [GitHub Releases](https://github.com/yildizmurat/steamforge/releases/tag/v3.0.0) sayfasından indirin:

| Platform / Görev | Dosya | Boyut (yakl.) | Notlar |
| :--- | :--- | :--- | :--- |
| **Android** (API 26+, çoklu-ABI) | `SteamForge-v3.0.0-android.apk` | ~70 MB | Android 8.0 ve üzeri; `targetSdk 36`. |
| **Windows x64** (Masaüstü GUI) | `SteamForge-v3.0.0-windows-x64.zip` | ~74 MB | Kendi kendine yeterli; ayrı `.NET` kurulumu gerekmez. |
| **Linux x64** (Masaüstü GUI) | `SteamForge-v3.0.0-linux-x64.tar.gz` | ~47 MB | Kendi kendine yeterli; X11 veya Wayland gerektirir. |
| **Raspberry Pi / ARM64** (Başsız) | `SteamForge-v3.0.0-headless-linux-arm64.tar.gz` | ~32 MB | Arayüz / Skia yok; 64-bit Raspberry Pi OS için ideal. |
| **Linux x64** (Başsız) | `SteamForge-v3.0.0-headless-linux-x64.tar.gz` | ~34 MB | Arayüz / Skia yok; VPS ve sunucular için ideal. |
| **Windows x64** (Başsız) | `SteamForge-v3.0.0-headless-windows-x64.zip` | ~34 MB | Yalnızca CLI ve IPC sunucusu. |
| **MatchHub** (ARM64 / Linux / Win) | `SteamForge-v3.0.0-matchhub-*.{tar.gz,zip}` | ~32–34 MB | İsteğe bağlı kendi barındıracağınız 1:1 takas sunucusu. |
| **Örnek C# Eklenti** | `SteamForge.SamplePlugin-v3.0.0.dll` | ~17 KB | `<data-dir>/plugins/` klasörüne bırakın. |
| **Doğrulama Özetleri** | `SHA256SUMS.txt` | ~1 KB | Çalıştırmadan önce indirdiğiniz dosyayı doğrulayın. |

### `SHA256SUMS.txt` Doğrulama

**Linux / macOS:**
```bash
sha256sum -c SHA256SUMS.txt --ignore-missing
```

**Windows (PowerShell):**
```powershell
Get-FileHash .\SteamForge-v3.0.0-windows-x64.zip -Algorithm SHA256
```
Çıkan özeti `SHA256SUMS.txt` içindeki ilgili satırla karşılaştırın.

## 2. Platform Kurulumu

### Android
1. `SteamForge-v3.0.0-android.apk` dosyasını telefonunuza indirin.
2. İstenirse tarayıcınız veya dosya yöneticiniz için bilinmeyen uygulamalardan yükleme izni verin ve APK'yı kurun.
3. Android 13+ (API 33+) cihazlarda ön plan servis bildirimi ve istek listesi indirim alarmları için bildirim iznini onaylayın.
4. Uzun oturumlar için Android ayarlarından **SteamForge**'u agresif pil optimizasyonundan hariç tutabilir ve gerekirse uygulama ayarlarından **Uyandırma Kilidi (`KeepWakeLock`)** seçeneğini açabilirsiniz.

> **`v1.x` / `v2.0` (Kotlin) sürümünden yükseltme:** Paket kimliği (`com.steamidler.app`) aynı olsa da `.NET Android` debug APK'sı önceki Gradle sürümünden farklı bir debug anahtarıyla imzalanmıştır. `v3.0.0` kurmadan önce eski debug APK'sını kaldırın (veya kendi release `keystore` dosyanızla imzalayın).

### Windows x64
1. `SteamForge-v3.0.0-windows-x64.zip` arşivini `SteamForge` gibi bir klasöre çıkarın.
2. Masaüstü arayüzü için `SteamForge.exe` dosyasını çalıştırın (CLI/IPC modu için `SteamForge.exe --headless` veya ayrı `SteamForge-v3.0.0-headless-windows-x64.zip` paketini kullanabilirsiniz).

### Linux x64 (Masaüstü)
```bash
mkdir -p ~/steamforge && tar -xzf SteamForge-v3.0.0-linux-x64.tar.gz -C ~/steamforge
cd ~/steamforge
./SteamForge
```

### Raspberry Pi / Linux Sunucu (Başsız)
```bash
mkdir -p ~/steamforge && tar -xzf SteamForge-v3.0.0-headless-linux-arm64.tar.gz -C ~/steamforge
cd ~/steamforge
export STEAMFORGE_IPC_PASSWORD="guclu-bir-parola-secin"
./steamforge-headless --ipc-host=0.0.0.0 --ipc-port=1242 --lan-discovery
```
Tam `systemd` servisi ve ZeroTier/Tailscale kurulumu için [Uzak Ağ, Raspberry Pi & VPN](Uzak-Ag-ve-Raspberry-Pi-TR) rehberine bakın.

## 3. İlk Giriş

SteamForge, Steam'e **SteamKit2**'nin modern kimlik doğrulama akışıyla bağlanır. İki yöntem desteklenir:

1. **Kullanıcı Adı ve Parola:** Steam hesap adınızı ve parolanızı girin; ardından Steam'in istediği doğrulamayı tamamlayın (Steam Guard Mobil Uygulama onayı, 5 karakterli cihaz kodu veya e-posta kodu).
2. **QR Kod:** QR ile girişi seçin ve kodu doğrudan resmi Steam mobil uygulamasıyla okutun.

Steam parolanız **hiçbir zaman** diske kaydedilmez. **Oturumu Hatırla (`RememberSession = true`)** açıkken yalnızca Steam'in `refreshToken` değeri şifrelenerek saklanır; sonraki açılışlarda otomatik bağlanır.

> **İpucu:** Kısıtlı ağlarda ham TCP yerine WebSocket üzerinden bağlanmak için **Ayarlar**'dan `ProtocolPreference` seçeneğini `Auto` yerine `WebSocket` yapabilirsiniz.

## 4. Veri Klasörleri ve Dosyalar

Varsayılan olarak (`FilePermissions.ResolveDefaultDataDir`) SteamForge ayarları, şifreli oturumları ve eklentileri şu klasörde tutar:

| Platform | Varsayılan Veri Klasörü |
| :--- | :--- |
| **Windows** | `%LOCALAPPDATA%\SteamForge` |
| **Linux** | `$XDG_CONFIG_HOME/steamforge` (veya `~/.config/steamforge`) |
| **macOS** | `~/Library/Application Support/SteamForge` |
| **Android** | Uygulamaya özel `FilesDir` + `SharedPreferences` (`steam_idler_secure_prefs`, `steam_idler_settings_prefs`) |

Masaüstü ve Başsız sürümlerde `--data-dir=<yol>` ile bu klasörü değiştirebilirsiniz. `<data-dir>` içindeki dosyalar:
- `session.json` — AES-256-GCM ile şifrelenmiş yenileme belirteçleri, 2FA sırları, BGR anahtarları ve IPC/MatchHub parolaları.
- `session.key` — 256-bit rastgele yerel şifreleme anahtarı (Linux/macOS'ta `0600` dosya, `0700` klasör izinli).
- `settings.json` — Bot bazlı tercihler, öncelik kuyrukları, kara listeler, istek listesi öğeleri ve eklenti açık/kapalı durumları.
- `plugins/` — Derlenmiş `.NET 10` eklenti `.dll` dosyalarını buraya bırakın.

## 5. Sonraki Adımlar
- Kart düşürmeye veya saat kasmaya başlayın: [Kart Düşürme & Saat Kasma](Kart-Dusurme-ve-Saat-Kasma-TR)
- Ek Steam hesapları ekleyin ve `!komut` çalıştırın: [Komutlar, Çoklu Bot, 2FA & BGR](Komutlar-ve-Coklu-Bot-TR)
- Fazla kartlarınızı kendi botlarınızla veya arkadaşlarınızla 1:1 takas edin: [1:1 Takas Eşleştirici & MatchHub](Takas-Eslestirici-ve-MatchHub-TR)
