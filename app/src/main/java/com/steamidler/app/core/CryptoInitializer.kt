package com.steamidler.app.core

import org.bouncycastle.jce.provider.BouncyCastleProvider
import java.security.Security
import java.util.concurrent.atomic.AtomicBoolean

object CryptoInitializer {
    private val installed = AtomicBoolean(false)

    /**
     * Replaces Android's stripped built-in "BC" provider with full bcprov-jdk18on at the end
     * of the provider list so Conscrypt and AndroidKeyStore keep higher priority.
     * Safe to invoke from any thread; call off the main thread to avoid cold-start jank.
     */
    @Synchronized
    fun ensureInstalled() {
        if (installed.get()) return
        val existing = Security.getProvider(BouncyCastleProvider.PROVIDER_NAME)
        if (existing != null && existing::class.java != BouncyCastleProvider::class.java) {
            Security.removeProvider(BouncyCastleProvider.PROVIDER_NAME)
        }
        if (Security.getProvider(BouncyCastleProvider.PROVIDER_NAME) == null) {
            Security.addProvider(BouncyCastleProvider())
        }
        installed.set(true)
    }
}
