🇬🇧 **English** · [🇹🇷 Türkçe](Basarimlar-Istek-Yayin-Droplar-TR)

# Achievements, Wishlist, Broadcast & Drops

Beyond card farming and multi-bot automation, SteamForge includes four built-in utility modules.

---

## 1. Achievements & Stats (SAM-Style)

SteamForge reads and updates game achievements and statistics directly through SteamKit2 using **`CMsgClientGetUserStats`** (`EMsg.ClientGetUserStatsResponse`) and **`CMsgClientStoreUserStats2`** (`AchievementSchemaParser` parses Steam's binary `KeyValue` schema).

### Features
- Localized **Turkish and English** achievement display names and descriptions (when provided by the game's schema).
- Option to reveal or hide **hidden achievements**.
- Batch actions: unlock/lock individual achievements, select all, unlock all, lock all, invert, or reset before committing changes.
- Numeric stats editor supporting **`INT`**, **`FLOAT`**, and **`AVGRATE`** (`SteamStatType`), tracking `IncrementOnly` flags.

### Protected Items (Read-Only)
Achievements and stats flagged by Steam with **`permission != 0`** (server-controlled / game-server-protected, e.g., many Valve and multiplayer competitive titles) are strictly marked **read-only** (`IsProtected == true`) and cannot be modified by SteamForge.

> **Note:** Only modify achievements and stats on games you own and understand the rules for. Never run SteamForge's achievement writer simultaneously with an active multiplayer session using anti-cheat.

---

## 2. Wishlist, FX Conversion & Price Alerts

Track Steam wishlist discounts alongside your preferred **local currency** (`WishlistFxClient`).

### Features
- **Steam Sync + Manual AppIDs:** Syncs your Steam wishlist using `IWishlistService` and `IStoreBrowseService` (including 2024+ hashed store header images), and lets you add custom AppIDs manually (`IsManual = true`) even if they are not on your Steam wishlist.
- **Regional Store Pricing:** Choose your `StoreCountryCode` (default `TR`, which uses Steam's **MENA-USD** pricing) so Steam prices match what you actually pay.
- **Side-by-Side Local Currency:** Displays Steam's store price next to your chosen `DisplayCurrency` (default `TRY`; supports `TRY`, `USD`, `EUR`, `GBP`, and more).
  - Primary FX source: `open.er-api.com`
  - Automatic fallback: `frankfurter.app`
- **Target Prices & Periodic Alerts:**
  - Set a per-game target price in your local currency (`TargetPriceLocal`).
  - Configure `WishlistCheckIntervalMinutes` (default `30`, clamped `5`–`1440`) and `WishlistNotificationsEnabled` (default `true`).
  - Notifications fire when a game goes on sale (with a higher discount than previously notified) or drops to/below your target price.
  - Platform delivery: Android uses native OS notifications; Linux uses `notify-send`; macOS uses `osascript`; Headless prints `[ALARM]` lines to stdout; Windows displays alerts inside the app/logs.

---

## 3. Low-Bandwidth Steam Broadcast Watcher

Watch Steam broadcasts (such as Steam sale/event broadcasts) **without decoding video or audio** (`BroadcastClient`), keeping CPU and mobile data usage minimal.

### Quality Modes (`BroadcastQualityMode`)
| Mode | Behavior | Bandwidth |
| :--- | :--- | :--- |
| `HeartbeatOnly` *(default)* | Connects to the broadcast session and sends periodic viewer heartbeats only. | Ultra-low (a few KB per minute). |
| `LowestManifestAndSample` | Sends heartbeats plus fetches the lowest-bitrate DASH manifest and a single **64 KB** byte-range sample. | Very low (tens of KB per cycle). |

### Included Controls
- Live **Steam broadcast directory** browser (`LiveBroadcastCandidate`) or enter a broadcaster's SteamID64 manually.
- Real-time counters for **bytes downloaded**, **heartbeats sent**, detected **lowest bitrate (kbps)**, and session state.

---

## 4. Twitch & Kick Drops (Informational Only)

> **Strictly Informational Only:** SteamForge **never** automates watching streams, sending Twitch/Kick heartbeats, linking accounts, or claiming drops on Twitch or Kick. You always watch and claim drops yourself using the official Twitch/Kick apps or browser.

### How It Works (`DropsClient`)
- Queries public drop campaign feeds from:
  - `https://dropsalerts.com/api/twitch/drops`
  - `https://dropsalerts.com/api/kick/drops`
- Displays each campaign's game, platform (`Twitch` / `Kick`), status, start/end dates, reward items with required watch minutes, and direct links to official details and account-linking pages.
- Cross-references campaigns against your signed-in bot's Steam library to highlight **games you already own**.
- **Caching & Rate Limits:**
  - Uses HTTP `ETag` / `If-None-Match` (`304 Not Modified`) to minimize bandwidth.
  - Anonymous refresh cooldown: **6 minutes**.
  - Optional API key (`DropsAlertsApiKey`, sent via `X-API-Key` header): **65-second** cooldown.
  - On HTTP `429 Too Many Requests`, SteamForge preserves and displays the last cached campaign list instead of clearing it.
