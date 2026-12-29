[🇬🇧 English](Plugin-Development) · 🇹🇷 **Türkçe**

# Eklenti Geliştirme (C# SDK)

SteamForge, kendi özgün dinamik C# eklenti ABI'sine (**`SteamForge.Sdk`**, `PluginAbi.CurrentVersion = 1.0.0`) sahiptir. Eklentiler `PluginHost` tarafından toplanabilir **`AssemblyLoadContext`** örnekleri içinde yüklenir; böylece SteamForge'u yeniden başlatmadan canlı yükleme, kaldırma, etkinleştirme/devre dışı bırakma ve yeniden yükleme (`!plugin reload`) yapılabilir.

> **Güvenlik Uyarısı:** Eklentiler, SteamForge süreci içinde çalışan kullanıcının işletim sistemi yetkileriyle yerel `.NET` / C# kodu yürütür. **Yalnızca kendinizin derlediği veya güvendiğiniz yazarların `.dll` eklentilerini kurun.** Eklenti yüklemeyi tamamen kapatmak için `steamforge-headless` uygulamasına `--no-plugins` parametresini verin.

---

## 1. Eklenti Arayüzleri

Her eklenti `.dll` dosyası `ISteamForgePlugin` arayüzünü uygulayan en az bir `public` sınıf (ve `namespace SteamForge.Sdk` altındaki 7 isteğe bağlı yetenek arayüzünün herhangi bir birleşimini) içermelidir:

| Arayüz | Zorunlu mu? | Görev ve Temel Üyeler |
| :--- | :---: | :--- |
| `ISteamForgePlugin` | Evet | Giriş noktası: `Id`, `Name`, `Version`, `Author`, `Description`, `MinimumAbiVersion`, `OnLoadedAsync(host, ct)`, `OnUnloadingAsync(ct)`. |
| `ICommandPlugin` | İsteğe bağlı | Arayüz, başsız CLI ve IPC'de ortak çalışan özel `!komut` ekler (`Commands`, `TryHandleCommandAsync`). |
| `IBotLifecyclePlugin` | İsteğe bağlı | `OnBotCreatedAsync`, `OnBotLoggedOnAsync`, `OnBotDisconnectedAsync`, `OnBotRemovedAsync` olaylarını dinler. |
| `IFarmingPlugin` | İsteğe bağlı | `OnFarmingStartedAsync`, `OnCardDroppedAsync`, `OnFarmingFinishedAsync` kart düşürme olaylarını dinler. |
| `ITradePlugin` | İsteğe bağlı | Gelen takas tekliflerini `EvaluateIncomingOfferAsync` ile değerlendirir (`TradeDecision.Abstain`, `Allow`, `Reject`). **Herhangi bir eklentinin `Reject` döndürmesi otomatik kabulü veto eder.** |
| `IMatchingPlugin` | İsteğe bağlı | Giden 1:1 Takas Eşleştirici önerilerini `ApproveSwapProposalAsync` ile denetler (`false` teklifi veto eder). |
| `IHttpEndpointPlugin` | İsteğe bağlı | `/api/plugins/{pluginId}/` altında kimlik doğrulamalı JSON HTTP uç noktaları açar (`Routes`, `HandleHttpAsync`). |
| `IConfigurablePlugin` | İsteğe bağlı | `OnConfigUpdatedAsync(JsonElement config, ct)` ile kalıcı JSON yapılandırma güncellemelerini alır. |

---

## 2. Ana Uygulama Bağlamı (`IPluginHostContext`)

`OnLoadedAsync` metoduna verilen `IPluginHostContext`, SteamForge ile etkileşim için güvenli bir yüzey sunar:

| Üye | Açıklama |
| :--- | :--- |
| `HostVersion` / `Platform` | Çalışan SteamForge sürümü ve işletim sistemi/mimari etiketi. |
| `GetPluginDataDirectory(pluginId)` | Eklentiniz için ayrılmış yazılabilir veri klasörünü döndürür. |
| `Log(level, pluginId, message)` | SteamForge günlük arabelleğine yazar (`Debug`, `Info`, `Success`, `Warning`, `Error`). |
| `GetBots()` | Tanımlı tüm botların salt okunur `BotSnapshot` özetlerini döndürür. |
| `ExecuteCommandAsync(command, ct)` | Herhangi bir `!komut` ifadesini `CommandProcessor` üzerinden çalıştırır. |
| `LoadConfigAsync` / `SaveConfigAsync` | Eklentiye özel JSON yapılandırmasını okur/kaydeder. |
| `RegisterIntervalTask(name, interval, work)` | Periyodik arka plan görevi zamanlar (dönen `IDisposable` nesnesini `OnUnloadingAsync` içinde `Dispose` edin!). |
| `PublishEventAsync` / `SubscribeEvent` | Eklentiler arası mesajlaşma için hafif yayın/abonelik kanalı. |

---

## 3. Proje Şablonu (`.csproj`)

Bir `.NET 10` sınıf kütüphanesi oluşturun. Ana uygulama ile eklentinin tam olarak aynı `SteamForge.Sdk` derleme kimliğini paylaşması (`AssemblyLoadContext` sınırında `InvalidCastException` oluşmaması) için **`<EnableDynamicLoading>true</EnableDynamicLoading>`** ile **`<Private>false</Private>`** ve **`<ExcludeAssets>runtime</ExcludeAssets>`** ayarlarını mutlaka ekleyin:

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <EnableDynamicLoading>true</EnableDynamicLoading>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
  </PropertyGroup>
  <ItemGroup>
    <ProjectReference Include="..\SteamForge.Sdk\SteamForge.Sdk.csproj">
      <Private>false</Private>
      <ExcludeAssets>runtime</ExcludeAssets>
    </ProjectReference>
  </ItemGroup>
