[🇬🇧 English](Trade-Matcher-and-MatchHub) · 🇹🇷 **Türkçe**

# 1:1 Takas Eşleştirici & MatchHub

SteamForge, sıfırdan yazılmış **dahili 1:1 kart takas eşleştiricisi** (`TradeMatcherEngine` + `TradeMatcherCoordinator`) ve isteğe bağlı, kendi barındırabileceğiniz bir koordinasyon sunucusu (**`SteamForge.MatchHub`**) ile gelir. SteamTradeMatcher gibi üçüncü parti bir ağa bağımlı değilsiniz.

---

## 1. Adalet Matematiği Nasıl Çalışır? (`sum(count^2)`)

SteamForge yalnızca **Steam Topluluk** öğelerini (`AppId = 753`, `ContextId = 6`) inceler ve bunları şu kesin kovalara ayırır:

`(RealAppId, ItemType, Rarity)`

Her kova içinde bir katılımcının çift kart dengesizliği **dışbükey potansiyel fonksiyonu** ile ölçülür:

`P = sum(count^2)` (kovadaki her benzersiz `CanonicalKey` öğesinin adedinin kareleri toplamı).

**Daha düşük** `P`, kopyaların rozet setine daha dengeli dağıldığı (tam set oluşturmaya daha yakın olduğu) anlamına gelir.

### Somut Örnekler (aynı oyun, aynı öğe türü, aynı nadirlik)
- **Faydalı takas (kabul edilir):** Elinizde `[2, 0]` var (`2` Kart A, `0` Kart B). `P = 2^2 + 0^2 = 4`. 1 Kart A verip 1 Kart B alırsınız → `[1, 1]`. `P = 1^2 + 1^2 = 2` (Δ = `-2`, setinizi kesin olarak iyileştirir!).
- **Set-nötr takas (gelen adil takas kontrolünde geçerli):** Elinizde `[2, 1]` var (`P = 5`). 1 Kart A verip 1 Kart B alırsınız → `[1, 2]` (`P = 5`, Δ = `0`).
- **Seti bozan takas (reddedilir):** Elinizde `[2, 1]` var (`P = 5`). 1 Kart B verip 1 Kart A alırsınız → `[3, 0]` (`P = 9`, Δ = `+4` — kesin olarak **reddedilir**!).

### Katı Güvenlik Garantileri
1. **Kova başına katı 1:1:** `753` dışı öğeler (ör. CS2, TF2, Dota 2 skin/anahtarları), farklı oyunlar arası takaslar, parlak-normal uyumsuzlukları ve nadirlik farkları reddedilir.
2. **En az 1 kopyayı korur:** `BuildParticipant` varsayılan olarak `keepMinimumPerItem = 1` saklar ve önce takas edilemez kopyaları elde tutar; yalnızca **takas edilebilir fazlalıklar** (`toplam - 1`) teklif edilir.
3. **Çift teklif koruması:** Bir takas planı grubu oluşturulurken kaynak `AssetId` değerleri ayrılır; aynı kart asla iki eşzamanlı teklife eklenmez.
4. **Eklenti veto kancası:** Yüklü herhangi bir `IMatchingPlugin` giden teklifi (`SwapProposalSnapshot`) inceleyip veto edebilir; `TradeDecision.Reject` döndüren herhangi bir `ITradePlugin` gelen teklifin otomatik kabulünü durdurur.
5. **İsteğe bağlı otomasyon (tümü varsayılan olarak KAPALI):**
   - `AutoAcceptDonations = false`
   - `AutoAcceptFairMatches = false`
   - `AutoConfirmMatchTrades = false`

---

## 2. Desteklenen Öğe Türleri (`MatchableItemType`)

Varsayılan olarak `MatchableTypes` yalnızca **`TradingCard`** türünü içerir. İsterseniz aşağıdaki türlerin herhangi bir alt kümesini açabilirsiniz:
- `TradingCard` *(varsayılan)*
- `FoilTradingCard`
- `Emoticon`
- `ProfileBackground`
- `Sticker`
- `ChatEffect`
- `MiniProfileBackground`
- `AvatarFrame`

*(`Unknown` olarak sınıflandırılan veya `RealAppId` değeri olmayan öğeler yok sayılır.)*

---

## 3. Dört Eşleştirme Kaynağı

`TradeMatcherCoordinator` en fazla dört kaynağı birleştirir:
1. **Yerel botlar:** Aynı SteamForge örneğinde oturum açmış diğer bot profilleriniz.
2. **Federe SteamForge düğümleri:** **Uzak Ağ** sekmesinden eklediğiniz kimlik doğrulamalı diğer SteamForge cihazları (LAN, ZeroTier, Tailscale veya WireGuard üzerinden `GET /api/v1/match/listings` ile sorgulanır).
3. **Kendi barındırdığınız `SteamForge.MatchHub`:** Kendi cihazlarınız veya güvendiğiniz arkadaş grubunuz için çalıştırdığınız hafif merkez dizini (`MatchHubEnabled` + `MatchHubUrl` + isteğe bağlı API anahtarı).
4. **Gelen Steam takas teklifleri:** `!trades` çalıştırdığınızda veya `AutoAcceptDonations` / `AutoAcceptFairMatches` açtığınızda `TradeMatcherEngine` ile değerlendirilir.

