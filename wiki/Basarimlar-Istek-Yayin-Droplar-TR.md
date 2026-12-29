[🇬🇧 English](Achievements-Wishlist-Broadcast-Drops) · 🇹🇷 **Türkçe**

# Başarımlar, İstek Listesi, Yayın & Droplar

Kart düşürme ve çoklu bot otomasyonuna ek olarak SteamForge dört yerleşik yardımcı modül içerir.

---

## 1. Başarımlar ve İstatistikler (SAM Tarzı)

SteamForge, oyun başarımlarını ve istatistiklerini doğrudan SteamKit2 üzerinden **`CMsgClientGetUserStats`** (`EMsg.ClientGetUserStatsResponse`) ve **`CMsgClientStoreUserStats2`** mesajlarıyla okuyup günceller (`AchievementSchemaParser`, Steam'in ikili `KeyValue` şemasını ayrıştırır).

### Özellikler
- Yerelleştirilmiş **Türkçe ve İngilizce** başarım adları ve açıklamaları (oyun şemasında varsa).
- **Gizli başarımları** gösterme veya gizleme seçeneği.
- Toplu işlemler: tekil başarım açma/kilitleme, tümünü seçme, tümünü açma, tümünü kilitleme, tersine çevirme veya kaydetmeden önce sıfırlama.
- **`INT`**, **`FLOAT`** ve **`AVGRATE`** (`SteamStatType`) destekli sayısal istatistik düzenleyici (`IncrementOnly` bayraklarını izler).

### Korumalı Öğeler (Salt Okunur)
Steam tarafından **`permission != 0`** ile işaretlenen (sunucu kontrollü / oyun sunucusu korumalı; ör. birçok Valve ve rekabetçi çok oyunculu oyun) başarım ve istatistikler kesin olarak **salt okunur** (`IsProtected == true`) işaretlenir ve SteamForge tarafından değiştirilemez.

> **Not:** Yalnızca sahip olduğunuz ve kurallarını bildiğiniz oyunlarda değişiklik yapın. Hile korumalı aktif bir çok oyunculu oyun oturumu sırasında başarım yazıcısını eşzamanlı kullanmayın.

---

## 2. İstek Listesi, Kur Çevirisi ve Fiyat Alarmları

Steam istek listesi indirimlerini tercih ettiğiniz **yerel para birimiyle** yan yana takip edin (`WishlistFxClient`).

### Özellikler
- **Steam Eşitleme + Manuel AppID:** İstek listenizi `IWishlistService` ve `IStoreBrowseService` üzerinden (2024+ hash'li kapak görselleri dahil) eşitler; ayrıca istek listenizde olmayan oyunları da manuel AppID ile (`IsManual = true`) eklemenize izin verir.
- **Bölgesel Mağaza Fiyatı:** `StoreCountryCode` değerini seçin (varsayılan `TR` — Steam **MENA-USD** fiyatlandırması); böylece gördüğünüz Steam fiyatı ödeyeceğiniz tutarla örtüşür.
- **Yan Yana Yerel Kur:** Steam mağaza fiyatının hemen yanında seçtiğiniz `DisplayCurrency` karşılığını gösterir (varsayılan `TRY`; `TRY`, `USD`, `EUR`, `GBP` ve diğerleri).
  - Birincil kur kaynağı: `open.er-api.com`
  - Otomatik yedek: `frankfurter.app`
- **Hedef Fiyatlar ve Periyodik Bildirimler:**
  - Her oyun için yerel para biriminizde hedef fiyat (`TargetPriceLocal`) belirleyebilirsiniz.
  - `WishlistCheckIntervalMinutes` (varsayılan `30`, aralık `5`–`1440`) ve `WishlistNotificationsEnabled` (varsayılan `true`) ayarlarını özelleştirin.
  - Bir oyun indirime girdiğinde (önceki bildirimden daha yüksek bir oranla) veya hedef fiyatınıza düştüğünde bildirim tetiklenir.
  - Platform dağıtımı: Android yerel işletim sistemi bildirimi gönderir; Linux `notify-send` kullanır; macOS `osascript` kullanır; Başsız sürüm standart çıktıya `[ALARM]` satırı yazar; Windows uyarıları uygulama içi/günlüklerde gösterir.

---

## 3. Düşük Veri Steam Yayını İzleyici

Steam yayınlarını (indirim/etkinlik yayınları gibi) **video veya ses çözmeden** takip edin (`BroadcastClient`); CPU ve mobil veri tüketimi en düşük düzeyde kalır.

### Kalite Modları (`BroadcastQualityMode`)
| Mod | Davranış | Veri Tüketimi |
| :--- | :--- | :--- |
| `HeartbeatOnly` *(varsayılan)* | Yayın oturumuna bağlanır ve yalnızca periyodik izleyici nabzı (heartbeat) gönderir. | Ultra düşük (dakikada birkaç KB). |
| `LowestManifestAndSample` | Nabızlara ek olarak en düşük bit hızındaki DASH manifestini ve tek bir **64 KB** byte-range örneğini indirir. | Çok düşük (döngü başına onlarca KB). |

### Dahili Kontroller
- Canlı **Steam yayın dizini** tarayıcısı (`LiveBroadcastCandidate`) veya yayıncının SteamID64'ünü elle girme.
- **İndirilen bayt**, **gönderilen nabız**, algılanan **en düşük bit hızı (kbps)** ve oturum durumu için canlı sayaçlar.

---

## 4. Twitch & Kick Dropları (Yalnızca Bilgilendirme)

> **Yalnızca Bilgilendirme Amaçlıdır:** SteamForge, Twitch veya Kick üzerinde **asla** otomatik yayın izlemez, izleme sinyali göndermez, hesap bağlamaz veya drop ödülü toplamaz. Yayınları her zaman resmi Twitch/Kick uygulamaları veya tarayıcınız üzerinden kendiniz izler ve ödülleri kendiniz alırsınız.

### Nasıl Çalışır? (`DropsClient`)
- Aşağıdaki genel drop kampanya uç noktalarını sorgular:
  - `https://dropsalerts.com/api/twitch/drops`
  - `https://dropsalerts.com/api/kick/drops`
- Her kampanyanın oyununu, platformunu (`Twitch` / `Kick`), durumunu, başlangıç/bitiş tarihlerini, ödülleri (gerekli izleme dakikasıyla) ve resmi detay/hesap bağlama bağlantılarını gösterir.
- Kampanyaları aktif botunuzun Steam kütüphanesiyle karşılaştırarak **zaten sahip olduğunuz oyunları** vurgular.
- **Önbellekleme ve Hız Sınırları:**
  - Bant genişliğini azaltmak için HTTP `ETag` / `If-None-Match` (`304 Not Modified`) kullanır.
  - Anonim yenileme bekleme süresi: **6 dakika**.
  - İsteğe bağlı API anahtarı (`DropsAlertsApiKey`, `X-API-Key` başlığıyla gönderilir): **65 saniye** bekleme süresi.
  - HTTP `429 Too Many Requests` alındığında SteamForge listeyi silmez; son önbelleğe alınan kampanya listesini göstermeye devam eder.
