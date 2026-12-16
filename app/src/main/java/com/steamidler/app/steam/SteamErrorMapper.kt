package com.steamidler.app.steam

import `in`.dragonbra.javasteam.enums.EResult
import `in`.dragonbra.javasteam.steam.authentication.AuthenticationException
import java.io.IOException
import java.net.SocketTimeoutException
import java.net.UnknownHostException
import java.util.concurrent.CancellationException
import java.util.concurrent.CompletionException
import java.util.concurrent.ExecutionException

object SteamErrorMapper {

    fun mapResult(result: EResult): String = when (result) {
        EResult.InvalidPassword -> "Kullanıcı adı veya şifre hatalı."
        EResult.InvalidLoginAuthCode -> "E-posta Steam Guard kodu hatalı veya süresi doldu."
        EResult.TwoFactorCodeMismatch -> "Steam Guard mobil kodu hatalı."
        EResult.TwoFactorActivationCodeMismatch -> "İki aşamalı doğrulama kodu uyuşmadı."
        EResult.AccountLogonDenied,
        EResult.AccountLoginDeniedNeedTwoFactor,
        EResult.AccountLogonDeniedNoMail,
        -> "Bu hesap için Steam Guard doğrulaması gerekiyor."
        EResult.RateLimitExceeded -> "Çok fazla başarısız deneme. Steam geçici hız sınırı uyguladı; biraz bekleyip tekrar deneyin."
        EResult.Expired -> "Oturum veya doğrulama süresi doldu. Lütfen tekrar giriş yapın."
        EResult.AccessDenied -> "Erişim reddedildi. Lütfen bilgilerinizi kontrol edip tekrar giriş yapın."
        EResult.AccountDisabled -> "Bu Steam hesabı devre dışı bırakılmış."
        EResult.AccountLockedDown -> "Bu Steam hesabı kilitli durumda."
        EResult.ServiceUnavailable,
        EResult.TryAnotherCM,
        -> "Steam sunucuları geçici olarak yanıt vermiyor. Lütfen tekrar deneyin."
        EResult.NoConnection -> "Steam sunucularıyla bağlantı kurulamadı."
        EResult.LoggedInElsewhere -> "Başka bir Steam istemcisinde oyun başlatıldı veya çakışan oturum açıldı."
        EResult.LogonSessionReplaced -> "Bu oturum başka bir bağlantı tarafından devralındı."
        EResult.AccountNotFound -> "Steam hesabı bulunamadı."
        EResult.InvalidName -> "Geçersiz kullanıcı adı."
        EResult.Timeout,
        EResult.ConnectFailed,
        -> "Steam bağlantısı zaman aşımına uğradı."
        EResult.AccountLimitExceeded -> "Hesap istek limiti aşıldı."
        EResult.Fail -> "Steam işlemi tamamlanamadı. Tekrar deneyin."
        else -> "Steam hatası: ${result.name} (${result.code()})"
    }

    fun mapThrowable(throwable: Throwable): String {
        val cause = unwrap(throwable)
        return when (cause) {
            is AuthenticationException -> {
                val r = cause.result
                if (r != null && r != EResult.Invalid) {
                    mapResult(r)
                } else {
                    cause.message?.takeIf { it.isNotBlank() } ?: "Kimlik doğrulama başarısız."
                }
            }
            is CancellationException -> "İşlem iptal edildi veya zaman aşımına uğradı."
            is UnknownHostException -> "İnternet bağlantısı yok veya Steam sunucusu çözümlenemedi."
            is SocketTimeoutException -> "Bağlantı zaman aşımına uğradı. İnternet bağlantınızı kontrol edin."
            is IOException -> "Ağ hatası: ${cause.message ?: "Bağlantı kesildi"}"
            else -> cause.message?.takeIf { it.isNotBlank() } ?: "Beklenmeyen bir hata oluştu."
        }
    }

    fun isTransientResult(result: EResult): Boolean = when (result) {
        EResult.TryAnotherCM,
        EResult.ServiceUnavailable,
        EResult.NoConnection,
        EResult.Timeout,
        EResult.ConnectFailed,
        EResult.Busy,
        EResult.IOFailure,
        -> true
        else -> false
    }

    fun isTokenInvalidResult(result: EResult): Boolean = when (result) {
        EResult.InvalidPassword,
        EResult.Expired,
        EResult.AccessDenied,
        EResult.AccountDisabled,
        EResult.AccountLockedDown,
        EResult.AccountNotFound,
        EResult.AccountLogonDenied,
        EResult.AccountLoginDeniedNeedTwoFactor,
        -> true
        else -> false
    }

    private fun unwrap(t: Throwable): Throwable {
        var cur: Throwable = t
        var depth = 0
        while ((cur is ExecutionException || cur is CompletionException) && cur.cause != null && depth < 5) {
            cur = cur.cause!!
            depth++
        }
        return cur
    }
}
