[🇬🇧 English](Remote-Control-and-Raspberry-Pi) · 🇹🇷 **Türkçe**

# Uzak Ağ, Raspberry Pi & VPN

SteamForge, doğrudan `TcpListener` üzerine kurulmuş, sıfır bağımlılıklı bir **HTTP/1.1 + JSON IPC sunucusu** (`SteamForgeIpcServer`) içerir. Windows `HttpListener` kullanmadığı için `netsh` URLACL yönetici izni **gerektirmez** ve **Android, Windows, Linux ve Raspberry Pi** üzerinde birebir aynı şekilde çalışır.

---

## 1. IPC Sunucusu ve Güvenlik Kuralları

- **Varsayılan bağlama:** `127.0.0.1:1242` (yalnızca yerel geri döngü, varsayılan olarak kapalı).
- **Uzak erişim için zorunlu parola:** `127.0.0.1` dışı herhangi bir adrese (`0.0.0.0` veya VPN IP'si gibi) bağlanırken **en az 6 karakterli** IPC parolası zorunludur.
- **Kimlik doğrulama başlıkları** (herhangi biri kabul edilir):
  - `Authentication: <parola>` *(ArchiSteamFarm uyumlu)*
  - `X-SteamForge-Password: <parola>`
  - `Authorization: Bearer <parola>`
- **Yalnızca yerel ağ:** Genel internet adreslerinden gelen istekler, parola doğru olsa bile reddedilir. Dışarıdan bağlanmak için Telegram botunu veya Cloudflare tünelini (4. bölüm) kullanın.
- **Sabit zamanlı doğrulama:** Parolalar `CryptographicOperations.FixedTimeEquals` ile karşılaştırılır. 10 hatalı paroladan sonra o adres 5 dakika engellenir.
- **Sertleştirme:**
  - `1 MB` azami istek gövdesi (aşılırsa `413 Payload Too Large`).
  - İsteğin alınması için 10 saniyelik zaman aşımı. Daha uzun süren komutların yanıtı iş bitince gönderilir.
  - Parola yokken web sayfaları API'yi kullanamaz; yalnız dahili web arayüzü ve izin verdiğiniz siteler (**Uzak Ağ → ASF Araçları ve Tarayıcı Eklentileri**) kullanabilir. Parola varken her site istek gönderebilir, ama yalnız parolayı bilen yanıt alır.
  - `GET /api/v1/settings` yanıtında `DropsAlertsApiKey` alanı temizlenir.
  - `PATCH`/`PUT /api/v1/settings`, `DropsAlertsApiKey` alanını ve IPC, Telegram, tünel ayarlarını hiç değiştirmez. Bunlar yalnızca cihazın kendisinde değiştirilir.
  - Yetkisiz istekler `401 Unauthorized` alır (yalnızca `GET /api/v1/health` ve web arayüzünün boş sayfası açıktır).

> **Aktarım güvenliği notu:** Dahili IPC sunucusu düz HTTP/1.1 konuşur. **`1242` portunu doğrudan genel internete açmayın.** Özel LAN, **ZeroTier**, **Tailscale**, **WireGuard** veya 4. bölümde anlatılan şifreli Cloudflare tüneli üzerinden bağlanın.

---

## 2. HTTP API Referansı

| Yöntem ve Yol | Yetki | Açıklama |
| :--- | :---: | :--- |
| `GET /api/v1/health` | Hayır | Hafif sağlık kontrolü (`{ ok, app, version }`). |
| `GET /api/v1/status` | Evet | Düğüm bilgileri, tüm bot özetleri, algılanan yerel/VPN IP'leri ve son 80 günlük satırı. |
| `GET /Api/ASF` | Evet | ASF uyumlu program bilgisi ve `GET /api/v1/status` alanları. |
| `GET /api/v1/login?bot=` | Evet | Botun giriş durumu; QR ile giriş sürerken (`!qr`) QR kodu PNG olarak. |
| `GET /api/v1/bots` | Evet | Tüm botlar için `BotSummary` dizisi. |
| `GET /Api/Bot/{spec}` | Evet | Bot adına göre ASF uyumlu bot bilgisi. `{spec}`: `ASF`, `*`, bot adı/kimliği veya virgüllü liste. |
| `DELETE /Api/Bot/{spec}` | Evet | Botları diskteki bütün verileriyle siler (`main` silinmez). |
| `POST /Api/Bot/{spec}/Start`, `/Stop`, `/Pause`, `/Resume` | Evet | ASF'deki gibi. |
| `POST /Api/Bot/{spec}/Redeem`, `GET`/`POST …/GamesToRedeemInBackground` | Evet | CD anahtarları, hemen veya BGR ile. |
| `GET …/TwoFactorAuthentication/Token`, `GET`/`POST …/TwoFactorAuthentication/Confirmations` | Evet | 2FA kodu ve mobil onaylar. |
| `GET /api/v1/logs` | Evet | Biçimlendirilmiş son 120 günlük kaydı. |
| `GET /api/v1/settings` | Evet | Aktif botun veya `?bot=<ad>` ile seçilen botun `AppSettings` JSON'u (`DropsAlertsApiKey` boşaltılmış). |
| `PATCH` / `PUT /api/v1/settings` | Evet | Aktif botun `AppSettings` ayarlarını günceller: `PATCH` yalnız gönderdiğiniz alanları, `PUT` tamamını değiştirir (`?bot=<ad>` başka botu seçer). Uzaktan erişim ayarları korunur. |
| `POST /api/v1/session` | Hayır | Parolayı veya Mini App giriş verisini süreli bir web biletiyle değiştirir (`Authorization: Bearer sf1...`). |
| `POST /api/v1/command` | Evet | `!komut` çalıştırır. Gövde: `{"command":"!sa"}`. Yanıt: `{"success":true,"result":"..."}` (camelCase). |
| `POST /Api/Command` | Evet | ASF uyumlu komut uç noktası. Gövde: `{"Command":"!sa"}`. Yanıt: `{"Success":true,"Result":"...","Message":"..."}` (PascalCase). |
| `GET /api/v1/match/listings` | Evet | Federe 1:1 kart eşleştirme için yerel botların fazlalık listelerini verir. |
| `GET /api/v1/plugins` | Evet | Bulunan C# eklentilerini listeler (`PluginDescriptor[]`). |
| `POST /api/v1/plugins/reload` | Evet | `<data-dir>/plugins/` altındaki tüm eklentileri yeniden yükler. |
| `POST /api/v1/plugins/{id}/enable` | Evet | Eklentiyi kimliğine göre etkinleştirir. |
| `POST /api/v1/plugins/{id}/disable` | Evet | Eklentiyi kimliğine göre devre dışı bırakır. |
| `* /api/plugins/{pluginId}/...` | Evet | İsteği yüklü `IHttpEndpointPlugin` eklentisine iletir. |

### Örnek `curl` İstekleri
```bash
# Sağlık kontrolü (parolasız)
curl http://192.168.1.50:1242/api/v1/health

# SteamForge yerel uç noktası ile !sa çalıştırma
curl -X POST http://192.168.1.50:1242/api/v1/command \
  -H "X-SteamForge-Password: parolaniz" \
  -H "Content-Type: application/json" \
  -d '{"command":"!sa"}'

# ASF uyumlu uç nokta ile !farm çalıştırma
curl -X POST http://192.168.1.50:1242/Api/Command \
  -H "Authentication: parolaniz" \
  -H "Content-Type: application/json" \
  -d '{"Command":"!farm ASF"}'
```

---

## 3. Yerel Ağ Keşfi ve VPN Algılama

- **UDP LAN Keşfi (port `12421`):** `127.0.0.1` dışı bir adreste `LanDiscoveryEnabled` (veya `--lan-discovery`) açıkken SteamForge, UDP `12421` üzerindeki yerel ağ keşif yayınlarına yanıt verir; telefonunuzdan veya masaüstünüzden **Uzak Ağ** sekmesinde yakındaki cihazları otomatik bulabilirsiniz.
- **Otomatik Arayüz Sınıflandırma (`NetworkInspector`):** SteamForge geri döngü (`127.*`) ve bağlantı-yerel (`169.254.*`) adresleri atlar ve arayüzleri otomatik etiketler:
  - `zt*` / ZeroTier → **ZeroTier**
  - `tailscale*` veya `100.64.0.0/10` → **Tailscale**
  - `wg*` / WireGuard → **WireGuard**
  - `tun`, `tap`, `ppp`, `vpn`, `openvpn`, `mullvad`, `proton`, `nord`, `hamachi`, `radmin` → **VPN**
  - Diğer özel IPv4/IPv6 arayüzleri → **LAN**

### ZeroTier / Tailscale / WireGuard ile Bağlanma
1. Raspberry Pi (veya ev bilgisayarınız) ile telefon/dizüstü bilgisayarınızı aynı ZeroTier, Tailscale veya WireGuard ağına dahil edin.
2. Uzak cihazda SteamForge'u `--ipc-host=0.0.0.0 --ipc-port=1242` ile (veya doğrudan VPN IP'nize bağlayarak, ör. `--ipc-host=100.64.0.12`) başlatın.
3. Yöneteceğiniz cihazda **Uzak Ağ** sekmesini açıp `http://<vpn-ip>:1242` adresini ve IPC parolanızı ekleyin. Buradan durum/günlükleri izleyebilir, komut gönderebilir, uzak ayarları düzenleyebilir ve federe 1:1 kart eşleştirmeye katılabilirsiniz.

