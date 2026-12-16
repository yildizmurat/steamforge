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
- **Sabit zamanlı doğrulama:** Parolalar `CryptographicOperations.FixedTimeEquals` ile karşılaştırılır.
- **Sertleştirme:**
  - `1 MB` azami istek gövdesi (aşılırsa `413 Payload Too Large`).
  - 10 saniyelik soket okuma/yazma/istek zaman aşımı.
  - Joker (`*`) CORS başlığı yok.
  - `GET /api/v1/settings` yanıtında `DropsAlertsApiKey` alanı temizlenir.
  - `PATCH`/`PUT /api/v1/settings` çağrıları `DropsAlertsApiKey`, `IpcEnabled`, `IpcBindHost` ve `IpcPort` alanlarını sunucu tarafında korur; böylece uzak bir güncelleme anahtarı çalamaz veya IPC erişiminizi kilitleyemez.
  - Yetkisiz istekler `401 Unauthorized` alır (yalnızca `GET /api/v1/health` açıktır).

> **Aktarım güvenliği notu:** Dahili IPC sunucusu düz HTTP/1.1 konuşur. **`1242` portunu doğrudan genel internete açmayın.** Her zaman özel LAN, **ZeroTier**, **Tailscale**, **WireGuard**, SSH tüneli veya TLS ters vekil sunucu (Caddy / Nginx) üzerinden bağlanın.

---

## 2. HTTP API Referansı

| Yöntem ve Yol | Yetki | Açıklama |
| :--- | :---: | :--- |
| `GET /api/v1/health` | Hayır | Hafif sağlık kontrolü (`{ ok, app, version }`). |
| `GET /api/v1/status` | Evet | Düğüm bilgileri, tüm bot özetleri, algılanan yerel/VPN IP'leri ve son 80 günlük satırı. |
| `GET /Api/ASF` | Evet | `GET /api/v1/status` takma adı (ASF uyumlu). |
| `GET /api/v1/bots` | Evet | Tüm botlar için `BotSummary` dizisi. |
| `GET /Api/Bot/{spec}` | Evet | Hedef ifadeyle (`ASF`, `*`, bot adı/kimliği veya virgüllü liste) eşleşen `BotSummary` dizisi. |
| `GET /api/v1/logs` | Evet | Biçimlendirilmiş son 120 günlük kaydı. |
| `GET /api/v1/settings` | Evet | Aktif botun `AppSettings` JSON'u (`DropsAlertsApiKey` boşaltılmış). |
| `PATCH` / `PUT /api/v1/settings` | Evet | Aktif botun `AppSettings` ayarlarını günceller (`DropsAlertsApiKey` ve IPC bağlama alanları korunur). |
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

## 4. Raspberry Pi / Başsız Sunucu Kurulumu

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
| `--no-plugins` | `<data-dir>/plugins/` altındaki `.dll` eklentilerini yüklemeden başlatır. |
| `-h`, `--help` | Komut satırı yardımını yazdırır ve çıkar. |

*(`systemd` altında TTY olmadan çalışırken `stdin` 0 komutla hemen kapanır; SteamForge'un EOF koruması, IPC sunucusu aktif olduğu sürece süreci çalışır halde tutar.)*

### `systemd` Servisi Kurma
[`docs/steamforge.service`](https://github.com/yildizmurat/steamforge/blob/main/docs/steamforge.service) dosyasını kopyalayın, `User=` ve `STEAMFORGE_IPC_PASSWORD=` değerlerini düzenleyip etkinleştirin:

```ini
[Unit]
Description=SteamForge Headless Steam Companion
After=network-online.target zerotier-one.service tailscaled.service
Wants=network-online.target

[Service]
Type=simple
User=pi
WorkingDirectory=/opt/steamforge
Environment=STEAMFORGE_IPC_PASSWORD=CHANGE_ME_STRONG_PASSWORD
ExecStart=/opt/steamforge/steamforge-headless --ipc-host=0.0.0.0 --ipc-port=1242 --lan-discovery
Restart=on-failure
RestartSec=10

[Install]
WantedBy=multi-user.target
```

```bash
sudo mkdir -p /opt/steamforge
sudo tar -xzf SteamForge-v3.0.0-headless-linux-arm64.tar.gz -C /opt/steamforge
sudo chown -R pi:pi /opt/steamforge
sudo cp docs/steamforge.service /etc/systemd/system/
sudo systemctl daemon-reload
sudo systemctl enable --now steamforge
sudo journalctl -u steamforge -f
```
