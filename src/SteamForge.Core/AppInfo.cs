namespace SteamForge.Core;

public static class AppInfo
{
    public const string Name = "SteamForge";
    public const string Version = "3.0.1";
    public static readonly Version ParsedVersion = new(3, 0, 1);
    public const string RepositoryUrl = "https://github.com/yildizmurat/steamforge";
    public const int DefaultIpcPort = 1242;
    public const int LanDiscoveryPort = 12421;
    public const int DefaultMatchHubPort = 12430;
    public const string UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/134.0.0.0 Safari/537.36";
}
