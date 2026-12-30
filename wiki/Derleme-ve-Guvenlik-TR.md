[🇬🇧 English](Building-and-Security) · 🇹🇷 **Türkçe**

# Derleme & Güvenlik

Bu sayfa **SteamForge**'u tüm desteklenen platformlar için kaynaktan derlemeyi, şifreleme ve gizlilik mimarisini, uygulamanın eriştiği tüm dış ağ uç noktalarını ve sık sorulan soruları (SSS) kapsar.

---

## 1. Kaynaktan Derleme

### Gereksinimler
- **`.NET 10 SDK`** (`.NET 10.0.405` LTS ile test edilmiştir).
- **Yalnızca Android APK derlemeleri için:**
  - `.NET` Android iş yükü: `dotnet workload install android`
  - **JDK 17**
  - **Android SDK** (`platforms;android-36` ve `build-tools;36.0.0`)

### Klonlama
```bash
git clone https://github.com/yildizmurat/steamforge.git
cd steamforge
```

### Testleri Çalıştırma
```bash
dotnet test tests/SteamForge.Tests/SteamForge.Tests.csproj -c Release
```

### Masaüstü Arayüzünü Derleme (Windows / Linux)
```bash
dotnet build src/SteamForge.Desktop/SteamForge.Desktop.csproj -c Release

# Kendi kendine yeterli yayın örnekleri:
dotnet publish src/SteamForge.Desktop/SteamForge.Desktop.csproj -c Release -r win-x64 --self-contained -o publish/win-x64
dotnet publish src/SteamForge.Desktop/SteamForge.Desktop.csproj -c Release -r linux-x64 --self-contained -o publish/linux-x64
```

### Raspberry Pi İçin Başsız Çapraz Yayın (`linux-arm64`)
```bash
dotnet publish src/SteamForge.Headless/SteamForge.Headless.csproj -c Release -r linux-arm64 --self-contained -p:PublishSingleFile=true -o publish/headless-arm64
dotnet publish src/SteamForge.Headless/SteamForge.Headless.csproj -c Release -r linux-x64 --self-contained -p:PublishSingleFile=true -o publish/headless-linux-x64
dotnet publish src/SteamForge.Headless/SteamForge.Headless.csproj -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -o publish/headless-win-x64
```

### Kendi `SteamForge.MatchHub` Sunucunu Yayınlama
```bash
dotnet publish src/SteamForge.MatchHub/SteamForge.MatchHub.csproj -c Release -r linux-arm64 --self-contained -p:PublishSingleFile=true -o publish/matchhub-arm64
dotnet publish src/SteamForge.MatchHub/SteamForge.MatchHub.csproj -c Release -r linux-x64 --self-contained -p:PublishSingleFile=true -o publish/matchhub-linux-x64
dotnet publish src/SteamForge.MatchHub/SteamForge.MatchHub.csproj -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -o publish/matchhub-win-x64
```

