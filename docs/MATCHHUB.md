# SteamForge MatchHub (Kendi Barındırdığın 1:1 Takas Ağı)

`SteamForge.MatchHub`, üçüncü parti SteamTradeMatcher yerine kendi Raspberry Pi / VPS sunucunuzda veya ZeroTier ağınızda çalıştırabileceğiniz hafif bir 1:1 kart eşleştirme koordinasyon sunucusudur.

## Gizlilik
- Yalnızca **fazla/sahip olunan kart meta verisi** (AppID, tür, nadirlik, adet) ve **Steam takas token'ı** bellekte (varsayılan 2 saat TTL) tutulur.
- Steam parolası, `refreshToken`, `accessToken` veya 2FA sırları **asla** gönderilmez ve saklanmaz.
- Gerçek takas teklifleri her bot tarafından doğrudan Steam sunucularına gönderilir.

## Çalıştırma
```bash
export MATCHHUB_API_KEY="ozel-grup-anahtariniz"
./steamforge-matchhub --host=0.0.0.0 --port=12430 --ttl-minutes=120
```

## HTTP Uç Noktaları
- `GET /api/v1/health` — Aktif katılımcı ve fazla öğe sayısı.
- `POST /api/v1/match/announce` — Botun fazla/sahip olunan öğe özetini yayınlar.
- `GET /api/v1/match/peers?excludeSteamId=...` — Diğer aktif katılımcıları listeler.
- `GET /api/v1/match/suggest/{steamId64}` — Sunucu tarafında hesaplanmış 1:1 takas önerileri.
- `DELETE /api/v1/match/announce/{participantId}` — Katılımcı kaydını siler.
