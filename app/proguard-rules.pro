# JavaSteam + Protobuf + BouncyCastle + Ktor + OkHttp keep rules
-dontwarn org.bouncycastle.**
-dontwarn javax.naming.**
-dontwarn javax.management.**
-dontwarn java.lang.management.**
-dontwarn java.beans.**
-dontwarn java.rmi.**
-dontwarn org.slf4j.**
-dontwarn io.ktor.**
-dontwarn okhttp3.**
-dontwarn okio.**
-dontwarn org.conscrypt.**
-dontwarn org.openjsse.**
-dontwarn sun.misc.Unsafe

# Keep BouncyCastle provider class loaded via reflection by JavaSteam CryptoHelper
-keep class org.bouncycastle.jce.provider.BouncyCastleProvider { *; }
-keep class org.bouncycastle.jcajce.provider.** { *; }

# Keep JavaSteam handlers, callbacks, messages, RPC services, and protobufs (instantiated reflectively)
-keep class in.dragonbra.javasteam.steam.handlers.** { *; }
-keep class in.dragonbra.javasteam.steam.steamclient.callbacks.** { *; }
-keep class in.dragonbra.javasteam.steam.steamclient.callbackmgr.** { *; }
-keep class in.dragonbra.javasteam.steam.authentication.** { *; }
-keep class in.dragonbra.javasteam.steam.discovery.** { *; }
-keep class in.dragonbra.javasteam.rpc.** { *; }
-keep class in.dragonbra.javasteam.base.** { *; }
-keep class in.dragonbra.javasteam.generated.** { *; }
-keep class in.dragonbra.javasteam.protobufs.** { *; }
-keep class * extends com.google.protobuf.GeneratedMessage { *; }
-keep class * extends com.google.protobuf.GeneratedMessage$Builder { *; }
-keepclassmembers class * extends com.google.protobuf.AbstractMessage {
    *** newBuilder(...);
    *** parseFrom(...);
    *** getDefaultInstance();
}

# Keep kotlinx.serialization models
-keepattributes *Annotation*, InnerClasses
-keepclassmembers class kotlinx.serialization.json.** {
    *** Companion;
}
-keepclasseswithmembers class * {
    kotlinx.serialization.KSerializer serializer(...);
}
-keep,includedescriptorclasses class com.steamidler.app.model.**$$serializer { *; }
-keepclassmembers class com.steamidler.app.model.** {
    *** Companion;
}
