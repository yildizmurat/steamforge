🇬🇧 **English** · [🇹🇷 Türkçe](Komutlar-ve-Coklu-Bot-TR)

# Commands, Multi-Bot, 2FA & BGR

SteamForge includes a clean-room multi-bot manager and an **ArchiSteamFarm-style `!command` console** shared across:
- The **Desktop / Android UI console**
- The **Headless CLI REPL** (`steamforge-headless`)
- The **HTTP IPC API** (`POST /api/v1/command` and ASF-compatible `POST /Api/Command`) and the **web interface**
- The **Telegram bot** (allowed users only)
- Any dynamically loaded **`ICommandPlugin`**

Commands accept an optional leading `!` (e.g., `!status` and `status` both work), and leading UTF-8 BOMs or surrounding whitespace are trimmed automatically.

---

## 1. Multi-Bot Isolation & Targeting

SteamForge always starts with a default `main` bot and lets you create unlimited additional bot profiles. Each bot has its own isolated key prefix in encrypted storage (`PrefixedKeyValueStorage`), meaning:
- Separate Steam refresh token and active session
- Separate 2FA authenticator secrets (`.maFile`)
- Separate BGR CD-key queue
- Separate settings, blacklist, priority queue, and card-farming status

### Target Specifiers
Commands that accept an optional `[bot]` argument support:

| Target | Meaning |
| :--- | :--- |
| *(omitted)* | The currently active/selected bot. |
| `ASF` or `*` | All configured bots. |
| `bot1` | Single bot matching name or ID (case-insensitive). |
| `bot1,bot2` | Comma-separated list of bots. |

### Controlling Several Accounts
All accounts can run at the same time. The overview and the **Bots & ASF** page, the web interface and the Telegram bot show every account with its own buttons, plus buttons for all accounts at once. `!start ASF` signs in to several accounts one after the other. Two bots cannot use the same Steam account at the same time, the app warns you about it. In the Telegram bot, `/addaccount` connects a new account with a QR code.

---

## 2. Full Command Reference

### General & Bot Lifecycle
| Command | Aliases | Usage | Description |
| :--- | :--- | :--- | :--- |
| `!help` | `!h`, `!?` | `!help` | Lists built-in commands plus any commands registered by loaded C# plugins. |
| `!version` | `!v` | `!version` | Displays SteamForge version and `.NET` runtime version. |
| `!bots` | — | `!bots` | Lists all bot profiles, marking the active bot with `*`. |
| `!select` | — | `!select <bot>` | Makes a bot the selected one. |
| `!addbot` | — | `!addbot <name>` | Adds a bot profile. |
| `!qr` | — | `!qr <bot>` | Starts a QR sign-in and prints the link for the Steam mobile app. |
| `!removebot` | — | `!removebot <bot> confirm` | Deletes a bot **with its session, 2FA keys, CD keys and settings on the disk**. Cannot be undone. |
| `!purge` | — | `!purge [confirm]` | Lists data left on the disk by bots deleted in older versions. With `confirm` it is erased for good. |
| `!status` | — | `!status [bot]` | Shows connection, idling/farming state, remaining cards, and wallet for target bot(s). |
| `!statusall` | `!sa` | `!sa` | Shortcut for showing status of all bots. |
| `!check` | `!denetim` | `!check [repair]` | Runs the error check. `repair` fixes what it can. |
| `!start` | — | `!start [bot]` | Starts/reconnects the bot's Steam session. |
| `!stop` | — | `!stop [bot]` | Stops idling and logs out without deleting the saved session token. |
| `!restart` | — | `!restart [bot]` | Triggers an immediate reconnect. |
| `!nick` | — | `!nick [bot] <new name>` | Updates the Steam profile display name (persona name). |
| `!exit` | — | `!exit` | Requests clean shutdown of SteamForge (useful in headless CLI/IPC). |

### Card Farming, Hour Boosting & Queues
| Command | Aliases | Usage | Description |
| :--- | :--- | :--- | :--- |
| `!farm` | — | `!farm [bot]` | Starts card farming using the bot's configured strategy and sort order. |
| `!boost` | — | `!boost [bot]` | Starts hour boosting with the games selected on the **Boost Hours** page. |
| `!pause` | `!pause~` | `!pause [bot] [seconds]` | Pauses idling indefinitely, or for `<seconds>` if a positive number is supplied. |
| `!resume` | — | `!resume [bot]` | Resumes a paused idling session. |
| `!reset` | — | `!reset [bot]` | Stops idling and clears the active playing status. |
| `!play` | — | `!play [bot] <ids\|"title">` | Starts hour boosting one or more AppIDs (comma-separated, up to 32) and/or a custom non-Steam game title in quotes. |
| `!bl` | — | `!bl [bot]` | Prints the card-farming blacklist (excluded AppIDs). |
| `!bladd` | — | `!bladd [bot] <appId...>` | Adds one or more AppIDs to the blacklist. |
| `!blrm` | — | `!blrm [bot] <appId...>` | Removes AppIDs from the blacklist. |
| `!iq` | — | `!iq [bot]` | Prints the card-farming priority queue (in order). |
| `!iqadd` | — | `!iqadd [bot] <appId...>` | Appends AppIDs to the priority queue. |
| `!iqrm` | — | `!iqrm [bot] <appId...>` | Removes AppIDs from the priority queue. |

