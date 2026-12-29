using SteamKit2;

namespace SteamForge.Core.Steam;

public static class SteamErrorMapper
{
    public static string MapResult(EResult result) => result switch
    {
        EResult.OK => "Başarılı.",
        EResult.InvalidPassword => "Kullanıcı adı veya parola hatalı.",
        EResult.AccountLogonDenied => "Steam Guard doğrulaması gerekiyor.",
        EResult.AccountLoginDeniedNeedTwoFactor => "2FA mobil doğrulama kodu gerekiyor.",
        EResult.TwoFactorCodeMismatch or EResult.InvalidLoginAuthCode => "Girilen Steam Guard kodu hatalı.",
        EResult.Expired => "Doğrulama oturumunun süresi doldu. Tekrar deneyin.",
        EResult.RateLimitExceeded => "Çok fazla deneme yapıldı. Steam hız sınırı nedeniyle biraz bekleyin.",
        EResult.TryAnotherCM or EResult.ServiceUnavailable or EResult.NoConnection => "Steam sunucusuna şu an ulaşılamıyor.",
        EResult.LoggedInElsewhere or EResult.LogonSessionReplaced => "Bu hesap başka bir istemcide açıldığı için oturum devredildi.",
        EResult.AccountDisabled => "Steam hesabı devre dışı.",
        EResult.AccessDenied => "Erişim reddedildi.",
        EResult.Timeout => "Steam yanıt süresi doldu.",
        _ => $"Steam hatası: {result}",
    };

    public static string MapException(Exception ex)
    {
        if (ex is TaskCanceledException or OperationCanceledException or TimeoutException)
            return "İşlem zaman aşımına uğradı veya iptal edildi.";
        if (ex is HttpRequestException hre)
            return $"Ağ hatası: {hre.Message}";
        return ex.Message;
    }
}
