🇬🇧 **English** · [🇹🇷 Türkçe](Uzak-Ag-ve-Raspberry-Pi-TR)

# Remote Control, Raspberry Pi & VPN

SteamForge includes a built-in, zero-dependency **HTTP/1.1 + JSON IPC server** (`SteamForgeIpcServer`) implemented directly over `TcpListener`. Because it does not rely on Windows `HttpListener`, it needs **no** `netsh` URLACL administrator privileges and runs identically on **Android, Windows, Linux, and Raspberry Pi**.

---

## 1. IPC Server & Security Rules

- **Default bind:** `127.0.0.1:1242` (loopback only, disabled by default).
- **Mandatory password for remote access:** Binding to any non-loopback address (such as `0.0.0.0` or a VPN IP) requires an IPC password of **at least 6 characters**.
- **Authentication headers** (any one accepted):
  - `Authentication: <password>` *(ArchiSteamFarm-compatible)*
  - `X-SteamForge-Password: <password>`
  - `Authorization: Bearer <password>`
- **Constant-time check:** Passwords are verified using `CryptographicOperations.FixedTimeEquals`.
- **Hardening:**
  - `1 MB` max request body (`413 Payload Too Large` above limit).
  - 10-second socket read/write/request timeout.
  - No wildcard CORS headers.
  - `GET /api/v1/settings` strips `DropsAlertsApiKey`.
  - `PATCH`/`PUT /api/v1/settings` preserves `DropsAlertsApiKey`, `IpcEnabled`, `IpcBindHost`, and `IpcPort` on the server so a remote update cannot steal the key or lock you out of IPC.
  - Unauthenticated requests receive `401 Unauthorized` (only `GET /api/v1/health` is public).

> **Transport security note:** The built-in IPC server speaks plain HTTP/1.1. **Do not expose port `1242` directly to the public internet.** Always connect over your private LAN, **ZeroTier**, **Tailscale**, **WireGuard**, an SSH tunnel, or a TLS reverse proxy (Caddy / Nginx).

---

## 2. HTTP API Reference

| Method & Path | Auth | Description |
| :--- | :---: | :--- |
| `GET /api/v1/health` | No | Lightweight health check (`{ ok, app, version }`). |
| `GET /api/v1/status` | Yes | Node metadata, all bot summaries, detected local/VPN IPs, and last 80 log lines. |
| `GET /Api/ASF` | Yes | Alias for `GET /api/v1/status` (ASF convention). |
| `GET /api/v1/bots` | Yes | Array of `BotSummary` objects for all bots. |
| `GET /Api/Bot/{spec}` | Yes | `BotSummary` array matching target spec (`ASF`, `*`, bot name/ID, or comma-separated list). |
| `GET /api/v1/logs` | Yes | Last 120 formatted log entries. |
| `GET /api/v1/settings` | Yes | Active bot's `AppSettings` JSON (`DropsAlertsApiKey` cleared). |
| `PATCH` / `PUT /api/v1/settings` | Yes | Updates active bot's `AppSettings` (preserves `DropsAlertsApiKey` and IPC bind fields). |
| `POST /api/v1/command` | Yes | Executes a `!command`. Body: `{"command":"!sa"}`. Response: `{"success":true,"result":"..."}` (camelCase). |
| `POST /Api/Command` | Yes | ASF-compatible command endpoint. Body: `{"Command":"!sa"}`. Response: `{"Success":true,"Result":"...","Message":"..."}` (PascalCase). |
| `GET /api/v1/match/listings` | Yes | Exports local bots' surplus listings for federated 1:1 trade matching. |
| `GET /api/v1/plugins` | Yes | Lists discovered C# plugins (`PluginDescriptor[]`). |
| `POST /api/v1/plugins/reload` | Yes | Reloads all plugins from `<data-dir>/plugins/`. |
| `POST /api/v1/plugins/{id}/enable` | Yes | Enables a plugin by ID. |
| `POST /api/v1/plugins/{id}/disable` | Yes | Disables a plugin by ID. |
| `* /api/plugins/{pluginId}/...` | Yes | Forwards to a loaded `IHttpEndpointPlugin`. |

