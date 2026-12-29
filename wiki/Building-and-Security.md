🇬🇧 **English** · [🇹🇷 Türkçe](Derleme-ve-Guvenlik-TR)

# Building & Security

This page documents building **SteamForge** from source across all supported platforms, the encryption & privacy architecture, every external network endpoint contacted by the app, and common FAQs.

---

## 1. Building from Source

### Prerequisites
- **`.NET 10 SDK`** (tested with `.NET 10.0.405` LTS).
- **For Android APK builds only:**
  - `.NET` Android workload: `dotnet workload install android`
  - **JDK 17**
  - **Android SDK** with `platforms;android-36` and `build-tools;36.0.0`

### Clone
```bash
git clone https://github.com/yildizmurat/steamforge.git
cd steamforge
```

### Run Tests
```bash
dotnet test tests/SteamForge.Tests/SteamForge.Tests.csproj -c Release
```

### Build Desktop GUI (Windows / Linux)
```bash
dotnet build src/SteamForge.Desktop/SteamForge.Desktop.csproj -c Release

# Self-contained publish examples:
dotnet publish src/SteamForge.Desktop/SteamForge.Desktop.csproj -c Release -r win-x64 --self-contained -o publish/win-x64
dotnet publish src/SteamForge.Desktop/SteamForge.Desktop.csproj -c Release -r linux-x64 --self-contained -o publish/linux-x64
```

### Cross-Publish Headless for Raspberry Pi (`linux-arm64`)
```bash
dotnet publish src/SteamForge.Headless/SteamForge.Headless.csproj -c Release -r linux-arm64 --self-contained -p:PublishSingleFile=true -o publish/headless-arm64
dotnet publish src/SteamForge.Headless/SteamForge.Headless.csproj -c Release -r linux-x64 --self-contained -p:PublishSingleFile=true -o publish/headless-linux-x64
dotnet publish src/SteamForge.Headless/SteamForge.Headless.csproj -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -o publish/headless-win-x64
```

### Publish Self-Hosted `SteamForge.MatchHub`
```bash
dotnet publish src/SteamForge.MatchHub/SteamForge.MatchHub.csproj -c Release -r linux-arm64 --self-contained -p:PublishSingleFile=true -o publish/matchhub-arm64
dotnet publish src/SteamForge.MatchHub/SteamForge.MatchHub.csproj -c Release -r linux-x64 --self-contained -p:PublishSingleFile=true -o publish/matchhub-linux-x64
dotnet publish src/SteamForge.MatchHub/SteamForge.MatchHub.csproj -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -o publish/matchhub-win-x64
```

