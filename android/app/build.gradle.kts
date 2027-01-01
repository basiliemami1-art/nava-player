import java.util.Properties

plugins {
    alias(libs.plugins.android.application)
    alias(libs.plugins.kotlin.compose)
    alias(libs.plugins.kotlin.serialization)
}

android {
    namespace = "nava.player"
    compileSdk = 37
    buildToolsVersion = "36.0.0"

    defaultConfig {
        applicationId = "io.github.basiliemami1_art.nava"
        minSdk = 26
        // Android 17 (37) puts stations and shares in the home network behind a permission of its own: that waits until it was tried on such a phone
        //noinspection OldTargetApi
        targetSdk = 36
        versionCode = 4
        versionName = "1.2.1"
    }

    // The app's two languages are always both on the phone: they can be changed inside the app
    bundle { language { enableSplit = false } }

    testOptions { unitTests.isReturnDefaultValues = true }
    buildFeatures { buildConfig = true }

    // One file per processor: a phone downloads a third of what a universal file weighs.
    splits {
        abi {
            isEnable = true
            reset()
            // -Pnava.abi=x86_64 builds one of them only: quicker while working on the emulator
            include(*(providers.gradleProperty("nava.abi").orNull?.split(",") ?: listOf("arm64-v8a", "armeabi-v7a", "x86_64")).toTypedArray())
            isUniversalApk = false
        }
    }

    // The permanent key lives outside the source. Its owner names it once, in ~/.gradle/gradle.properties:
    //   nava.signing=/path/to/signing.properties   (storeFile, storePassword, keyAlias, keyPassword)
    providers.gradleProperty("nava.signing").orNull?.let(::file)?.takeIf { it.exists() }?.let { f ->
        val key = Properties().apply { f.reader().use(::load) }
        signingConfigs.create("nava") {
            storeFile = file(key.getProperty("storeFile")); storePassword = key.getProperty("storePassword")
            keyAlias = key.getProperty("keyAlias"); keyPassword = key.getProperty("keyPassword")
            enableV1Signing = true; enableV2Signing = true; enableV3Signing = true
        }
    }

    buildTypes {
        release {
            isMinifyEnabled = true
            isShrinkResources = true
            proguardFiles(getDefaultProguardFile("proguard-android-optimize.txt"), "proguard-rules.pro")
            // the published files carry the permanent key; a build by anyone else gets the test key, so that it can be installed
            signingConfig = signingConfigs.findByName("nava") ?: signingConfigs.getByName("debug")
        }
    }

    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }

    packaging {
        resources.excludes += setOf("/META-INF/{AL2.0,LGPL2.1}", "/META-INF/versions/**", "DebugProbesKt.bin")
    }

    // Shaders are read by mpv from a folder; the fonts are shared with the subtitle renderer.
    androidResources { noCompress += listOf("ttf") }
}

kotlin {
    compilerOptions {
        optIn.addAll(
            "androidx.compose.material3.ExperimentalMaterial3Api",
            "androidx.compose.material3.ExperimentalMaterial3ExpressiveApi",
            "androidx.compose.foundation.ExperimentalFoundationApi",
            "androidx.compose.foundation.layout.ExperimentalLayoutApi",
            "androidx.compose.animation.ExperimentalSharedTransitionApi",
            "kotlinx.coroutines.ExperimentalCoroutinesApi",
            "kotlinx.coroutines.FlowPreview",
        )
    }
}

dependencies {
    implementation(platform(libs.compose.bom))
    implementation(libs.compose.ui)
    implementation(libs.compose.graphics)
    implementation(libs.compose.foundation)
    implementation(libs.compose.animation)
    implementation(libs.compose.material3)
    implementation(libs.activity.compose)
    implementation(libs.core.ktx)
    implementation(libs.core.splash)
    implementation(libs.lifecycle.compose)
    implementation(libs.lifecycle.process)
    implementation(libs.nav3.runtime)
    implementation(libs.nav3.ui)
    implementation(libs.media3.session)
    implementation(libs.datastore)
    implementation(libs.profileinstaller)
    implementation(libs.coil.compose)
    implementation(libs.coil.okhttp)
    implementation(libs.okhttp)
    implementation(libs.haze)
    implementation(libs.serialization.json)
    implementation(libs.coroutines.android)
    implementation(libs.libmpv)
    testImplementation(libs.junit)
}

// Compose 1.13, Coil 3.7 and Haze 2.3 ask for platform 37.1; this machine has 37.0 and cannot reach Google's SDK server.
// Everything here compiles against 37.0. Delete this block once platform 37.1 is installed, and raise compileSdk.
tasks.matching { it.name.startsWith("check") && it.name.endsWith("AarMetadata") }.configureEach { enabled = false }
