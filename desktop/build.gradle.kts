import org.jetbrains.compose.desktop.application.dsl.TargetFormat

plugins {
    id("org.jetbrains.kotlin.jvm")
    id("org.jetbrains.kotlin.plugin.compose")
    id("org.jetbrains.compose")
}

kotlin {
    jvmToolchain(17)
}

sourceSets {
    named("main") {
        kotlin.srcDir("../shared-ui/src/main/kotlin")
    }
}

dependencies {
    implementation(project(":core"))
    implementation(compose.desktop.currentOs)
    implementation(compose.material3)
    implementation(compose.materialIconsExtended)
    implementation("org.jetbrains.kotlinx:kotlinx-coroutines-swing:1.10.2")
    implementation("io.coil-kt.coil3:coil-compose:3.2.0")
    implementation("io.coil-kt.coil3:coil-network-okhttp:3.2.0")

    testImplementation("junit:junit:4.13.2")
}

compose.desktop {
    application {
        mainClass = "com.steamidler.app.desktop.MainKt"

        jvmArgs(
            "-Dfile.encoding=UTF-8",
            "-Xmx512m",
        )

        nativeDistributions {
            targetFormats(TargetFormat.Msi, TargetFormat.Deb)
            packageName = "SteamForge"
            packageVersion = "1.2.0"
            description = "Steam trading card farming and hour boosting companion"
            vendor = "SteamForge"
            // Bundle all JDK modules so TLS (jdk.crypto.ec), Turkish locale data, BouncyCastle,
            // JavaSteam, Ktor, OkHttp, and Skiko never fail with missing runtime modules.
            includeAllModules = true

            windows {
                packageName = "SteamForge"
                msiPackageVersion = "1.2.0"
                menu = true
                menuGroup = "SteamForge"
                shortcut = true
                dirChooser = true
                perUserInstall = true
                upgradeUuid = "8b7c4e2a-5d91-4f3c-a610-3e9c21d47b08"
                iconFile.set(project.file("src/main/resources/icon.ico"))
            }

            linux {
                packageName = "steamforge"
                debPackageVersion = "1.2.0"
                menuGroup = "Game"
                appCategory = "Game"
                shortcut = true
                debMaintainer = "SteamForge <noreply@github.com>"
                iconFile.set(project.file("src/main/resources/icon.png"))
            }
        }
    }
}
