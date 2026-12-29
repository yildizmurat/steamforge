🇬🇧 **English** · [🇹🇷 Türkçe](Takas-Eslestirici-ve-MatchHub-TR)

# 1:1 Trade Matcher & MatchHub

SteamForge ships with its own **clean-room 1:1 card trade matcher** (`TradeMatcherEngine` + `TradeMatcherCoordinator`) and an optional, self-hosted coordination server (**`SteamForge.MatchHub`**). You do not depend on any third-party matching service such as SteamTradeMatcher.

---

## 1. How the Fairness Math Works (`sum(count^2)`)

SteamForge only inspects **Steam Community** items (`AppId = 753`, `ContextId = 6`) and groups them into strict buckets by:

`(RealAppId, ItemType, Rarity)`

Inside each bucket, a participant's duplicate imbalance is measured by the **convex potential function**:

`P = sum(count^2)` over every distinct item (`CanonicalKey`) in that bucket.

A **lower** `P` means copies are distributed more evenly across the badge set (closer to completing full sets).

### Concrete Examples (same game, same item type, same rarity)
- **Helpful swap (accepted):** You hold `[2, 0]` (`2` of Card A, `0` of Card B). `P = 2^2 + 0^2 = 4`. You give 1 Card A and receive 1 Card B → `[1, 1]`. `P = 1^2 + 1^2 = 2` (Δ = `-2`, strictly improves your set!).
- **Set-neutral swap (valid for incoming fair-trade check):** You hold `[2, 1]` (`P = 5`). Giving 1 Card A and receiving 1 Card B → `[1, 2]` (`P = 5`, Δ = `0`).
- **Set-degrading swap (rejected):** You hold `[2, 1]` (`P = 5`). Giving 1 Card B and receiving 1 Card A → `[3, 0]` (`P = 9`, Δ = `+4` — strictly **rejected**!).

### Hard Safety Guarantees
1. **Strict 1:1 per bucket:** Non-`753` items (e.g., CS2, TF2, Dota 2 skins/keys), cross-game swaps, foil-for-normal mismatches, and rarity mismatches are rejected.
2. **Keep at least 1 copy:** `BuildParticipant` keeps `keepMinimumPerItem = 1` by default and prefers keeping untradable copies first, so only **tradable surplus** (`total - 1`) is ever offered.
3. **No double-offering:** Source `AssetId`s are reserved when building a batch of swap plans so the same card is never queued into two simultaneous offers.
4. **Plugin veto hook:** Any loaded `IMatchingPlugin` can inspect `SwapProposalSnapshot` and veto outgoing offers; any `ITradePlugin` returning `TradeDecision.Reject` vetoes auto-accepting an incoming offer.
5. **Opt-in automation (all OFF by default):**
   - `AutoAcceptDonations = false`
   - `AutoAcceptFairMatches = false`
   - `AutoConfirmMatchTrades = false`

---

## 2. Supported Item Types (`MatchableItemType`)

By default, `MatchableTypes` only enables **`TradingCard`**. You can opt into any subset of:
- `TradingCard` *(default)*
- `FoilTradingCard`
- `Emoticon`
- `ProfileBackground`
- `Sticker`
- `ChatEffect`
- `MiniProfileBackground`
- `AvatarFrame`

*(Items classified as `Unknown` or missing `RealAppId` are ignored.)*

---

## 3. Four Match Sources

`TradeMatcherCoordinator` combines up to four sources:
1. **Local bots:** Other signed-in SteamForge bot profiles running in the same instance.
2. **Federated SteamForge peer nodes:** Authenticated SteamForge instances added on the **Remote Network** tab (over LAN, ZeroTier, Tailscale, or WireGuard), queried via `GET /api/v1/match/listings`.
3. **Self-hosted `SteamForge.MatchHub`:** A lightweight central directory you run for your own devices or trusted friend group (`MatchHubEnabled` + `MatchHubUrl` + optional API key).
4. **Incoming Steam trade offers:** Checked with `TradeMatcherEngine` when you run `!trades` or enable `AutoAcceptDonations` / `AutoAcceptFairMatches`.

