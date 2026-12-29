# SteamForge C# Eklenti Geliştirme Rehberi (`SteamForge.Sdk`)

SteamForge, kendi özgün dinamik eklenti ABI'sine (`PluginAbi v1.0.0`) sahiptir. Eklentiler toplanabilir `AssemblyLoadContext` içinde yüklenir; uygulamayı yeniden başlatmadan etkinleştirilebilir, devre dışı bırakılabilir veya `!plugin reload` ile yenilenebilir.

## Desteklenen Arayüzler
- `ISteamForgePlugin` — Zorunlu giriş noktası (`Id`, `Name`, `Version`, `OnLoadedAsync`, `OnUnloadingAsync`).
- `ICommandPlugin` — Özel `!komut` ekler (UI konsolu, headless CLI ve IPC'de çalışır).
- `IBotLifecyclePlugin` — Bot oluşturma, giriş, bağlantı kopma ve silme olayları.
- `IFarmingPlugin` — Kart düşürme başlangıç, kart düşüşü ve bitiş olayları.
- `ITradePlugin` — Gelen takas tekliflerini değerlendirme (`Allow` / `Reject` / `Abstain`; herhangi bir eklentinin `Reject` yanıtı otomatik kabulü durdurur).
- `IMatchingPlugin` — 1:1 Trade Matcher'ın göndereceği teklifleri onaylama veya reddetme.
- `IHttpEndpointPlugin` — IPC sunucusu altında kimlik doğrulamalı `/api/plugins/{pluginId}/...` JSON uç noktaları.
- `IConfigurablePlugin` — Eklentiye özel kalıcı JSON yapılandırması.

## Örnek Proje
Tam çalışan referans için `src/SteamForge.SamplePlugin` klasörüne bakın. `.csproj` dosyanızda `SteamForge.Sdk` referansını `<Private>false</Private><ExcludeAssets>runtime</ExcludeAssets>` ve `<EnableDynamicLoading>true</EnableDynamicLoading>` ile ekleyin, ardından derlenen `.dll` dosyasını `<data-dir>/plugins/` klasörüne bırakın (masaüstü ve başsız sürüm; Android'de eklenti eklenemez).