### Build Android APK (`net10.0-android`)
```bash
dotnet build src/SteamForge.Android/SteamForge.Android.csproj -c Release -f net10.0-android
```
*(For CI automation details and release packaging, see [`.github/workflows/release.yml`](https://github.com/yildizmurat/steamforge/blob/main/.github/workflows/release.yml).)*

---

## 2. Security & Encryption Architecture

### Credential Handling
- Your **Steam password is never stored** on disk or in logs.
- Persistent secrets (Steam `refreshToken`, 2FA `shared_secret` / `identity_secret` / `revocation_code`, BGR CD keys, IPC password, Telegram and tunnel tokens, and MatchHub API key) are encrypted individually with **AES-256-GCM** before being written to storage.

### AES-256-GCM Wire Format
Every encrypted value (`AesGcmFileCipher`) is stored as Base64 encoding of:

```text
[1-byte nonceLen (12)] || [12-byte random nonce] || [ciphertext] || [16-byte GCM auth tag]
```

- **Android:** Keys are managed inside hardware-backed **`AndroidKeyStore`** under alias `steam_idler_session_aes256_gcm`, and encrypted values live in app-private `SharedPreferences` (`steam_idler_secure_prefs`).
- **Linux / macOS:** A random 256-bit key is generated at `<data-dir>/session.key` with owner-only POSIX permissions (`0600` on files, `0700` on the data directory via `File.SetUnixFileMode`).
- **Windows:** Stored in user-private `%LOCALAPPDATA%\SteamForge\session.key` and `session.json` (or your custom `--data-dir`).

### Log Redaction
SteamForge's `LogBuffer` automatically redacts sensitive patterns such as `steamLoginSecure`, JWTs, `access_token`, `sessionid`, `shared_secret`, `identity_secret`, and IPC authorization headers before emitting log entries to the UI, console, or `/api/v1/logs`. CD keys in BGR and `!redeem` responses are masked via `BgrManager.MaskKey`.

### IPC & Network Hardening
- IPC defaults to **disabled** and loopback-only (`127.0.0.1:1242`).
- Non-loopback binds require a password of **≥ 6 characters**, verified with `CryptographicOperations.FixedTimeEquals`.
- Max request body: `1 MB` (IPC) / `2 MB` (MatchHub).
- IPC only answers this device, the local network and private VPNs. Without a password, foreign websites are refused.
- The Telegram bot only answers the users you allowed, only in private chats, and leaves groups by itself. Sign-ins to the Mini App are checked with Telegram's signature.
- The owners of the bot can be fixed with the `.env` file. People who are added start with limited rights, and only owners change users and safety settings.
- The optional PIN of the bot is kept as a hash (PBKDF2). After five wrong tries it is blocked for 15 minutes.
- The `.env` file is only read. The program warns when other users of the device can read it, and reports bad lines without their values.
- The separate web sign-in password only opens the web interface and is stored as a hash (PBKDF2).
- The Cloudflare tunnel needs an IPC password of at least 12 characters.
- Deleting a bot erases its session, 2FA keys, CD keys and settings from the disk.
- **Never** expose plain HTTP IPC (`1242`) directly to the public internet; use LAN, ZeroTier, Tailscale, WireGuard, or the built-in Cloudflare tunnel.

### External Network Endpoints
SteamForge has **zero telemetry or analytics**. It only contacts:

| Host / Service | Purpose | When Called |
| :--- | :--- | :--- |
| Steam CM servers (SteamKit2) | Auth, owned games, idling, achievements, CD keys, wallet, broadcasts | When a bot connects / runs |
| `steamcommunity.com` / `api.steampowered.com` / `store.steampowered.com` | Badges, inventory (`753/6`), trade offers, wishlist, store prices, discovery queue, Steam Points, confirmations | On demand or scheduled refresh |
| `open.er-api.com` | Primary currency exchange rates for wishlist conversion | When wishlist FX refreshes |
| `frankfurter.app` | Fallback FX rates if `open.er-api.com` is unavailable | Only on primary FX failure |
| `dropsalerts.com` | Public Twitch & Kick drop campaigns (informational only) | Only when viewing/refreshing Drops |
| `api.telegram.org` | Telegram bot | Only while the Telegram bot is on |
| Cloudflare (through your own `cloudflared`) | Web interface from the internet | Only while the tunnel is on |
| User-configured peer nodes & `MatchHubUrl` | Remote IPC and optional 1:1 card matching | Only when explicitly configured by you |

---

## 3. Frequently Asked Questions (FAQ)

**Can I run SteamForge while playing a game on my PC?**
Yes. By default `AutoPauseOnOtherSession = true` and `AutoResumeAfterOtherSession = true`, so SteamForge pauses idling automatically when you start playing on the official Steam client and resumes when you finish.

**Why won't `SteamForge-v3.1.1-android.apk` install over `v3.1.0` or older?**
From `v3.1.1` on, every release APK carries the same signature and installs over the previous one. `v3.1.0` and older are signed differently: uninstall them once first. This erases their sign-in and settings on the phone.

**Why are some achievements locked/read-only?**
Steam flags server-controlled achievements and stats with `permission != 0`. SteamForge marks these read-only and refuses to send spoofed writes.

**Does SteamForge automatically watch Twitch or Kick streams for drops?**
No. The Drops tab is strictly informational — it lists active campaigns, highlights games you own, and links to official Twitch/Kick pages.

**Why does `steamforge-headless` refuse to start with `--ipc-host=0.0.0.0`?**
For safety, binding outside `127.0.0.1` requires an IPC password of at least 6 characters via `STEAMFORGE_IPC_PASSWORD` or `--ipc-password=...`.

**Can I use SteamForge without a Raspberry Pi or MatchHub?**
Yes. Both are completely optional. You can run SteamForge standalone on Android, Windows, or Linux, and match cards across your own local bots or peer devices without running MatchHub.