### Android APK Derleme (`net10.0-android`)
```bash
dotnet build src/SteamForge.Android/SteamForge.Android.csproj -c Release -f net10.0-android
```
*(CI otomasyonu ve sürüm paketleme ayrıntıları için [`.github/workflows/release.yml`](https://github.com/yildizmurat/steamforge/blob/main/.github/workflows/release.yml) dosyasına bakın.)*

---

## 2. Güvenlik ve Şifreleme Mimarisi

### Kimlik Bilgisi Yönetimi
- **Steam parolanız asla** diske veya günlüklere kaydedilmez.
- Kalıcı sırlar (Steam `refreshToken`, 2FA `shared_secret` / `identity_secret` / `revocation_code`, BGR CD anahtarları, IPC parolası ve MatchHub API anahtarı) depolamaya yazılmadan önce tek tek **AES-256-GCM** ile şifrelenir.

### AES-256-GCM Veri Biçimi
Her şifreli değer (`AesGcmFileCipher`) şu bayt dizisinin Base64 kodlaması olarak saklanır:

```text
[1-bayt nonceLen (12)] || [12-bayt rastgele nonce] || [şifreli metin] || [16-bayt GCM doğrulama etiketi]
```

- **Android:** Anahtarlar donanım destekli **`AndroidKeyStore`** içinde `steam_idler_session_aes256_gcm` takma adıyla yönetilir; şifreli değerler uygulamaya özel `SharedPreferences` (`steam_idler_secure_prefs`) alanında saklanır.
- **Linux / macOS:** `<data-dir>/session.key` konumunda yalnızca sahibin erişebildiği POSIX izinleriyle (`File.SetUnixFileMode` ile dosyalarda `0600`, veri klasöründe `0700`) rastgele 256-bit anahtar oluşturulur.
- **Windows:** Kullanıcıya özel `%LOCALAPPDATA%\SteamForge\session.key` ve `session.json` dosyalarında (veya `--data-dir` yolunuzda) tutulur.

### Günlük Maskeleme
SteamForge'un `LogBuffer` bileşeni, günlük satırlarını arayüze, konsola veya `/api/v1/logs` uç noktasına göndermeden önce `steamLoginSecure`, JWT'ler, `access_token`, `sessionid`, `shared_secret`, `identity_secret` ve IPC yetkilendirme başlıkları gibi hassas kalıpları otomatik olarak maskeler. BGR ve `!redeem` yanıtlarındaki CD anahtarları `BgrManager.MaskKey` ile gizlenir.

### IPC ve Ağ Sertleştirme
- IPC varsayılan olarak **kapalıdır** ve yalnızca yerel geri döngüye (`127.0.0.1:1242`) bağlıdır.
- `127.0.0.1` dışı bağlamalarda **en az 6 karakterli** parola zorunludur ve `CryptographicOperations.FixedTimeEquals` ile doğrulanır.
- Azami istek gövdesi: `1 MB` (IPC) / `2 MB` (MatchHub). Joker (`*`) CORS yok.
- IPC yalnız bu cihaza, yerel ağa ve özel VPN'lere yanıt verir. Parola yokken yabancı siteler reddedilir.
- Telegram botu yalnız izin verdiğiniz kullanıcılara, yalnız özel sohbette yanıt verir ve gruplardan kendisi çıkar. Mini App'e girişi Telegram'ın imzası doğrular.
- Botun sahipleri `.env` dosyasıyla sabitlenebilir. Eklenen kişiler sınırlı yetkiyle başlar, kullanıcıları ve güvenlik ayarlarını yalnız sahipler değiştirir.
- İsteğe bağlı bot PIN'i özet (PBKDF2) olarak saklanır. Beş hatalı denemeden sonra 15 dakika engellenir.
- `.env` dosyası yalnız okunur. Cihazın başka kullanıcıları okuyabiliyorsa program uyarır, sorunlu satırları bildirirken değerlerini yazmaz.
- Ayrı web giriş parolası yalnız web arayüzünü açar ve özet (PBKDF2) olarak saklanır.
- Cloudflare tüneli en az 12 karakterli IPC parolası ister.
- Bir bot silinince oturumu, 2FA anahtarları, CD anahtarları ve ayarları diskten de silinir.
- Düz HTTP IPC portunu (`1242`) **asla** doğrudan genel internete açmayın; LAN, ZeroTier, Tailscale, WireGuard veya dahili Cloudflare tünelini kullanın.

### Dış Ağ Uç Noktaları
SteamForge'da **hiçbir telemetri veya analitik yoktur**. Yalnızca şu adreslerle iletişim kurar:

| Sunucu / Servis | Amaç | Ne Zaman Çağrılır? |
| :--- | :--- | :--- |
| Steam CM sunucuları (SteamKit2) | Giriş, sahip olunan oyunlar, kasma, başarımlar, CD anahtarları, cüzdan, yayınlar | Bot bağlandığında / çalışırken |
| `steamcommunity.com` / `api.steampowered.com` / `store.steampowered.com` | Rozetler, envanter (`753/6`), takas teklifleri, istek listesi, mağaza fiyatları, keşif kuyruğu, Steam Puanı, onaylar | İstek üzerine veya zamanlı yenilemede |
| `open.er-api.com` | İstek listesi çevirisi için birincil döviz kurları | İstek listesi kuru yenilendiğinde |
| `frankfurter.app` | `open.er-api.com` erişilemezse yedek kur kaynağı | Yalnızca birincil kaynak başarısız olduğunda |
| `dropsalerts.com` | Genel Twitch & Kick drop kampanyaları (yalnızca bilgilendirme) | Yalnızca Droplar açıldığında/yenilendiğinde |
| `api.telegram.org` | Telegram botu | Yalnızca Telegram botu açıkken |
| Cloudflare (kendi `cloudflared` programınızla) | İnternetten web arayüzü | Yalnızca tünel açıkken |
| Kullanıcının eklediği eş düğümler ve `MatchHubUrl` | Uzak IPC ve isteğe bağlı 1:1 kart eşleştirme | Yalnızca siz açıkça yapılandırdığınızda |

---

## 3. Sık Sorulan Sorular (SSS)

**Bilgisayarımda oyun oynarken SteamForge çalışabilir mi?**
Evet. Varsayılan olarak `AutoPauseOnOtherSession = true` ve `AutoResumeAfterOtherSession = true` açıktır; resmi Steam istemcisinden oyun açtığınızda SteamForge kasmayı otomatik duraklatır, kapattığınızda devam eder.

**`SteamForge-v3.2.0-android.apk` neden `v3.1.0` ve öncesinin üzerine kurulmuyor?**
`v3.1.1` ve sonrası aynı imzayı taşır, bir öncekinin üstüne kurulur. `v3.1.0` ve öncesi farklı imzalıdır: önce bir kez kaldırın. Bu, telefondaki girişi ve ayarları siler.

**Bazı başarımlar neden kilitli / salt okunur görünüyor?**
Steam, sunucu tarafından korunan başarım ve istatistikleri `permission != 0` ile işaretler. SteamForge bunları salt okunur gösterir ve değiştirme isteği göndermez.

**SteamForge drop kazanmak için Twitch veya Kick yayınlarını otomatik izliyor mu?**
Hayır. Droplar sekmesi yalnızca bilgilendirme amaçlıdır — aktif kampanyaları listeler, sahip olduğunuz oyunları vurgular ve resmi Twitch/Kick sayfalarına bağlantı verir.

**`steamforge-headless --ipc-host=0.0.0.0` neden başlamayı reddediyor?**
Güvenlik gereği `127.0.0.1` dışına bağlanırken `STEAMFORGE_IPC_PASSWORD` veya `--ipc-password=...` ile en az 6 karakterli bir IPC parolası belirlemeniz gerekir.

**Raspberry Pi veya MatchHub olmadan SteamForge kullanabilir miyim?**
Evet. İkisi de tamamen isteğe bağlıdır. SteamForge'u Android, Windows veya Linux üzerinde tek başına çalıştırabilir; MatchHub kurmadan kendi yerel botlarınız veya eş cihazlarınız arasında kart eşleştirebilirsiniz.
