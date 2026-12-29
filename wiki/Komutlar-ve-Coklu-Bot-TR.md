[🇬🇧 English](Commands-and-Multi-Bot) · 🇹🇷 **Türkçe**

# Komutlar, Çoklu Bot, 2FA & BGR

SteamForge, sıfırdan yazılmış bir çoklu bot yöneticisi ve aşağıdakilerin tümünde ortak çalışan **ArchiSteamFarm tarzı `!komut` konsolu** içerir:
- **Masaüstü / Android arayüz konsolu**
- **Başsız CLI etkileşimli kabuğu** (`steamforge-headless`)
- **HTTP IPC API'si** (`POST /api/v1/command` ve ASF uyumlu `POST /Api/Command`) ve **web arayüzü**
- **Telegram botu** (yalnız izinli kullanıcılar)
- Dinamik olarak yüklenen tüm **`ICommandPlugin`** eklentileri

Komut başındaki `!` işareti isteğe bağlıdır (hem `!status` hem `status` çalışır); baştaki UTF-8 BOM veya boşluklar otomatik temizlenir.

---

## 1. Çoklu Bot Yalıtımı ve Hedefleme

SteamForge her zaman varsayılan `main` botuyla başlar ve sınırsız sayıda ek bot profili oluşturmanıza izin verir. Her bot, şifreli depolamada kendi ön ekine (`PrefixedKeyValueStorage`) sahiptir:
- Ayrı Steam `refreshToken` ve aktif oturum
- Ayrı 2FA doğrulayıcı sırları (`.maFile`)
- Ayrı BGR CD anahtarı kuyruğu
- Ayrı ayarlar, kara liste, öncelik kuyruğu ve kart düşürme durumu

### Hedef Belirleyiciler
İsteğe bağlı `[bot]` parametresi alan komutlarda şunları kullanabilirsiniz:

| Hedef | Anlamı |
| :--- | :--- |
| *(boş)* | Şu an aktif/seçili olan bot. |
| `ASF` veya `*` | Tanımlı tüm botlar. |
| `bot1` | Adı veya kimliği eşleşen tek bot (büyük/küçük harf duyarsız). |
| `bot1,bot2` | Virgülle ayrılmış bot listesi. |

### Birden Çok Hesabı Yönetme
Bütün hesaplar aynı anda çalışabilir. Özet ve **Botlar & ASF** sayfası, web arayüzü ve Telegram botu her hesabı kendi düğmeleriyle, ayrıca hepsini birden yöneten düğmelerle gösterir. `!start ASF` birden çok hesaba sırayla giriş yapar. İki bot aynı Steam hesabını aynı anda kullanamaz, uygulama bunu bildirir. Telegram botunda `/hesapekle` yeni hesabı QR kod ile bağlar.

---

## 2. Tam Komut Referansı

### Genel & Bot Yaşam Döngüsü
| Komut | Kısaltmalar | Kullanım | Açıklama |
| :--- | :--- | :--- | :--- |
| `!help` | `!h`, `!?` | `!help` | Yerleşik komutları ve yüklü C# eklentilerinin eklediği komutları listeler. |
| `!version` | `!v` | `!version` | SteamForge ve `.NET` çalışma zamanı sürümünü gösterir. |
| `!bots` | — | `!bots` | Tüm bot profillerini listeler (aktif bot `*` ile işaretlenir). |
| `!select` | — | `!select <bot>` | Botu seçili yapar. |
| `!addbot` | — | `!addbot <ad>` | Bot profili ekler. |
| `!qr` | — | `!qr <bot>` | QR ile girişi başlatır, Steam mobil uygulaması için bağlantıyı yazar. |
| `!removebot` | — | `!removebot <bot> onayla` | Botu **diskteki oturumu, 2FA anahtarları, CD anahtarları ve ayarlarıyla** siler. Geri alınamaz. |
| `!purge` | — | `!purge [onayla]` | Eski sürümlerde silinen botlardan diskte kalan veriyi listeler. `onayla` ile kalıcı olarak siler. |
| `!status` | — | `!status [bot]` | Hedef bot(ların) bağlantı, kasma, kalan kart ve cüzdan durumunu gösterir. |
| `!statusall` | `!sa` | `!sa` | Tüm botların durumunu tek seferde gösterir. |
| `!check` | `!denetim` | `!check [onar]` | Hata denetimi yapar. `onar` ile bulunan sorunları giderir. |
| `!start` | — | `!start [bot]` | Botun Steam oturumunu başlatır / yeniden bağlar. |
| `!stop` | — | `!stop [bot]` | Kasmayı durdurur ve kayıtlı oturum belirtecini silmeden çıkış yapar. |
| `!restart` | — | `!restart [bot]` | Anında yeniden bağlantı tetikler. |
| `!nick` | — | `!nick [bot] <yeni ad>` | Steam profil görünen adını (persona) günceller. |
| `!exit` | — | `!exit` | SteamForge'u temiz şekilde kapatma isteği gönderir (başsız CLI/IPC için). |

