🇬🇧 **English** · [🇹🇷 Türkçe](Baslangic-TR)

# Getting Started

This guide covers downloading **SteamForge v3.0.0**, verifying checksums, installing on each platform, signing in to Steam for the first time, and locating your data directory.

## 1. Download a Release (`v3.0.0`)

Grab the prebuilt package for your device from [GitHub Releases](https://github.com/yildizmurat/steamforge/releases/tag/v3.0.0):

| Platform / Role | File | Size (approx.) | Notes |
| :--- | :--- | :--- | :--- |
| **Android** (API 26+, multi-ABI) | `SteamForge-v3.0.0-android.apk` | ~70 MB | Android 8.0 or newer; `targetSdk 36`. |
| **Windows x64** (Desktop GUI) | `SteamForge-v3.0.0-windows-x64.zip` | ~74 MB | Self-contained; no separate `.NET` install needed. |
| **Linux x64** (Desktop GUI) | `SteamForge-v3.0.0-linux-x64.tar.gz` | ~47 MB | Self-contained; requires X11 or Wayland. |
| **Raspberry Pi / ARM64** (Headless) | `SteamForge-v3.0.0-headless-linux-arm64.tar.gz` | ~32 MB | No UI or Skia; ideal for 64-bit Raspberry Pi OS. |
| **Linux x64** (Headless) | `SteamForge-v3.0.0-headless-linux-x64.tar.gz` | ~34 MB | No UI or Skia; ideal for VPS/servers. |
| **Windows x64** (Headless) | `SteamForge-v3.0.0-headless-windows-x64.zip` | ~34 MB | CLI + IPC server only. |
| **MatchHub** (ARM64 / Linux / Win) | `SteamForge-v3.0.0-matchhub-*.{tar.gz,zip}` | ~32–34 MB | Optional self-hosted 1:1 trade coordinator. |
| **Sample C# Plugin** | `SteamForge.SamplePlugin-v3.0.0.dll` | ~17 KB | Drop into `<data-dir>/plugins/`. |
| **Checksums** | `SHA256SUMS.txt` | ~1 KB | Verify downloaded archives before running. |

### Verifying `SHA256SUMS.txt`

**Linux / macOS:**
```bash
sha256sum -c SHA256SUMS.txt --ignore-missing
```

**Windows (PowerShell):**
```powershell
Get-FileHash .\SteamForge-v3.0.0-windows-x64.zip -Algorithm SHA256
```
Compare the output against the matching line in `SHA256SUMS.txt`.

## 2. Platform Installation

### Android
1. Download `SteamForge-v3.0.0-android.apk` on your phone.
2. Allow installing unknown apps for your browser or file manager if prompted, then install.
3. Grant notification permission on Android 13+ (API 33+) so the foreground idling service notification and wishlist discount alerts can be displayed.
4. For long sessions, optionally exempt **SteamForge** from aggressive battery optimization in Android settings and enable **Keep Wake Lock** in app settings if needed.

> **Upgrading from `v1.x` / `v2.0` (Kotlin):** `.NET Android` debug builds are signed with a different debug keystore than the legacy Gradle builds, even though the package ID (`com.steamidler.app`) is unchanged. Uninstall the older debug APK first before installing `v3.0.0` (or sign your own release build with a persistent keystore).

### Windows x64
1. Extract `SteamForge-v3.0.0-windows-x64.zip` to a folder such as `SteamForge`.
2. Run `SteamForge.exe` for the desktop UI (or run `SteamForge.exe --headless` / use the separate `SteamForge-v3.0.0-headless-windows-x64.zip` package for CLI/IPC mode).

### Linux x64 (Desktop)
```bash
mkdir -p ~/steamforge && tar -xzf SteamForge-v3.0.0-linux-x64.tar.gz -C ~/steamforge
cd ~/steamforge
./SteamForge
```

### Raspberry Pi / Linux Server (Headless)
```bash
mkdir -p ~/steamforge && tar -xzf SteamForge-v3.0.0-headless-linux-arm64.tar.gz -C ~/steamforge
cd ~/steamforge
export STEAMFORGE_IPC_PASSWORD="choose-a-strong-password"
./steamforge-headless --ipc-host=0.0.0.0 --ipc-port=1242 --lan-discovery
```
See [Remote Control, Raspberry Pi & VPN](Remote-Control-and-Raspberry-Pi) for the full `systemd` setup and ZeroTier/Tailscale instructions.

## 3. First Sign-In

SteamForge connects to Steam using **SteamKit2's** modern authentication flow. Two sign-in options are supported:

1. **Username & Password:** Enter your Steam account name and password, then complete whichever Steam Guard prompt Steam requests (Steam Guard Mobile App approval, 5-character device code, or email code).
2. **QR Code:** Select QR sign-in and scan the code directly using the official Steam mobile app.

Your Steam password is **never** saved to disk. When **Remember Session** (`RememberSession = true`) is enabled, only Steam's `refreshToken` is encrypted and stored locally so future launches reconnect automatically.

> **Tip:** To connect via WebSocket instead of raw TCP on restrictive networks, change `ProtocolPreference` from `Auto` to `WebSocket` in **Settings**.

## 4. Data Directories & Files

By default (`FilePermissions.ResolveDefaultDataDir`), SteamForge stores its configuration, encrypted session data, and plugins in:

| Platform | Default Data Directory |
| :--- | :--- |
| **Windows** | `%LOCALAPPDATA%\SteamForge` |
| **Linux** | `$XDG_CONFIG_HOME/steamforge` (or `~/.config/steamforge`) |
| **macOS** | `~/Library/Application Support/SteamForge` |
| **Android** | App private `FilesDir` + `SharedPreferences` (`steam_idler_secure_prefs`, `steam_idler_settings_prefs`) |

On Desktop and Headless, you can override the path using `--data-dir=<path>`. Inside `<data-dir>` you will find:
- `session.json` — AES-256-GCM encrypted refresh tokens, 2FA secrets, BGR keys, and IPC/MatchHub passwords.
- `session.key` — 256-bit random local encryption key (`0600` POSIX permissions on Linux/macOS; `0700` on the directory).
- `settings.json` — Per-bot preferences, priority queues, blacklists, wishlist items, and plugin enable/disable state.
- `plugins/` — Drop compiled `.NET 10` plugin `.dll` assemblies here.

## 5. Next Steps
- Start farming cards or boosting hours: [Card Farming & Hour Boosting](Card-Farming-and-Hour-Boosting)
- Add extra Steam accounts and run `!commands`: [Commands, Multi-Bot, 2FA & BGR](Commands-and-Multi-Bot)
- Trade duplicate cards 1:1 with your own bots or friends: [1:1 Trade Matcher & MatchHub](Trade-Matcher-and-MatchHub)
