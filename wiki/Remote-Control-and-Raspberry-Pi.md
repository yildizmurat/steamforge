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
- **Local network only:** Requests from public internet addresses are refused, even with the right password. Use the Telegram bot or the Cloudflare tunnel (section 4) from outside.
- **Constant-time check:** Passwords are verified using `CryptographicOperations.FixedTimeEquals`. After 10 wrong passwords an address is blocked for 5 minutes.
- **Hardening:**
  - `1 MB` max request body (`413 Payload Too Large` above limit).
  - 10-second timeout for receiving a request. Commands that take longer still send their answer when they finish.
  - Without a password, web pages cannot use the API, except the built-in web interface and the sites you allow (**Remote Network → ASF Tools and Browser Extensions**). With a password, every site may send requests, but only those with the password get an answer.
  - `GET /api/v1/settings` strips `DropsAlertsApiKey`.
  - `PATCH`/`PUT /api/v1/settings` never changes `DropsAlertsApiKey` or the IPC, Telegram and tunnel settings. Those can only be changed on the device itself.
  - Unauthenticated requests receive `401 Unauthorized` (only `GET /api/v1/health` and the empty web interface page are public).

> **Transport security note:** The built-in IPC server speaks plain HTTP/1.1. **Do not expose port `1242` directly to the public internet.** Connect over your private LAN, **ZeroTier**, **Tailscale**, **WireGuard**, or the encrypted Cloudflare tunnel described in section 4.

---

## 2. HTTP API Reference

| Method & Path | Auth | Description |
| :--- | :---: | :--- |
| `GET /api/v1/health` | No | Lightweight health check (`{ ok, app, version }`). |
| `GET /api/v1/status` | Yes | Node metadata, all bot summaries, detected local/VPN IPs, and last 80 log lines. |
| `GET /Api/ASF` | Yes | ASF-compatible program information, plus the fields of `GET /api/v1/status`. |
| `GET /api/v1/login?bot=` | Yes | Sign-in state of a bot, with the QR code as PNG while a QR sign-in is running (`!qr`). |
| `GET /api/v1/bots` | Yes | Array of `BotSummary` objects for all bots. |
| `GET /Api/Bot/{spec}` | Yes | ASF-compatible bot information by bot name. `{spec}` is `ASF`, `*`, a bot name/ID, or a comma-separated list. |
| `DELETE /Api/Bot/{spec}` | Yes | Deletes the bots and all their data on the disk (never `main`). |
| `POST /Api/Bot/{spec}/Start`, `/Stop`, `/Pause`, `/Resume` | Yes | As in ASF. |
| `POST /Api/Bot/{spec}/Redeem`, `GET`/`POST …/GamesToRedeemInBackground` | Yes | CD keys, at once or through BGR. |
| `GET …/TwoFactorAuthentication/Token`, `GET`/`POST …/TwoFactorAuthentication/Confirmations` | Yes | 2FA code and mobile confirmations. |
| `GET /api/v1/logs` | Yes | Last 120 formatted log entries. |
| `GET /api/v1/settings` | Yes | `AppSettings` JSON of the active bot, or of `?bot=<name>` (`DropsAlertsApiKey` cleared). |
| `PATCH` / `PUT /api/v1/settings` | Yes | Updates active bot's `AppSettings`: `PATCH` changes only the fields you send, `PUT` replaces all of them (`?bot=<name>` picks another bot). Remote access settings are kept. |
| `POST /api/v1/session` | No | Exchanges a password or the sign-in data of the Mini App for a web pass that ends after a while (`Authorization: Bearer sf1...`). |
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

## 4. Web Interface, Telegram Bot & Cloudflare Tunnel

### Web interface
Open the address of the IPC server in a browser, for example `http://192.168.1.50:1242/`. It has the same pages and buttons as the desktop app: dashboard, cards, hours, wishlist, trading, achievements, accounts, remote devices, plugins, log and settings. It works on phones and in English and Turkish. The IPC, Telegram and tunnel settings can only be changed on the device itself.