### Kart Düşürme, Saat Kasma & Kuyruklar
| Komut | Kısaltmalar | Kullanım | Açıklama |
| :--- | :--- | :--- | :--- |
| `!farm` | — | `!farm [bot]` | Botun ayarlı strateji ve sıralamasıyla kart düşürmeyi başlatır. |
| `!boost` | — | `!boost [bot]` | **Saat Kas** sayfasında seçili oyunlarla saat kasmayı başlatır. |
| `!pause` | `!pause~` | `!pause [bot] [saniye]` | Kasmayı süresiz olarak veya pozitif bir sayı verilirse `<saniye>` kadar duraklatır. |
| `!resume` | — | `!resume [bot]` | Duraklatılmış kasma oturumunu devam ettirir. |
| `!reset` | — | `!reset [bot]` | Kasmayı durdurur ve aktif oyun durumunu temizler. |
| `!play` | — | `!play [bot] <ids\|"başlık">` | Bir veya daha fazla AppID (virgülle ayrılmış, en fazla 32) ve/veya tırnak içinde özel Steam dışı başlıkla saat kasmayı başlatır. |
| `!bl` | — | `!bl [bot]` | Kart düşürme kara listesini (hariç tutulan AppID'ler) gösterir. |
| `!bladd` | — | `!bladd [bot] <appId...>` | Kara listeye bir veya daha fazla AppID ekler. |
| `!blrm` | — | `!blrm [bot] <appId...>` | Kara listeden AppID kaldırır. |
| `!iq` | — | `!iq [bot]` | Kart düşürme öncelik kuyruğunu sırasıyla gösterir. |
| `!iqadd` | — | `!iqadd [bot] <appId...>` | Öncelik kuyruğuna AppID ekler. |
| `!iqrm` | — | `!iqrm [bot] <appId...>` | Öncelik kuyruğundan AppID kaldırır. |

### Lisanslar, CD Anahtarları & BGR
| Komut | Kullanım | Açıklama |
| :--- | :--- | :--- |
| `!addlicense` | `!addlicense [bot] <appId1,appId2>` | Verilen AppID'ler için ücretsiz Steam lisanslarını talep eder. |
| `!redeem` | `!redeem [bot] <KEY1,KEY2>` | Steam CD anahtarlarını anında etkinleştirir (anahtarlar çıktı ve günlüklerde maskelenir). |
| `!bgr` | `!bgr [bot]` | BGR kuyruk özetini gösterir (bekleyen, kullanılan, toplam, çalışıyor/durdu). |
| `!bgradd` | `!bgradd [bot] <anahtarlar...>` | CD anahtarlarını botun şifreli BGR kuyruğuna ekler. |
| `!bgrstart` | `!bgrstart [bot]` | Hız limitli arka plan anahtar etkinleştirmesini başlatır. |
| `!bgrstop` | `!bgrstop [bot]` | Arka plan anahtar etkinleştiriciyi durdurur. |
| `!bgrclear` | `!bgrclear [bot]` | Tamamlanmış kayıtları (kullanıldı/yinelenen/geçersiz/zaten var) BGR'den temizler. |

### Hesap, 2FA, Topluluk & Envanter
| Komut | Kullanım | Açıklama |
| :--- | :--- | :--- |
| `!2fa` | `!2fa [bot]` | Güncel 5 karakterli Steam Guard TOTP kodunu ve 30 saniyelik penceredeki kalan süreyi üretir. |
| `!2faok` | `!2faok [bot]` | Bekleyen tüm Steam mobil onaylarını kabul eder (`identity_secret` gerekir). |
| `!balance` | `!balance [bot]` | Biçimlendirilmiş Steam Cüzdan bakiyesini gösterir. |
| `!points` | `!points [bot]` | Steam Puanı bakiyesini gösterir. |
| `!owns` | `!owns [bot] <appId...>` | Botun önbellekteki kütüphanesinde her AppID'nin olup olmadığını (`VAR` / `YOK`) kontrol eder. |
| `!unpack` | `!unpack [bot]` | Envanterdeki tüm Steam hızlandırma paketlerini (booster pack) açar. |
| `!explore` | `!explore [bot] [adet]` | `adet` kadar Steam keşif kuyruğunu tamamlar (varsayılan `1`). |
| `!trades` | `!trades [bot]` | Gelen takas tekliflerini açık olan otomatik kabul ayarlarınıza (`AutoAcceptDonations` / `AutoAcceptFairMatches`) göre işler. |
| `!inventory` | `!inventory [bot]` | Steam Topluluk envanterini (`753/6`) yeniler; toplam öğe ve takas edilebilir çift kart sayısını bildirir. |

### 1:1 Takas Eşleştirici & Eklentiler
| Komut | Kullanım | Açıklama |
| :--- | :--- | :--- |
| `!match` | `!match [bot]` | Önbellekteki envanterlerle adil 1:1 kart takaslarını tarar (deneme — teklif göndermez). |
| `!matchrun` | `!matchrun [bot]` | Envanterleri yeniler, 1:1 takasları tarar ve çalıştırma başına en fazla **5** teklif gönderir (teklifler arası 1,5 sn bekleme). |
| `!plugins` | `!plugins` | Bulunan C# eklentilerini, yükleme durumlarını, sürümlerini, kimliklerini ve yeteneklerini listeler. |
| `!plugin` | `!plugin reload \| enable <id> \| disable <id>` | `<data-dir>/plugins/` altındaki tüm eklentileri yeniden yükler veya bir eklentiyi kimliğine göre açıp kapatır. |

> **İpucu:** Boşluk içeren parametreleri tırnak içine alın: `!play main 730 "SteamForge ile çalışıyor"` veya `!nick main "Ana Bot"`.

---

## 3. Dahili 2FA (`.maFile`) ve Mobil Onaylar

Her bot için `.maFile` JSON dosyasından içe aktarılan (veya elle girilen) Steam Guard Mobil Doğrulayıcı sırları isteğe bağlı olarak saklanabilir:
- `shared_secret` — 5 karakterli Steam Guard TOTP kodu üretmek için gerekir (`!2fa` ve arayüzde otomatik gösterim).
- `identity_secret` — Bekleyen Steam takas/pazar mobil onaylarını listelemek ve kabul/iptal etmek için gerekir (`!2faok` ve `AutoConfirmMatchTrades`).
- `device_id` — Doğrulayıcı cihaz kimliği (`android:...`).
- `revocation_code` — İsteğe bağlı yedek bilgi (şifreli saklanır, günlüklere yazılmaz).

> **Güvenlik:** `.maFile` sırları `session.json` (Android'de `AndroidKeyStore`) içinde **AES-256-GCM** ile şifrelenir ve günlüklerden otomatik maskelenir. `shared_secret`, `identity_secret` veya `session.key` dosyalarınızı asla paylaşmayın.

---

## 4. BGR (Arka Plan Oyun Etkinleştirici)

BGR, toplu Steam CD anahtarlarını yapıştırıp Steam'in hız sınırlarına takılmadan arka planda güvenle etkinleştirmenizi sağlar:
- Kuyruktaki her anahtar **şifreli** saklanır ve çıktı/günlüklerde **maskelenir**.
- Her kayıt beş durumdan biriyle izlenir: `Unused` (bekliyor), `Used` (kullanıldı), `Duplicate` (yinelenen), `Invalid` (geçersiz) veya `AlreadyOwned` (zaten sahip).
- Steam hız sınırı yanıtı döndürürse BGR denemeleri boşa harcamadan beklemeye geçer.
- Bot giriş yaptığında yarım kalan kuyruğu otomatik sürdürmek için `AutoStartBgr = true` yapın.
- `Unused` anahtarlara dokunmadan işlenmiş kayıtları temizlemek için `!bgrclear` komutunu (veya arayüzdeki düğmeyi) kullanın.