> **İpucu:** Steam arkadaş listenizde olmayan eşlerin ve MatchHub botlarının size takas gönderebilmesi için bot ayarlarına `TradeToken` değerinizi (Steam Takas URL'nizdeki `token=...` parametresi) girin.

### Konsoldan Çalıştırma
- `!inventory` — Envanteri yeniler ve takas edilebilir çift kart sayısını gösterir.
- `!match` — Teklif göndermeden tüm açık kaynakları tarar (önbellekteki envanterlerle).
- `!matchrun` — Envanterleri yeniler, planları hesaplar ve çalıştırma başına en fazla **5** takas teklifi gönderir (1,5 saniye arayla).

---

## 4. Kendi `SteamForge.MatchHub` Sunucunuzu Kurma

`SteamForge.MatchHub`, fazlalık listelerini yalnızca bellekte (TTL süreli) koordine eden bağımsız ve arayüzsüz bir HTTP sunucusudur.

### Gizlilik Modeli
- RAM'de **yalnızca** halka açık fazla/sahip olunan kart meta verisi (`RealAppId`, `ItemType`, `CanonicalKey`, `Rarity`, `OwnedCount`, `SurplusCount`, örnek kimlikler) ve Steam `TradeToken` bilgisi tutulur.
- Steam parolası, `refreshToken`, `accessToken` ve 2FA sırları MatchHub'a **asla** gönderilmez ve saklanmaz.
- Gerçek takas teklifleri her zaman doğrudan her bot tarafından Steam sunucularına gönderilir.
- Yerleşik sınırlar: **2 MB** azami istek gövdesi, **5.000** azami aktif katılımcı, **5–1.440 dakika** TTL aralığı (varsayılan `120`).

### CLI Kullanımı
```bash
export MATCHHUB_API_KEY="ozel-grup-anahtariniz"
./steamforge-matchhub --host=0.0.0.0 --port=12430 --ttl-minutes=120
```

| Parametre | Varsayılan | Açıklama |
| :--- | :--- | :--- |
| `--host=<ip>` | `0.0.0.0` | Dinlenecek ağ arayüzü adresi. |
| `--port=<port>` | `12430` | Dinlenecek TCP portu. |
| `--api-key=<key>` | `$MATCHHUB_API_KEY` | `X-MatchHub-Key` başlığında zorunlu kılınacak isteğe bağlı ortak anahtar. Boş bırakılırsa açık hub olarak çalışır (yalnızca özel LAN/ZeroTier/Tailscale ağında kullanın). |
| `--ttl-minutes=<dk>` | `120` | İlan geçerlilik süresi, dakika cinsinden (`5`–`1440`, dışındaki değerler en yakın sınıra çekilir). |
| `-h`, `--help` | — | Yardım metnini yazdırır ve çıkar. |

### HTTP API Uç Noktaları
`MATCHHUB_API_KEY` (veya `--api-key`) ayarlandığında kimlik doğrulamalı isteklere `X-MatchHub-Key: <key>` başlığını ekleyin.

| Yöntem ve Yol | Açıklama |
| :--- | :--- |
| `GET /api/v1/health` | Sunucu durumunu, aktif katılımcı ve fazla öğe sayısını döndürür. |
| `POST /api/v1/match/announce` | Bir botun `MatchHubAnnouncement` JSON özetini yayınlar veya yeniler. |
| `GET /api/v1/match/peers?excludeSteamId=<id>` | Diğer aktif katılımcıları listeler (isteğe bağlı olarak çağıranın SteamID64'ünü hariç tutar). |
| `GET /api/v1/match/suggest/{steamId64}` | Verilen SteamID64 için sunucu tarafında hesaplanmış 1:1 takas önerilerini döndürür. |
| `DELETE /api/v1/match/announce/{participantId}` | Katılımcı ilanını hemen siler. |

### `systemd` Servisi (Raspberry Pi / Linux)
Hazır servis dosyası [`docs/steamforge-matchhub.service`](https://github.com/yildizmurat/steamforge/blob/main/docs/steamforge-matchhub.service) konumundadır:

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

Etkinleştirme ve izleme:
```bash
sudo cp docs/steamforge-matchhub.service /etc/systemd/system/
sudo systemctl daemon-reload
sudo systemctl enable --now steamforge-matchhub
sudo journalctl -u steamforge-matchhub -f
```
