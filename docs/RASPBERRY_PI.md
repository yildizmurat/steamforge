# Raspberry Pi / Başsız (Headless) Sunucu & ZeroTier / Tailscale Rehberi

SteamForge, `--headless` bayrağı ile ekran (X11/Wayland) gerektirmeden Raspberry Pi veya Linux sunucuda çalışabilir; telefonunuzdaki Android uygulamasından veya Windows/Linux bilgisayarınızdan **Uzak Ağ & RPi** sekmesi üzerinden yönetilebilir.

## 1. Başsız Çalıştırma
```bash
export STEAMFORGE_IPC_PASSWORD="guclu-bir-parola-secin"
./steamforge --headless --ipc-host=0.0.0.0 --ipc-port=1242 --lan-discovery
```
*Not: `127.0.0.1` dışındaki bir adrese (`0.0.0.0`) bağlanıldığında en az 6 karakterli IPC parolası zorunludur.*

Alternatif parametreler:
- `--headless`: GUI olmadan çalışır ve standart girdiden ASF komutları (`!status`, `!farm`, `!play`, `!help`, `!exit`) kabul eder.
- `--ipc-host=0.0.0.0`: Tüm ağ arayüzlerini (LAN, ZeroTier, Tailscale, WireGuard) dinler.
- `--ipc-port=1242`: HTTP IPC portu (ArchiSteamFarm varsayılanıyla uyumludur).
- `--ipc-password=...`: Ortam değişkeni yerine doğrudan parola (üretimde `STEAMFORGE_IPC_PASSWORD` önerilir).
- `--data-dir=/yol`: Ayar ve şifreli oturum dizinini özelleştirir.
- `--lan-discovery`: UDP `12421` üzerinden yerel ağ keşfini açar (parola hiçbir zaman yayınlanmaz).

## 2. ZeroTier / Tailscale / WireGuard ile Ev Dışından Yönetim
1. Raspberry Pi ve telefon/PC cihazınıza **ZeroTier** (`curl -s https://install.zerotier.com | sudo bash && sudo zerotier-cli join <NETWORK_ID>`) veya **Tailscale** (`tailscale up`) kurup aynı ağa alın.
2. SteamForge otomatik olarak `zt*` (ZeroTier), `tailscale*` / `100.64.0.0/10` (Tailscale), `wg*` (WireGuard) ve `tun*`/`tap*` arayüzlerini algılar.
3. Diğer cihazda **Uzak Ağ & RPi → Düğüm Ekle** diyerek `http://<ZEROTIER_VEYA_TAILSCALE_IP>:1242` adresini ve IPC parolanızı girin.

## 3. Systemd Servisi (Otomatik Başlatma)
[steamforge.service](steamforge.service) dosyasını `/etc/systemd/system/steamforge.service` konumuna kopyalayıp `User=` ve `STEAMFORGE_IPC_PASSWORD=` değerlerini düzenleyin:
```bash
sudo cp steamforge.service /etc/systemd/system/
sudo systemctl daemon-reload
sudo systemctl enable --now steamforge
sudo journalctl -u steamforge -f
```
