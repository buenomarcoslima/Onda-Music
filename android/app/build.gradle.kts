import java.util.Properties

plugins {
    id("com.android.application")
    id("org.jetbrains.kotlin.android")
    id("org.jetbrains.kotlin.plugin.compose")
}

// ---------- Versão ----------
// Na Release, o workflow passa a tag (vX.Y.Z) com -PondaVersion=X.Y.Z. Sem isso, vale a versão abaixo.
val ondaVersion: String = (findProperty("ondaVersion") as String?)?.trim()?.removePrefix("v") ?: "2.0.0"
val versionParts = Regex("""^(\d+)\.(\d+)\.(\d+)$""").matchEntire(ondaVersion)?.groupValues?.drop(1)?.map { it.toInt() }
    ?: throw GradleException("Versão inválida: '$ondaVersion'. Use o formato X.Y.Z.")
if (versionParts[1] > 99 || versionParts[2] > 99) throw GradleException("Use no máximo 99 em Y e Z da versão X.Y.Z.")
// versionCode cresce junto com a versão: 2.0.0 -> 20000, 2.1.3 -> 20103.
val ondaVersionCode = versionParts[0] * 10000 + versionParts[1] * 100 + versionParts[2]

// ---------- Assinatura fixa ----------
// GitHub Actions: variáveis ONDA_KEYSTORE_FILE, ONDA_KEYSTORE_PASSWORD, ONDA_KEY_ALIAS e ONDA_KEY_PASSWORD.
// No PC: arquivo android/keystore.properties (fora do Git) com storeFile, storePassword, keyAlias e keyPassword.
// Sem nenhum dos dois, assina com a chave de debug (só para testes locais).
val keystoreProps = Properties().apply {
    val f = rootProject.file("keystore.properties")
    if (f.exists()) f.inputStream().use { load(it) }
}
fun signingValue(env: String, prop: String): String? =
    System.getenv(env)?.takeIf { it.isNotBlank() } ?: keystoreProps.getProperty(prop)?.takeIf { it.isNotBlank() }
val releaseStoreFile = signingValue("ONDA_KEYSTORE_FILE", "storeFile")
val requireReleaseKey = System.getenv("ONDA_REQUIRE_RELEASE_KEY") == "true"
if (requireReleaseKey && releaseStoreFile == null)
    throw GradleException("A chave de assinatura fixa é obrigatória aqui (ONDA_KEYSTORE_FILE não definido).")

android {
    namespace = "com.onda.player"
    compileSdk = 34

    defaultConfig {
        applicationId = "com.onda.player"
        minSdk = 29
        targetSdk = 34
        versionCode = ondaVersionCode
        versionName = ondaVersion
    }

    signingConfigs {
        if (releaseStoreFile != null) {
            create("release") {
                storeFile = file(releaseStoreFile)
                storePassword = signingValue("ONDA_KEYSTORE_PASSWORD", "storePassword")
                keyAlias = signingValue("ONDA_KEY_ALIAS", "keyAlias")
                keyPassword = signingValue("ONDA_KEY_PASSWORD", "keyPassword")
            }
        }
    }

    buildTypes {
        debug {
            // Instala ao lado do Onda publicado, sem tocar na biblioteca dele.
            applicationIdSuffix = ".teste"
        }
        release {
            isMinifyEnabled = false
            signingConfig = signingConfigs.findByName("release") ?: signingConfigs.getByName("debug")
        }
    }

    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
        isCoreLibraryDesugaringEnabled = true   // exigido pelo NewPipeExtractor
    }
    kotlinOptions { jvmTarget = "17" }
    buildFeatures { compose = true }
    lint {
        abortOnError = false
        checkReleaseBuilds = false
    }

    packaging {
        resources {
            excludes += setOf(
                "/META-INF/{AL2.0,LGPL2.1}",
                "META-INF/DEPENDENCIES", "META-INF/INDEX.LIST", "META-INF/*.kotlin_module"
            )
        }
    }
}

dependencies {
    coreLibraryDesugaring("com.android.tools:desugar_jdk_libs_nio:2.0.4")

    implementation("androidx.core:core-ktx:1.13.1")
    implementation("androidx.activity:activity-compose:1.9.2")
    implementation("androidx.lifecycle:lifecycle-runtime-compose:2.8.6")

    implementation(platform("androidx.compose:compose-bom:2024.09.00"))
    implementation("androidx.compose.ui:ui")
    implementation("androidx.compose.material3:material3")
    implementation("androidx.compose.material:material-icons-extended")

    implementation("androidx.media3:media3-exoplayer:1.4.1")
    implementation("androidx.media3:media3-session:1.4.1")
    implementation("androidx.media3:media3-datasource:1.4.1")

    implementation("io.coil-kt:coil-compose:2.7.0")
    implementation("com.squareup.okhttp3:okhttp:4.12.0")
    implementation("org.jetbrains.kotlinx:kotlinx-coroutines-android:1.8.1")

    // Extrator da fonte de áudio (o mesmo do NewPipe) — substitui yt-dlp + Deno + FFmpeg do PC
    implementation("com.github.TeamNewPipe:NewPipeExtractor:v0.26.5")

    // Só para os testes (não entra no APK)
    testImplementation("junit:junit:4.13.2")
    // O org.json do Android não funciona fora do aparelho; nos testes usa-se a implementação original
    testImplementation("org.json:json:20240303")
}