> **Tip:** Set your bot's `TradeToken` (the `token=...` parameter from your Steam Trade URL) so peers and MatchHub bots that are not on your Steam friends list can send you swap offers.

### Running via Console
- `!inventory` — Refresh inventory and count tradable duplicates.
- `!match` — Scan all enabled sources without sending offers (uses cached inventories).
- `!matchrun` — Refresh inventories, compute plans, and send up to **5** swap offers per run (1.5-second spacing).

---

## 4. Self-Hosting `SteamForge.MatchHub`

`SteamForge.MatchHub` is a standalone, zero-UI HTTP server that coordinates surplus listings in memory (TTL-expiring).

### Privacy Model
- Stores **only** public surplus/owned card metadata (`RealAppId`, `ItemType`, `CanonicalKey`, `Rarity`, `OwnedCount`, `SurplusCount`, sample IDs) and your Steam `TradeToken` in RAM.
- Steam passwords, `refreshToken`, `accessToken`, and 2FA secrets are **never** transmitted to or stored by MatchHub.
- Actual trade offers are always sent directly from each bot to Steam's servers.
- Built-in limits: **2 MB** max request body, **5,000** max active participants, TTL clamped to **5–1,440 minutes** (default `120`).

### CLI Usage
```bash
export MATCHHUB_API_KEY="your-private-group-key"
./steamforge-matchhub --host=0.0.0.0 --port=12430 --ttl-minutes=120
```

| Flag | Default | Description |
| :--- | :--- | :--- |
| `--host=<ip>` | `0.0.0.0` | Interface address to bind. |
| `--port=<port>` | `12430` | Listening TCP port. |
| `--api-key=<key>` | `$MATCHHUB_API_KEY` | Optional shared secret required in the `X-MatchHub-Key` header. If empty, the hub accepts unauthenticated peers (use only on a private LAN/ZeroTier/Tailscale network). |
| `--ttl-minutes=<min>` | `120` | Announcement expiry in minutes (`5`–`1440`, values outside are moved to the nearest limit). |
| `-h`, `--help` | — | Prints usage help and exits. |

### HTTP API Endpoints
When `MATCHHUB_API_KEY` (or `--api-key`) is configured, include `X-MatchHub-Key: <key>` on authenticated requests.

| Method & Path | Description |
| :--- | :--- |
| `GET /api/v1/health` | Returns server status, active participant count, and active surplus count. |
| `POST /api/v1/match/announce` | Publishes or refreshes a bot's `MatchHubAnnouncement` JSON payload. |
| `GET /api/v1/match/peers?excludeSteamId=<id>` | Lists other currently active participants (optionally excluding the caller's SteamID64). |
| `GET /api/v1/match/suggest/{steamId64}` | Returns server-computed 1:1 swap suggestions for the given SteamID64. |
| `DELETE /api/v1/match/announce/{participantId}` | Removes a participant's announcement immediately. |

### `systemd` Unit (Raspberry Pi / Linux)
A ready-to-use service file is provided at [`docs/steamforge-matchhub.service`](https://github.com/yildizmurat/steamforge/blob/main/docs/steamforge-matchhub.service):

```ini
[Unit]
Description=SteamForge MatchHub 1:1 Card Swap Coordinator
After=network-online.target zerotier-one.service tailscaled.service
Wants=network-online.target

[Service]
Type=simple
User=pi
WorkingDirectory=/opt/steamforge
Environment=MATCHHUB_API_KEY=CHANGE_ME_GROUP_KEY
ExecStart=/opt/steamforge/steamforge-matchhub --host=0.0.0.0 --port=12430 --ttl-minutes=120
Restart=on-failure
RestartSec=10

[Install]
WantedBy=multi-user.target
```

Enable and monitor it:
```bash
sudo cp docs/steamforge-matchhub.service /etc/systemd/system/
sudo systemctl daemon-reload
sudo systemctl enable --now steamforge-matchhub
sudo journalctl -u steamforge-matchhub -f
```
