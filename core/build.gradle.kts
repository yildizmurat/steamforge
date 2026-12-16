plugins {
    id("org.jetbrains.kotlin.jvm")
    id("org.jetbrains.kotlin.plugin.serialization")
}

kotlin {
    jvmToolchain(17)
}

dependencies {
    api("org.jetbrains.kotlinx:kotlinx-coroutines-core:1.10.2")
    api("org.jetbrains.kotlinx:kotlinx-serialization-json:1.9.0")

    // Steam client protocol (JavaSteam) + BouncyCastle & Protobuf
    api("in.dragonbra:javasteam:1.8.0")
    implementation("org.bouncycastle:bcprov-jdk18on:1.83")
    api("com.google.protobuf:protobuf-java:4.31.1")

    // Networking, HTML badge parsing, and QR matrix encoding
    api("com.squareup.okhttp3:okhttp:5.3.2")
    implementation("org.jsoup:jsoup:1.18.3")
    api("com.google.zxing:core:3.5.3")

    testImplementation("junit:junit:4.13.2")
    testImplementation("org.jetbrains.kotlinx:kotlinx-coroutines-test:1.10.2")
    testImplementation("com.squareup.okhttp3:mockwebserver3:5.3.2")
}