### Licenses, CD Keys & BGR
| Command | Usage | Description |
| :--- | :--- | :--- |
| `!addlicense` | `!addlicense [bot] <appId1,appId2>` | Claims free-on-demand Steam licenses for the given AppIDs. |
| `!redeem` | `!redeem [bot] <KEY1,KEY2>` | Redeems Steam CD keys immediately (keys are masked in command output and logs). |
| `!bgr` | `!bgr [bot]` | Shows BGR queue summary (unused, used, total, running/stopped). |
| `!bgradd` | `!bgradd [bot] <keys...>` | Adds CD keys to the bot's encrypted BGR queue. |
| `!bgrstart` | `!bgrstart [bot]` | Starts rate-limited background key redemption. |
| `!bgrstop` | `!bgrstop [bot]` | Stops the background key redeemer. |
| `!bgrclear` | `!bgrclear [bot]` | Removes completed entries (used/duplicate/invalid/already owned) from BGR. |

### Account, 2FA, Community & Inventory
| Command | Usage | Description |
| :--- | :--- | :--- |
| `!2fa` | `!2fa [bot]` | Generates the current 5-character Steam Guard TOTP code and seconds remaining in the 30-second window. |
| `!2faok` | `!2faok [bot]` | Accepts all pending Steam mobile confirmations (requires `identity_secret`). |
| `!balance` | `!balance [bot]` | Shows formatted Steam Wallet balance. |
| `!points` | `!points [bot]` | Shows Steam Points balance. |
| `!owns` | `!owns [bot] <appId...>` | Checks whether the bot owns each AppID in its cached library (`VAR` / `YOK`). |
| `!unpack` | `!unpack [bot]` | Unpacks all Steam booster packs in inventory. |
| `!explore` | `!explore [bot] [count]` | Explores `count` Steam discovery queues (default `1`). |
| `!trades` | `!trades [bot]` | Evaluates incoming trade offers using your enabled auto-accept settings (`AutoAcceptDonations` / `AutoAcceptFairMatches`). |
| `!inventory` | `!inventory [bot]` | Refreshes Steam Community inventory (`753/6`) and reports total items and tradable duplicates. |

### 1:1 Trade Matcher & Plugins
| Command | Usage | Description |
| :--- | :--- | :--- |
| `!match` | `!match [bot]` | Scans for fair 1:1 card swaps using cached inventories (dry run — does not send offers). |
| `!matchrun` | `!matchrun [bot]` | Refreshes inventories, scans for 1:1 swaps, and sends up to **5** swap offers per run (with a 1.5s delay between offers). |
| `!plugins` | `!plugins` | Lists discovered C# plugins, their load state, version, ID, and capabilities. |
| `!plugin` | `!plugin reload \| enable <id> \| disable <id>` | Reloads all plugins from `<data-dir>/plugins/` or enables/disables a specific plugin by ID. |

> **Tip:** Quote arguments containing spaces, for example `!play main 730 "Working on SteamForge"` or `!nick main "My Bot"`.

---

## 3. Built-In 2FA (`.maFile`) & Mobile Confirmations

Each bot can optionally store Steam Guard Mobile Authenticator secrets imported from a `.maFile` JSON (or entered manually):
- `shared_secret` — Required to compute 5-character Steam Guard TOTP codes (`!2fa` and automatic display in UI).
- `identity_secret` — Required to list and accept/cancel Steam mobile trade & market confirmations (`!2faok` and `AutoConfirmMatchTrades`).
- `device_id` — Authenticator device identifier (`android:...`).
- `revocation_code` — Optional backup metadata (stored encrypted, never logged).

> **Security:** `.maFile` secrets are encrypted with **AES-256-GCM** inside `session.json` (or `AndroidKeyStore` on Android) and automatically redacted from logs. Never share your `shared_secret`, `identity_secret`, or `session.key`.

---

## 4. BGR (Background Games Redeemer)

BGR lets you paste bulk Steam CD keys and redeem them safely in the background without hitting Steam's burst rate limits:
- Every queued key is stored **encrypted** in the bot's secure store and **masked** in logs/command output.
- Each entry is tracked with one of five states: `Unused`, `Used`, `Duplicate`, `Invalid`, or `AlreadyOwned`.
- If Steam returns a rate-limit response, BGR backs off gracefully instead of burning attempts.
- Enable `AutoStartBgr = true` to resume unfinished queues automatically when the bot signs in.
- Run `!bgrclear` (or use the UI button) to prune processed entries while keeping `Unused` keys intact.