</Project>
```

---

## 4. Tam Örnek (`SampleStatsPlugin`)

[`src/SteamForge.SamplePlugin/SampleStatsPlugin.cs`](https://github.com/yildizmurat/steamforge/blob/main/src/SteamForge.SamplePlugin/SampleStatsPlugin.cs) dosyasını temel alan bu eklenti `!ping`, `!farmstats` komutlarını ekler, düşen kartları sayar ve `GET /api/plugins/com.steamforge.sample/stats` uç noktasını açar:

```csharp
using System.Text.Json;
using SteamForge.Sdk;

namespace SteamForge.SamplePlugin;

public sealed class SampleStatsPlugin : ICommandPlugin, IFarmingPlugin, IHttpEndpointPlugin
{
    private IPluginHostContext? _host;
    private int _cardsDroppedThisRun;
    private int _sessionsFinished;

    public string Id => "com.steamforge.sample";
    public string Name => "Sample Stats Plugin";
    public Version Version => new(1, 0, 0);
    public string Author => "SteamForge";
    public string Description => "Örnek C# eklentisi: !ping, !farmstats komutları ve özel HTTP uç noktası.";

    public IReadOnlyList<PluginCommandDescriptor> Commands { get; } =
    [
        new("ping", "!ping", "Eklenti sisteminin çalıştığını doğrular."),
        new("farmstats", "!farmstats", "Bu çalışma boyunca eklenti tarafından sayılan kart istatistiklerini gösterir."),
    ];

    public IReadOnlyList<PluginHttpRoute> Routes { get; } =
    [
        new("GET", "/stats", "Eklenti istatistik JSON'u."),
    ];

    public Task OnLoadedAsync(IPluginHostContext host, CancellationToken ct = default)
    {
        _host = host;
        host.Log(PluginLogLevel.Info, Id, $"Örnek eklenti hazır (host v{host.HostVersion}, {host.Platform}).");
        return Task.CompletedTask;
    }

    public Task<PluginCommandResult?> TryHandleCommandAsync(PluginCommandRequest request, CancellationToken ct = default)
    {
        return request.Command switch
        {
            "ping" => Task.FromResult<PluginCommandResult?>(new(true, $"pong! ({Name} v{Version})")),
            "farmstats" => Task.FromResult<PluginCommandResult?>(new(true,
                $"Eklenti özeti: {_cardsDroppedThisRun} kart düştü, {_sessionsFinished} oturum bitti, {_host?.GetBots().Count ?? 0} bot kayıtlı.")),
            _ => Task.FromResult<PluginCommandResult?>(null),
        };
    }

    public Task OnCardDroppedAsync(BotSnapshot bot, uint appId, string gameName, int remainingForGame, CancellationToken ct = default)
    {
        Interlocked.Increment(ref _cardsDroppedThisRun);
        return Task.CompletedTask;
    }

    public Task OnFarmingFinishedAsync(BotSnapshot bot, CancellationToken ct = default)
    {
        Interlocked.Increment(ref _sessionsFinished);
        return Task.CompletedTask;
    }

    public Task<PluginHttpResponse?> HandleHttpAsync(PluginHttpRequest request, CancellationToken ct = default)
    {
        if (request.Method == "GET" && request.RelativePath.Equals("/stats", StringComparison.OrdinalIgnoreCase))
        {
            var json = JsonSerializer.Serialize(new
            {
                plugin = Id,
                cardsDropped = _cardsDroppedThisRun,
                sessionsFinished = _sessionsFinished,
                bots = _host?.GetBots().Count ?? 0,
            });
            return Task.FromResult<PluginHttpResponse?>(new(200, json));
        }
        return Task.FromResult<PluginHttpResponse?>(null);
    }
}
```

---

## 5. Derleme, Kurulum ve Yeniden Yükleme

1. Release modunda derleyin:
   ```bash
   dotnet build src/SteamForge.SamplePlugin/SteamForge.SamplePlugin.csproj -c Release
   ```
2. Oluşan `.dll` dosyasını (ör. `SteamForge.SamplePlugin.dll` veya [Releases](https://github.com/yildizmurat/steamforge/releases) sayfasındaki `SteamForge.SamplePlugin-v3.1.1.dll`) `<data-dir>/plugins/` klasörüne kopyalayın. Eklenti ekleme masaüstü ve başsız sürümde çalışır, Android'de çalışmaz.
3. Uygulamayı kapatmadan eklentileri yenileyin:
   - **Konsol:** `!plugin reload` (ardından `!plugins` ile doğrulayın)
   - **IPC:** `POST /api/v1/plugins/reload`
   - **Arayüz:** **Eklentiler** ekranını açıp **Yenile** düğmesine basın.
4. Tekil eklentileri açıp kapatın:
   - **Konsol:** `!plugin disable com.steamforge.sample` / `!plugin enable com.steamforge.sample`
   - **IPC:** `POST /api/v1/plugins/com.steamforge.sample/disable` (veya `/enable`)

> **Temiz Kaldırma İpucu:** Yeniden yükleme sırasında toplanabilir `AssemblyLoadContext` belleğinin serbest kalabilmesi için `RegisterIntervalTask` ve `SubscribeEvent` çağrılarından dönen `IDisposable` nesnelerini `OnUnloadingAsync` içinde mutlaka `Dispose` edin; ana uygulama nesnelerine `static` referans tutmayın.