### Example `curl` Calls
```bash
# Health check (no auth)
curl http://192.168.1.50:1242/api/v1/health

# Run !sa via SteamForge native endpoint
curl -X POST http://192.168.1.50:1242/api/v1/command \
  -H "X-SteamForge-Password: your-password" \
  -H "Content-Type: application/json" \
  -d '{"command":"!sa"}'

# Run !farm via ASF-compatible endpoint
curl -X POST http://192.168.1.50:1242/Api/Command \
  -H "Authentication: your-password" \
  -H "Content-Type: application/json" \
  -d '{"Command":"!farm ASF"}'
```

---

## 3. LAN Discovery & VPN Detection

- **UDP LAN Discovery (port `12421`):** When `LanDiscoveryEnabled` (or `--lan-discovery`) is enabled on a non-loopback bind, SteamForge responds to LAN discovery broadcasts on UDP `12421` so your phone or desktop can discover nearby devices automatically from the **Remote Network** tab.
- **Automatic Interface Classification (`NetworkInspector`):** SteamForge skips loopback and link-local (`169.254.*`) addresses and labels your network interfaces automatically:
  - `zt*` / ZeroTier → **ZeroTier**
  - `tailscale*` or `100.64.0.0/10` → **Tailscale**
  - `wg*` / WireGuard → **WireGuard**
  - `tun`, `tap`, `ppp`, `vpn`, `openvpn`, `mullvad`, `proton`, `nord`, `hamachi`, `radmin` → **VPN**
  - Other private IPv4/IPv6 interfaces → **LAN**

### Connecting over ZeroTier / Tailscale / WireGuard
1. Join both your Raspberry Pi (or home PC) and your phone/laptop to the same ZeroTier, Tailscale, or WireGuard network.
2. Start SteamForge on the remote host with `--ipc-host=0.0.0.0 --ipc-port=1242` (or bind specifically to your VPN IP, e.g., `--ipc-host=100.64.0.12`).
3. On your controlling device, open **Remote Network**, add `http://<vpn-ip>:1242`, enter your IPC password, and test the connection. From there you can view status/logs, run commands, edit remote settings, and participate in federated 1:1 card matching.

---

## 4. Raspberry Pi / Headless Server Setup

`SteamForge.Headless` (`steamforge-headless`) has **no Avalonia or Skia dependency** (no X11/Wayland needed) and uses minimal RAM on 64-bit Raspberry Pi OS (`linux-arm64`) and Linux x64 servers.

### CLI Flags
```bash
export STEAMFORGE_IPC_PASSWORD="choose-a-strong-password"
./steamforge-headless --ipc-host=0.0.0.0 --ipc-port=1242 --lan-discovery
```

| Flag | Description |
| :--- | :--- |
| `--data-dir=<path>` | Overrides the default directory for `session.json`, `session.key`, `settings.json`, and `plugins/`. |
| `--ipc-host=<ip>` | Address to bind the IPC server (e.g., `127.0.0.1`, `0.0.0.0`, or a specific VPN IP). |
| `--ipc-port=<port>` | HTTP IPC port (default `1242`). |
| `--ipc-password=<pw>` | IPC password (prefer the `STEAMFORGE_IPC_PASSWORD` environment variable so it does not appear in shell history or `ps`). |
| `--lan-discovery` | Enables UDP `12421` LAN discovery responder (requires non-loopback bind). |
| `--no-plugins` | Skips loading `.dll` plugins from `<data-dir>/plugins/`. |
| `-h`, `--help` | Prints CLI help and exits. |

*(When running under `systemd` with no TTY, `stdin` closes immediately with 0 commands; SteamForge's EOF guard keeps the process alive whenever the IPC server is active.)*

### Installing the `systemd` Service
Copy [`docs/steamforge.service`](https://github.com/yildizmurat/steamforge/blob/main/docs/steamforge.service), adjust `User=` and `STEAMFORGE_IPC_PASSWORD=`, and enable it:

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
