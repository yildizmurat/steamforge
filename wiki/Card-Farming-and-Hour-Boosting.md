🇬🇧 **English** · [🇹🇷 Türkçe](Kart-Dusurme-ve-Saat-Kasma-TR)

# Card Farming & Hour Boosting

SteamForge's planner (`CardFarmPlanner`) implements clean-room trading card farming and hour boosting inspired by ArchiSteamFarm, Idle Master Extended, and Steam-Card-Farmer.

---

## 1. Farming Strategies (`CardFarmStrategy`)

SteamForge automatically filters your badges to non-foil badges (`!IsFoil`) with `CardsRemaining > 0`, removes blacklisted games, applies optional 2-hour refund protection, and applies your priority queue and sort order.

| Strategy | How It Works | Best For |
| :--- | :--- | :--- |
| **`Smart`** *(default)* | If one or more eligible games have reached `CardDropThresholdHours` (default `2.0h`), idles the **top 1** game solo so Steam drops cards at peak speed (`DroppingSolo`). Otherwise, warms up to **32 games simultaneously** (`WarmupMulti`) prioritizing your priority queue first, then games closest to the threshold (`PlaytimeDesc`). | Most users — fastest overall completion. |
| **`Solo`** | Always idles **1 game at a time** strictly following your sort order (`WarmupSolo` / `DroppingSolo`). | Cleanest Steam "Now Playing" status. |
| **`Multi`** | Idles up to **32 eligible games simultaneously** (`MultiAll`), regardless of playtime. | Maximizing parallel playtime across many titles. |
| **`FastCycle`** | Like `Smart` (warms up to 32 games below threshold, runs 1 game above threshold), **plus** triggers a brief stop/start flush cycle (`FastCycleFlushSeconds`, default `12s`, range `5–60s`) when checking drops (`DroppingFastCycle`) — similar to Idle Master's "Fast Mode". | Nudging Steam to settle pending card drops faster. |

### Early Drop Detection
In addition to periodic checks (`CardCheckIntervalMinutes`, default `15`, range `1–180`, minimum 60 seconds), SteamForge listens to Steam's **`ClientItemAnnouncements`** callback to detect newly dropped items early and refresh badge counts without waiting for the full timer.

---

## 2. All 12 Sort Orders (`CardSortOrder`)

Matches ArchiSteamFarm's `FarmingOrders` concept (tie-breakers ensure deterministic ordering):

| Enum Value | Order |
| :--- | :--- |
| `PlaytimeDesc` *(default)* | Most hours played first (then most cards remaining). |
| `PlaytimeAsc` | Fewest hours played first (then most cards remaining). |
| `CardsDesc` | Most remaining card drops first (then highest playtime). |
| `CardsAsc` | Fewest remaining card drops first (then highest playtime). |
| `NameAsc` | Alphabetical A → Z. |
| `NameDesc` | Alphabetical Z → A. |
| `AppIdAsc` | Lowest Steam AppID first. |
| `AppIdDesc` | Highest Steam AppID first. |
| `BadgeLevelDesc` | Highest badge level first (then highest playtime). |
| `BadgeLevelAsc` | Lowest badge level first (then highest playtime). |
| `Random` | Shuffled order. |
| `Unordered` | Keeps the order returned by Steam's badge page. |

---

## 3. Priority Queue, Blacklist & Refund Protection

- **Priority Queue (`!iq`, `!iqadd`, `!iqrm`):** AppIDs in your priority queue are always placed **ahead** of other games in the exact order you added them.
  - Enable **`IdlePriorityQueueOnly = true`** if you want SteamForge to farm **only** the games in your priority queue and stop once they finish.
- **Blacklist (`!bl`, `!bladd`, `!blrm`):** Excluded AppIDs are never selected for card farming.
- **2-Hour Refund Protection (`IdleRefundableGames`):**
  - Default is `true` (all games with drops are eligible).
  - Set **`IdleRefundableGames = false`** to automatically skip any game whose effective playtime (`PlaytimeHours + extraElapsedHours`) is under **`2.0` hours** (`RefundHoursLimit`), protecting Steam's standard 2-hour refund window.

---

## 4. Idle Behavior & Other-Session Safety

| Setting | Default | Description |
| :--- | :---: | :--- |
| `CardDropThresholdHours` | `2.0` | Hours threshold (`0.0–24.0`) separating warmup from solo card dropping. |
| `CardCheckIntervalMinutes` | `15` | Badge re-check interval (`1–180` minutes). |
| `FarmingDelayMinutes` | `0` | Delay before starting card farming (`0–120` minutes). |
| `AutoFarmOnLogin` | `false` | Automatically starts card farming when the bot signs in. |
| `HourBoostAfterFarming` | `true` | When all cards are farmed, continues with the games selected for hour boosting. Without a selection (or when `false`) the account stays signed in and idle. The app never closes itself, and you get a notification either way. |
| `AutoPauseOnOtherSession` | `true` | Automatically pauses idling when you launch a game from the real Steam client (unless `IgnoreClientStatus = true`). |
| `AutoResumeAfterOtherSession` | `true` | Automatically resumes idling after your other Steam session closes. |
| `AutoReconnect` | `true` | Reconnects automatically if Steam drops the connection. |
| `TargetDurationMinutes` | `0` | Optional auto-stop timer (`0` = unlimited, max `10080` = 7 days). |
| `BoostHoursOnly` | `false` | Boosts hours only between `BoostFromMinute` and `BoostUntilMinute`, every day. |
| `BoostFromMinute` / `BoostUntilMinute` | `0` / `480` | Start and end as minutes of the day (`480` = 08:00). The end may be on the next day. The same value twice means the whole day. |
| `PersonaPreference` | `Online` | Steam persona state while running: `Online`, `Away`, `Invisible`, or `Offline`. |
| `GamesPlayedWhileIdle` | `[]` | Up to 32 AppIDs to idle automatically **after** card farming finishes (phase `IdleWhileEmpty`). |
| `CustomGamePlayedWhileIdle` | `""` | Custom non-Steam game title displayed when `GamesPlayedWhileIdle` is active (or idle). |
| `KeepWakeLock` | `false` | *(Android only)* Holds a partial wake lock during idling to prevent aggressive CPU sleep. |

---

## 5. Hour Boosting (Up to 32 Games)

Steam allows reporting up to **32 concurrent `game_id`s** per session (`MaxConcurrentGames = 32`).

- **From the UI:** Pick up to 32 games from your library (sortable by `SelectedFirst`, `PlaytimeDesc`, `PlaytimeAsc`, `NameAsc`), optionally set a custom non-Steam title (`CustomHourBoostTitle`) and `TargetDurationMinutes`, then start. You can update the selected game list **live** while boosting.
- **Only at certain hours:** Turn on **Boost only at certain hours** on the Boost Hours page and enter a start and an end, for example `22:00` and `06:00`. Outside these hours the session shows **Waiting** and plays nothing. When they begin it goes on by itself, every day until you stop it.
  - The clock of the device that runs SteamForge counts, not the one of the browser.
  - Waiting time does not count towards `TargetDurationMinutes`.
  - It also applies when hour boosting takes over after card farming (`HourBoostAfterFarming`). It does not apply to card farming, `GamesPlayedWhileIdle` and `!play`.
  - If you pause by hand, it stays paused until you resume it.
- **From the Console / IPC:**
  ```text
  !play 730,440,570
  !play main 730 "Custom Status Title"
  !play ASF "Away from keyboard"
  !pause main 1800
  !resume main
  !reset main
  ```
