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
- `--no-plugins`: C# eklentilerini yüklemeden başlatır.

## 2. ZeroTier / Tailscale / WireGuard
Raspberry Pi ve yöneteceğiniz cihazı aynı ZeroTier / Tailscale / WireGuard ağına alın. SteamForge `zt*`, `tailscale*` (`100.64.0.0/10`), `wg*` ve `tun*`/`tap*` arayüzlerini otomatik algılar. **Uzak Ağ** sekmesinden `http://<IP>:1242` ve IPC parolanızla ekleyebilirsiniz.

## 3. Systemd Servisi
[steamforge.service](steamforge.service) dosyasını `/etc/systemd/system/` altına kopyalayıp `User=` ve `STEAMFORGE_IPC_PASSWORD=` değerlerini düzenleyin:
```bash
sudo cp steamforge.service /etc/systemd/system/
sudo systemctl daemon-reload
sudo systemctl enable --now steamforge
sudo journalctl -u steamforge -f
```