**Sign-in password:** The IPC password is permanent and also opens the web interface. Under **Settings → Web Sign-in Password** you can add a second password that opens only the web interface (at least 10 characters, headless: `STEAMFORGE_WEB_PASSWORD`). It does not work for the API, and the device keeps only a hash that cannot be turned back. The browser does not keep the password, it gets a pass that ends after a while. When one of the passwords changes, everyone has to sign in again.

### Telegram bot
1. Create a bot with [@BotFather](https://t.me/BotFather) and copy its token.
2. Enter the token under **Remote Network → Telegram Bot** (headless: `STEAMFORGE_TELEGRAM_TOKEN`, stored encrypted) and turn the bot on.
3. Write any message to the bot. Your name then appears in the app, and **Allow** gives you access (headless: write `STEAMFORGE_TELEGRAM_USERS=<your numeric id>` into the `.env` file, the log shows the id).

Only allowed users get an answer, and only in a private chat. `/menu` shows the accounts with buttons, every `!command` works as well, and notifications such as "no cards left" are sent to the owners of the bot. Use the token on one device only.

| Command | What it does |
| :--- | :--- |
| `/menu` | Accounts and buttons. |
| `/service` | Address of the tunnel, the tunnel and the SteamForge service. |
| `/newtunnel` | Restarts the tunnel and shows the new address. |
| `/addaccount` | Connects a new Steam account with a QR code. |
| `/qr <account>` | Signs in to an existing account again with a QR code. |
| `/users`, `/adduser <number or @name>` | Who can use the bot (owners only). |
| `/security`, `/lock` | Safety settings (owners only), locks the bot at once. |
| `/check` | Error check and repair. |

- **Who can use it:** There are three levels. An *owner* can do everything and manages users and safety. A person with *full* rights uses all commands and the Mini App. A *limited* person sees the status, starts and pauses farming, and connects or stops an account. Whoever is added starts as limited.
- **Adding a person:** By number, by `@name` or from Telegram's own contact list. Telegram does not tell bots the number behind a name: if the bot has not seen that person yet, it waits 24 hours for the `@name`, and asks you once the person writes to it.
- **Ids in a file:** With `STEAMFORGE_TELEGRAM_USERS=123,456` in the `.env` file, only these numbers are owners after every start. To shut out the people added in the bot as well, turn on **Safety → Owners only**.
- **Several Steam accounts:** The bot sends the QR code and changes the picture whenever Steam renews the code. Scan it with the Steam mobile app. The code is deleted from the chat after the sign-in, and when you give up, the new account is not added.

- **Mini App:** While the tunnel is on, the **SteamForge** button next to the message box opens the web interface inside Telegram. It asks for no password: Telegram confirms who you are, and only allowed users get in.
- **Tunnel and service (`/service`):** Shows the address of the tunnel, restarts the tunnel or turns it off. **Stop SteamForge** disconnects the accounts and closes the web interface and the tunnel. The bot keeps running, and **Start SteamForge** brings everything back. It stays stopped after a restart of the device.
- **PIN lock:** Choose a PIN of 6-12 digits on the **Safety** page. The bot locks itself after the time you choose without use (5 minutes to 4 hours). While it is locked, commands, buttons and signing in to the Mini App need the PIN. After five wrong tries it is blocked for 15 minutes and the owners are told. A PIN that is typed as a message is deleted from the chat.
- **More safety settings:** Turn off 2FA codes and confirmations in bot messages, turn off the Mini App, end the web sessions, and see the latest actions. A 2FA code stays in the chat for 1 minute. The 2FA setting does not cover the pages of the Mini App, turn off the Mini App for those. If you forget the PIN, write a new `STEAMFORGE_TELEGRAM_PIN` into the `.env` file and start the program again.
- **Groups:** The bot leaves every group and channel at once and tells you about it. To keep it from being added at all, send `/setjoingroups` to @BotFather, pick the bot and choose **Disable**.
- **Forwarded messages** are not commands. A stranger who writes gets no answer, and you are told at most once in 10 minutes.

### Cloudflare tunnel (access from the internet)
The tunnel opens the web interface through Cloudflare over HTTPS, without opening a port on your router. It needs:
- Cloudflare's free [`cloudflared`](https://developers.cloudflare.com/cloudflare-one/connections/connect-networks/downloads/) program (found automatically in `PATH`, or enter its path),
- a running IPC server with a password of **at least 12 characters**,
- a computer or Raspberry Pi. The tunnel does not run on Android.

Turn it on under **Remote Network → Access from the Internet**, or start with `--tunnel`. Without a token you get an address on `trycloudflare.com` that changes at every start. For a fixed address, create a tunnel in the Cloudflare dashboard that points to the IPC address, then enter its token (headless: `STEAMFORGE_TUNNEL_TOKEN`) and name (`--tunnel-hostname=`). Everyone who knows the address sees the sign-in page, so choose a strong password.

### Error check and repair
`/check` in the bot, the **Error Check** card on the **Log** page, the `!check` command and `steamforge-headless --check` all run the same check: storage and file permissions, the `.env` file, internet, clock, Telegram, Steam accounts, IPC, the address of the tunnel, plugins, and the errors of the last 24 hours.

Cloudflare can take a few minutes to publish a new `trycloudflare.com` address. The check says so, do not restart the tunnel in that time.

**Repair** (`!check repair`) corrects file permissions, opens the IPC server and the tunnel again, and reconnects accounts that ended in an error. Accounts that you stopped are left alone. The check runs only when you ask for it.

---

## 5. Raspberry Pi / Headless Server Setup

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
| `--telegram-users=<id,id>` / `--no-telegram` | Turns the Telegram bot on for these users only, or off. The token comes from `STEAMFORGE_TELEGRAM_TOKEN`. |
| `--tunnel` / `--tunnel-hostname=<name>` / `--no-tunnel` | Turns the Cloudflare tunnel on or off. The token for a fixed address comes from `STEAMFORGE_TUNNEL_TOKEN`. |
| `--language=<tr\|en>` | Language of the app, its replies and notifications. |
| `--check` | Runs the error check and exits, with exit code `1` when there is an error. Asks the program if it is running. |
| `--no-plugins` | Skips loading `.dll` plugins from `<data-dir>/plugins/`. |
| `-h`, `--help` | Prints CLI help and exits. |

The `--ipc-*`, `--lan-discovery`, `--telegram-*`, `--tunnel*` and `--language` values are saved and stay in effect when you later start without them. An unusable value (for example `--ipc-port=abc`) stops the start with an error, an unknown flag is reported and ignored.

### The `.env` file
Passwords, the bot token and the Telegram ids are read from a `.env` file in the data folder or next to the program. Example: [`docs/steamforge.env.example`](https://github.com/yildizmurat/steamforge/blob/main/docs/steamforge.env.example).

```bash
STEAMFORGE_IPC_PASSWORD=choose-a-strong-password
STEAMFORGE_TELEGRAM_TOKEN=token-from-BotFather
STEAMFORGE_TELEGRAM_USERS=123456789,987654321
STEAMFORGE_TELEGRAM_PIN=
```

`STEAMFORGE_WEB_PASSWORD` and `STEAMFORGE_TUNNEL_TOKEN` work as well. An environment variable wins over the file, a command line option over both. A wrong Telegram id or a weak PIN stops the start. Keep the file readable for yourself only (`chmod 600 .env`).

*(When running under `systemd` with no TTY, `stdin` closes immediately with 0 commands; SteamForge's EOF guard keeps the process alive whenever the IPC server is active.)*

### Installing the `systemd` Service
Copy [`docs/steamforge.service`](https://github.com/yildizmurat/steamforge/blob/main/docs/steamforge.service), adjust `User=`, fill in `/opt/steamforge/.env`, and enable it:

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
sudo tar -xzf SteamForge-v3.1.1-headless-linux-arm64.tar.gz -C /opt/steamforge
sudo cp docs/steamforge.env.example /opt/steamforge/.env   # fill it in
sudo chown -R pi:pi /opt/steamforge
sudo chmod 600 /opt/steamforge/.env
sudo cp docs/steamforge.service /etc/systemd/system/
sudo systemctl daemon-reload
sudo systemctl enable --now steamforge
sudo journalctl -u steamforge -f
```