---

## 4. Web Arayüzü, Telegram Botu ve Cloudflare Tüneli

### Web arayüzü
IPC sunucusunun adresini tarayıcıda açın, ör. `http://192.168.1.50:1242/`. Masaüstü uygulamasıyla aynı sayfaları ve düğmeleri gösterir: özet, kartlar, saat kasma, istek listesi, takas, başarımlar, hesaplar, uzak cihazlar, eklentiler, günlük ve ayarlar. Telefonda da çalışır, dili Türkçe veya İngilizcedir. IPC, Telegram ve tünel ayarları yalnızca cihazın kendisinde değiştirilir.

**Giriş parolası:** IPC parolası kalıcıdır ve web arayüzünü de açar. İsterseniz **Ayarlar → Web Giriş Parolası** ile yalnız web arayüzünü açan ikinci bir parola belirleyin (en az 10 karakter, başsız sürümde `STEAMFORGE_WEB_PASSWORD`). Bu parola API'de geçmez ve cihazda yalnız geri çevrilemeyen özeti saklanır. Tarayıcı parolayı saklamaz, süreli bir giriş bileti alır. Parolalardan biri değişince herkes yeniden giriş yapar.

### Telegram botu
1. [@BotFather](https://t.me/BotFather) ile bir bot açın ve anahtarını kopyalayın.
2. Anahtarı **Uzak Ağ → Telegram Botu** kartına girin (başsız sürümde `STEAMFORGE_TELEGRAM_TOKEN`, şifreli saklanır) ve botu açın.
3. Bota herhangi bir mesaj yazın. Adınız uygulamada görünür, **İzin Ver** ile yetki alırsınız (başsız sürümde `.env` dosyasına `STEAMFORGE_TELEGRAM_USERS=<numaranız>` yazın, numara günlükte görünür).

Yalnız izinli kullanıcılar, yalnız özel sohbette yanıt alır. `/menu` hesapları düğmelerle gösterir, bütün `!komutlar` da çalışır, "kartlar bitti" gibi bildirimler botun sahiplerine gönderilir. Aynı anahtarı tek cihazda kullanın.

| Komut | Ne yapar |
| :--- | :--- |
| `/menu` | Hesaplar ve düğmeler. |
| `/servis` | Tünelin adresi, tünel ve SteamForge servisi. |
| `/yenitunel` | Tüneli yeniden başlatır ve yeni adresi gösterir. |
| `/hesapekle` | Yeni bir Steam hesabını QR kod ile bağlar. |
| `/qr <hesap>` | Var olan hesaba QR kod ile yeniden giriş yapar. |
| `/kullanicilar`, `/kullaniciekle <numara veya @ad>` | Botu kullanabilenler (yalnız sahipler). |
| `/guvenlik`, `/kilitle` | Güvenlik ayarları (yalnız sahipler), botu hemen kilitler. |
| `/denetim` | Hata denetimi ve onarım. |

- **Kimler kullanabilir:** Üç yetki vardır. *Sahip* her şeyi yapar, kullanıcıları ve güvenliği yönetir. *Tam yetkili* bütün komutları ve Mini App'i kullanır. *Sınırlı* kullanıcı durumu görür; kasmayı başlatır, duraklatır, hesabı bağlar veya durdurur. Eklenen kişi sınırlı başlar.
- **Kullanıcı ekleme:** Numarayla, `@ad` ile veya Telegram'ın kişi listesinden. Telegram botlara addan numara vermez: Bot o kişiyi daha önce görmediyse `@ad` 24 saat beklenir, kişi bota yazınca size onay sorulur.
- **Numaraları dosyaya yazma:** `.env` dosyasında `STEAMFORGE_TELEGRAM_USERS=123,456` varsa sahipler her açılışta yalnız bu numaralar olur. Botta eklenen kullanıcılar da kapansın istiyorsanız **Güvenlik → Yalnız sahipler kullansın** seçeneğini açın.
- **Birden çok Steam hesabı:** Bot QR kodu gönderir ve Steam kodu yeniledikçe resmi günceller. Kodu Steam mobil uygulamasında okutun. Giriş bitince kod sohbetten silinir, vazgeçerseniz yeni hesap eklenmez.

- **Mini App:** Tünel açıkken mesaj kutusunun yanındaki **SteamForge** düğmesi web arayüzünü Telegram içinde açar. Parola sorulmaz, kim olduğunuzu Telegram doğrular ve yalnız izinli kullanıcılar girebilir.
- **Tünel ve servis (`/servis`):** Tünelin adresini gösterir, tüneli yeniden başlatır veya kapatır. **SteamForge'u durdur** hesapların bağlantısını keser, web arayüzünü ve tüneli kapatır; bot çalışmaya devam eder ve **SteamForge'u başlat** ile her şeyi geri açar. Cihaz yeniden başlasa da durdurulmuş kalır.
- **PIN kilidi:** **Güvenlik** sayfasında 6-12 rakamlı bir PIN belirleyin. Bot 5 dakika ile 4 saat arasında seçtiğiniz süre kullanılmazsa kilitlenir; kilitliyken komutlar, düğmeler ve Mini App'e giriş PIN ister. Beş hatalı denemeden sonra 15 dakika engellenir ve sahiplere haber verilir. Mesaj olarak yazılan PIN sohbetten silinir.
- **Diğer güvenlik ayarları:** 2FA kodlarını ve onayları bot mesajlarında kapatma, Mini App'i kapatma, web oturumlarını sonlandırma ve son işlemlerin listesi. 2FA kodu sohbette 1 dakika kalır. 2FA ayarı Mini App'teki sayfaları kapsamaz, onlar için Mini App'i kapatın. PIN'i unutursanız `.env` dosyasına yeni bir `STEAMFORGE_TELEGRAM_PIN` yazıp programı yeniden başlatın.
- **Gruplar:** Bot eklendiği her gruptan ve kanaldan hemen çıkar, size haber verir. Hiç eklenememesi için @BotFather'da `/setjoingroups` yazıp botu ve **Disable** seçeneğini seçin.
- **İletilen mesajlar** komut sayılmaz. İzinsiz biri yazarsa yanıt almaz, size en fazla 10 dakikada bir haber verilir.

### Cloudflare tüneli (internetten erişim)
Tünel, modemde port açmadan web arayüzünü Cloudflare üzerinden HTTPS ile açar. Gerekenler:
- Cloudflare'in ücretsiz [`cloudflared`](https://developers.cloudflare.com/cloudflare-one/connections/connect-networks/downloads/) programı (`PATH` içindeyse kendiliğinden bulunur, değilse yolunu girin),
- çalışan IPC sunucusu ve **en az 12 karakterli** IPC parolası,
- bilgisayar veya Raspberry Pi. Tünel Android'de çalışmaz.

**Uzak Ağ → İnternetten Erişim** kartından veya `--tunnel` ile açın. Anahtar girmezseniz her açılışta değişen bir `trycloudflare.com` adresi alırsınız. Sabit adres için Cloudflare panelinde IPC adresine yönlenen bir tünel oluşturup anahtarını (başsız sürümde `STEAMFORGE_TUNNEL_TOKEN`) ve adını (`--tunnel-hostname=`) girin. Adresi bilen herkes giriş ekranını görür, bu yüzden güçlü bir parola seçin.

### Hata denetimi ve onarım
Bottaki `/denetim`, **Günlük** sayfasındaki **Hata Denetimi** kartı, `!check` komutu veya `steamforge-headless --check` aynı denetimi yapar: depolama ve dosya izinleri, `.env` dosyası, internet, saat, Telegram, Steam hesapları, IPC, tünelin adresi, eklentiler ve son 24 saatin hataları.

Yeni bir `trycloudflare.com` adresinin Cloudflare tarafından yayınlanması birkaç dakika sürebilir. Denetim bunu söyler, bu sürede tüneli yeniden başlatmayın.

**Onar** (`!check onar`) dosya izinlerini düzeltir, IPC sunucusunu ve tüneli yeniden açar, hata almış hesapları yeniden bağlar. Sizin durdurduğunuz hesaplara dokunmaz. Denetim yalnız siz isteyince çalışır.

---

## 5. Raspberry Pi / Başsız Sunucu Kurulumu

`SteamForge.Headless` (`steamforge-headless`), **Avalonia veya Skia bağımlılığı içermez** (X11/Wayland gerekmez) ve 64-bit Raspberry Pi OS (`linux-arm64`) ile Linux x64 sunucularda çok düşük RAM tüketir.

### CLI Parametreleri
```bash
export STEAMFORGE_IPC_PASSWORD="guclu-bir-parola-secin"
./steamforge-headless --ipc-host=0.0.0.0 --ipc-port=1242 --lan-discovery
```

| Parametre | Açıklama |
| :--- | :--- |
| `--data-dir=<yol>` | `session.json`, `session.key`, `settings.json` ve `plugins/` için varsayılan klasörü değiştirir. |
| `--ipc-host=<ip>` | IPC sunucusunun bağlanacağı adres (ör. `127.0.0.1`, `0.0.0.0` veya belirli bir VPN IP'si). |
| `--ipc-port=<port>` | HTTP IPC portu (varsayılan `1242`). |
| `--ipc-password=<pw>` | IPC parolası (kabuk geçmişinde veya `ps` çıktısında görünmemesi için `STEAMFORGE_IPC_PASSWORD` ortam değişkenini tercih edin). |
| `--lan-discovery` | UDP `12421` yerel ağ keşif yanıtlayıcısını açar (`127.0.0.1` dışı bağlama gerektirir). |
| `--telegram-users=<id,id>` / `--no-telegram` | Telegram botunu yalnız bu kullanıcılar için açar veya kapatır. Anahtar `STEAMFORGE_TELEGRAM_TOKEN` değişkeninden okunur. |
| `--tunnel` / `--tunnel-hostname=<ad>` / `--no-tunnel` | Cloudflare tünelini açar veya kapatır. Sabit adresin anahtarı `STEAMFORGE_TUNNEL_TOKEN` değişkeninden okunur. |
| `--language=<tr\|en>` | Uygulamanın, yanıtların ve bildirimlerin dili. |
| `--check` | Hata denetimi yapıp çıkar, hata varsa çıkış kodu `1` olur. Program çalışıyorsa ona sorar. |
| `--no-plugins` | `<data-dir>/plugins/` altındaki `.dll` eklentilerini yüklemeden başlatır. |
| `-h`, `--help` | Komut satırı yardımını yazdırır ve çıkar. |

`--ipc-*`, `--lan-discovery`, `--telegram-*`, `--tunnel*` ve `--language` değerleri kaydedilir, sonraki parametresiz açılışlarda da geçerli kalır. Geçersiz bir değer (ör. `--ipc-port=abc`) hata yazıp açılışı durdurur, tanınmayan parametre bildirilir ve yok sayılır.

### `.env` dosyası
Parolalar, bot anahtarı ve Telegram numaraları veri dizinindeki veya programın yanındaki `.env` dosyasından okunur. Örnek: [`docs/steamforge.env.example`](https://github.com/yildizmurat/steamforge/blob/main/docs/steamforge.env.example).

```bash
STEAMFORGE_IPC_PASSWORD=guclu-bir-parola-secin
STEAMFORGE_TELEGRAM_TOKEN=BotFather-anahtari
STEAMFORGE_TELEGRAM_USERS=123456789,987654321
STEAMFORGE_TELEGRAM_PIN=
```

`STEAMFORGE_WEB_PASSWORD` ve `STEAMFORGE_TUNNEL_TOKEN` da yazılabilir. Ortam değişkeni dosyadan, komut satırı parametresi ikisinden önce gelir. Hatalı bir Telegram numarası veya zayıf bir PIN açılışı durdurur. Dosyayı yalnız kendinize açık tutun (`chmod 600 .env`).

*(`systemd` altında TTY olmadan çalışırken `stdin` 0 komutla hemen kapanır; SteamForge'un EOF koruması, IPC sunucusu aktif olduğu sürece süreci çalışır halde tutar.)*

### `systemd` Servisi Kurma
[`docs/steamforge.service`](https://github.com/yildizmurat/steamforge/blob/main/docs/steamforge.service) dosyasını kopyalayın, `User=` değerini düzenleyin, `/opt/steamforge/.env` dosyasını doldurup etkinleştirin:

```ini
[Unit]
Description=SteamForge Headless Steam Companion
After=network-online.target zerotier-one.service tailscaled.service
Wants=network-online.target

[Service]
Type=simple
User=pi
WorkingDirectory=/opt/steamforge
# Passwords and the Telegram ids are read from /opt/steamforge/.env (see steamforge.env.example).
ExecStart=/opt/steamforge/steamforge-headless --ipc-host=0.0.0.0 --ipc-port=1242 --lan-discovery
Restart=on-failure
RestartSec=10

[Install]
WantedBy=multi-user.target
```

```bash
sudo mkdir -p /opt/steamforge
sudo tar -xzf SteamForge-v3.2.0-headless-linux-arm64.tar.gz -C /opt/steamforge
sudo cp docs/steamforge.env.example /opt/steamforge/.env   # doldurun
sudo chown -R pi:pi /opt/steamforge
sudo chmod 600 /opt/steamforge/.env
sudo cp docs/steamforge.service /etc/systemd/system/
sudo systemctl daemon-reload
sudo systemctl enable --now steamforge
sudo journalctl -u steamforge -f
```
