[🇬🇧 English](Card-Farming-and-Hour-Boosting) · 🇹🇷 **Türkçe**

# Kart Düşürme & Saat Kasma

SteamForge'un planlayıcısı (`CardFarmPlanner`), ArchiSteamFarm, Idle Master Extended ve Steam-Card-Farmer'dan esinlenilerek sıfırdan yazılmış kart düşürme ve saat kasma mantığı sunar.

---

## 1. Kart Düşürme Stratejileri (`CardFarmStrategy`)

SteamForge rozet listenizi otomatik olarak parlak olmayan (`!IsFoil`) ve `CardsRemaining > 0` olan oyunlara filtreler; kara listedeki oyunları çıkarır, isteğe bağlı 2 saatlik iade korumasını uygular ve ardından öncelik kuyruğunuz ile sıralama tercihinizi çalıştırır.

| Strateji | Nasıl Çalışır? | Kimler İçin? |
| :--- | :--- | :--- |
| **`Smart` (Akıllı)** *(varsayılan)* | `CardDropThresholdHours` (varsayılan `2.0` saat) eşiğine ulaşmış en az bir oyun varsa, Steam'in en hızlı şekilde kart düşürmesi için **en üstteki 1** oyunu tek başına çalıştırır (`DroppingSolo`). Aksi halde **aynı anda 32 oyuna kadar** ısıtma yapar (`WarmupMulti`); önce öncelik kuyruğundakileri, sonra eşiğe en yakın oyunları (`PlaytimeDesc`) seçer. | Çoğu kullanıcı — toplamda en hızlı bitiş. |
| **`Solo` (Tekli)** | Sıralamanıza göre her zaman **aynı anda yalnızca 1** oyunu çalıştırır (`WarmupSolo` / `DroppingSolo`). | En sade Steam "Şu An Oynuyor" durumu. |
| **`Multi` (Çoklu)** | Oynama süresine bakmaksızın uygun **32 oyuna kadar** aynı anda çalıştırır (`MultiAll`). | Birden fazla oyunda paralel süre biriktirmek isteyenler. |
| **`FastCycle` (Hızlı Döngü)** | `Smart` gibi çalışır (eşik altında 32'ye kadar ısıtma, eşik üstünde tekli düşürme), **ek olarak** kart kontrolünde kısa bir durdur/başlat tazelemesi (`FastCycleFlushSeconds`, varsayılan `12` sn, aralık `5–60` sn) uygular (`DroppingFastCycle`) — Idle Master'ın "Fast Mode" yaklaşımına benzer. | Bekleyen kart düşüşlerinin Steam tarafında daha çabuk işlenmesini istemek. |

### Erken Kart Düşüşü Algılama
Periyodik kontrollere (`CardCheckIntervalMinutes`, varsayılan `15`, aralık `1–180`, en az 60 saniye) ek olarak SteamForge, Steam'in **`ClientItemAnnouncements`** bildirimini dinler; yeni bir öğe düştüğünde tam süreyi beklemeden rozet sayımını erkenden tazeler.

---

## 2. 12 Sıralama Seçeneği (`CardSortOrder`)

ArchiSteamFarm'ın `FarmingOrders` mantığına karşılık gelir (eşitlik durumlarında kararlı ikincil sıralama uygulanır):

| Değer | Sıralama |
| :--- | :--- |
| `PlaytimeDesc` *(varsayılan)* | En çok oynanan önce (sonra kalan kartı en çok olan). |
| `PlaytimeAsc` | En az oynanan önce (sonra kalan kartı en çok olan). |
| `CardsDesc` | Kalan kart hakkı en çok olan önce (sonra en çok oynanan). |
| `CardsAsc` | Kalan kart hakkı en az olan önce (sonra en çok oynanan). |
| `NameAsc` | Alfabetik A → Z. |
| `NameDesc` | Alfabetik Z → A. |
| `AppIdAsc` | En küçük Steam AppID önce. |
| `AppIdDesc` | En büyük Steam AppID önce. |
| `BadgeLevelDesc` | En yüksek rozet seviyesi önce (sonra en çok oynanan). |
| `BadgeLevelAsc` | En düşük rozet seviyesi önce (sonra en çok oynanan). |
| `Random` | Karışık (rastgele) sıra. |
| `Unordered` | Steam rozet sayfasından gelen sırayı korur. |

---

## 3. Öncelik Kuyruğu, Kara Liste ve İade Koruması

- **Öncelik Kuyruğu (`!iq`, `!iqadd`, `!iqrm`):** Kuyruktaki AppID'ler eklediğiniz sırayla her zaman diğer oyunların **önüne** alınır.
  - **`IdlePriorityQueueOnly = true`** açıldığında SteamForge **yalnızca** öncelik kuyruğundaki oyunlardan kart düşürür ve bitince durur.
- **Kara Liste (`!bl`, `!bladd`, `!blrm`):** Hariç tutulan AppID'ler kart düşürme için asla seçilmez.
- **2 Saat İade Koruması (`IdleRefundableGames`):**
  - Varsayılan değer `true` (kart hakkı olan tüm oyunlar çalıştırılır).
  - **`IdleRefundableGames = false`** yapıldığında, etkin oynama süresi (`PlaytimeHours + extraElapsedHours`) **`2.0` saatin altında** (`RefundHoursLimit`) olan oyunlar otomatik olarak atlanır; Steam'in 2 saatlik iade hakkı korunur.

---

## 4. Çalışma Davranışı ve Diğer Oturum Güvenliği

| Ayar | Varsayılan | Açıklama |
| :--- | :---: | :--- |
| `CardDropThresholdHours` | `2.0` | Isıtma ile tekli kart düşürmeyi ayıran saat eşiği (`0.0–24.0`). |
| `CardCheckIntervalMinutes` | `15` | Rozet yeniden kontrol aralığı (`1–180` dakika). |
| `FarmingDelayMinutes` | `0` | Kart düşürmeyi başlatmadan önceki bekleme süresi (`0–120` dakika). |
| `AutoFarmOnLogin` | `false` | Bot giriş yaptığında kart düşürmeyi otomatik başlatır. |
| `HourBoostAfterFarming` | `true` | Kartlar bitince saat kasma için seçili oyunlarla devam eder. Seçim yoksa (veya `false` ise) hesap bağlı kalır ve boşta bekler. Uygulama kendini kapatmaz, her durumda bildirim gelir. |
| `AutoPauseOnOtherSession` | `true` | Resmi Steam istemcisinde oyun açtığınızda kasmayı otomatik duraklatır (`IgnoreClientStatus = true` değilse). |
| `AutoResumeAfterOtherSession` | `true` | Diğer Steam oturumunuz kapandığında otomatik devam eder. |
| `AutoReconnect` | `true` | Steam bağlantısı koptuğunda otomatik yeniden bağlanır. |
| `TargetDurationMinutes` | `0` | İsteğe bağlı otomatik durma süresi (`0` = sınırsız, en fazla `10080` = 7 gün). |
| `BoostHoursOnly` | `false` | Her gün yalnız `BoostFromMinute` ile `BoostUntilMinute` arasında saat kasar. |
| `BoostFromMinute` / `BoostUntilMinute` | `0` / `480` | Günün dakikası olarak başlangıç ve bitiş (`480` = 08:00). Bitiş ertesi güne sarkabilir. İkisi aynıysa bütün gün demektir. |
| `PersonaPreference` | `Online` | Çalışırken Steam durumu: `Online`, `Away`, `Invisible` veya `Offline`. |
| `GamesPlayedWhileIdle` | `[]` | Kart düşürme bittikten sonra otomatik çalıştırılacak en fazla 32 AppID (`IdleWhileEmpty` aşaması). |
| `CustomGamePlayedWhileIdle` | `""` | `GamesPlayedWhileIdle` etkinken (veya boştayken) gösterilecek özel Steam dışı oyun başlığı. |
| `KeepWakeLock` | `false` | *(Yalnızca Android)* Kasma sırasında agresif CPU uykusunu önlemek için kısmi uyandırma kilidi tutar. |

---

## 5. Saat Kasma (32 Oyuna Kadar)

Steam bir oturumda aynı anda en fazla **32 `game_id`** bildirilmesine izin verir (`MaxConcurrentGames = 32`).

- **Arayüzden:** Kütüphanenizden en fazla 32 oyun seçin (`SelectedFirst`, `PlaytimeDesc`, `PlaytimeAsc`, `NameAsc` ile sıralayabilirsiniz), isterseniz özel Steam dışı başlık (`CustomHourBoostTitle`) ve hedef süre (`TargetDurationMinutes`) belirleyip başlatın. Seçili listeyi kasma sürerken **canlı** güncelleyebilirsiniz.
- **Yalnız belirli saatlerde:** Saat Kas sayfasında **Yalnız belirli saatlerde kas** seçeneğini açıp başlangıç ve bitiş yazın, örneğin `22:00` ve `06:00`. Bu saatlerin dışında oturum **Bekliyor** görünür ve oyun açmaz. Saat gelince kendiliğinden devam eder, siz durdurana kadar her gün böyle sürer.
  - Tarayıcının değil, SteamForge'un çalıştığı cihazın saati geçerlidir.
  - Beklenen süre `TargetDurationMinutes` hesabına girmez.
  - Kartlar bitince saat kasmaya geçildiğinde de (`HourBoostAfterFarming`) geçerlidir. Kart düşürmeyi, `GamesPlayedWhileIdle` ayarını ve `!play` komutunu etkilemez.
  - Elle duraklatırsanız siz devam ettirene kadar duraklatılmış kalır.
- **Konsoldan / IPC'den:**
  ```text
  !play 730,440,570
  !play main 730 "Özel Durum Başlığı"
  !play ASF "Bilgisayar başında değil"
  !pause main 1800
  !resume main
  !reset main
  ```
