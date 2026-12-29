# Raspberry Pi / Başsız Sunucu & ZeroTier / Tailscale Rehberi

`SteamForge.Headless`, Avalonia/Skia olmadan (X11/Wayland gerektirmeden) Raspberry Pi (`linux-arm64`) ve Linux sunucularda çok düşük RAM tüketimiyle çalışır.

## 1. Çalıştırma
```bash
export STEAMFORGE_IPC_PASSWORD="guclu-bir-parola-secin"
./steamforge-headless --ipc-host=0.0.0.0 --ipc-port=1242 --lan-discovery
```
*Not: `127.0.0.1` dışına bağlanırken en az 6 karakterli parola zorunludur.*

Parametreler:
- `--data-dir=<yol>`: Ayar, şifreli oturum ve `plugins/` dizinini özelleştirir.
- `--ipc-host=0.0.0.0`: Tüm arayüzleri (LAN, ZeroTier, Tailscale, WireGuard) dinler.
- `--ipc-port=1242`: HTTP IPC portu (ASF uyumlu).
- `--ipc-password=...`: Ortam değişkeni yerine doğrudan parola.
- `--lan-discovery`: UDP `12421` üzerinden yerel ağ keşfini açar.
- `--telegram-users=<id,id>`: Telegram botunu yalnız bu kullanıcılar için açar (`--no-telegram` kapatır). Anahtar: `STEAMFORGE_TELEGRAM_TOKEN`.
- `--tunnel`: `cloudflared` ile web arayüzünü internetten açar (`--no-tunnel` kapatır). Sabit adres: `STEAMFORGE_TUNNEL_TOKEN` ve `--tunnel-hostname=<ad>`.
- `--language=<tr|en>`: Uygulamanın dili.
- `--check`: Hata denetimi yapar, sonucu yazar ve çıkar. Program çalışıyorsa ona sorar, ikinci bir kopya açmaz.
- `--no-plugins`: C# eklentilerini yüklemeden başlatır.

`--no-plugins`, `--data-dir` ve `--check` dışındaki değerler kaydedilir, sonraki parametresiz açılışlarda da geçerli kalır.

### `.env` dosyası
Parolaları, bot anahtarını ve Telegram numaralarını tek dosyada tutmak için [steamforge.env.example](steamforge.env.example) dosyasını `.env` adıyla veri dizinine veya programın yanına kopyalayın:
```bash
cp steamforge.env.example .env && chmod 600 .env
```
`STEAMFORGE_TELEGRAM_USERS=123456789,987654321` yazarsanız botun sahipleri her açılışta yalnız bu numaralar olur. Hatalı bir numara veya zayıf bir PIN açılışı durdurur, sessizce yok sayılmaz.

## 2. ZeroTier / Tailscale / WireGuard
Raspberry Pi ve yöneteceğiniz cihazı aynı ZeroTier / Tailscale / WireGuard ağına alın. SteamForge `zt*`, `tailscale*` (`100.64.0.0/10`), `wg*` ve `tun*`/`tap*` arayüzlerini otomatik algılar. **Uzak Ağ** sekmesinden `http://<IP>:1242` ve IPC parolanızla ekleyebilirsiniz.

## 3. Web Arayüzü ve Uzaktan Erişim
IPC açıkken `http://<IP>:1242/` adresi tarayıcıda web arayüzünü gösterir. IPC yalnız yerel ağdan ve VPN'den yanıt verir. Evin dışından Telegram botunu veya tüneli kullanın. Tünel için `cloudflared` kurulu olmalı ve IPC parolası en az 12 karakter olmalıdır:
```bash
./steamforge-headless --ipc-host=0.0.0.0 --tunnel
```
Tünelin adresi ekrana, günlüğe ve bottaki `/servis` sayfasına yazılır. Tünel açıkken web arayüzü bottan Mini App olarak da açılır. Yalnız web arayüzü için ayrı parola: `STEAMFORGE_WEB_PASSWORD` veya **Ayarlar → Web Giriş Parolası**. Ayrıntılar: wiki, *Uzak Ağ, Raspberry Pi & VPN*.

## 4. Systemd Servisi
`/opt/steamforge/.env` dosyasını doldurun, [steamforge.service](steamforge.service) dosyasında `User=` değerini düzenleyip `/etc/systemd/system/` altına kopyalayın:
```bash
sudo cp steamforge.service /etc/systemd/system/
sudo systemctl daemon-reload
sudo systemctl enable --now steamforge
sudo journalctl -u steamforge -f
```
Sorun olursa: `/opt/steamforge/steamforge-headless --check` (servis `--data-dir` ile çalışıyorsa aynı değeri burada da verin).
