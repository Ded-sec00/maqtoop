plugins {
    id("com.android.application")
    // The Flutter Gradle Plugin must be applied after the Android and Kotlin Gradle plugins.
    id("dev.flutter.flutter-gradle-plugin")
}

android {
    namespace = "com.maqtoop.maqtoop_merchant"
    compileSdk = providers.gradleProperty("maqtoopCompileSdk").map(String::toInt).orElse(flutter.compileSdkVersion).get()
    providers.gradleProperty("maqtoopBuildTools").orNull?.let { buildToolsVersion = it }
    ndkVersion = providers.gradleProperty("maqtoopPreviewNdk").orElse(flutter.ndkVersion).get()

    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }

    defaultConfig {
        // TODO: Specify your own unique Application ID (https://developer.android.com/studio/build/application-id.html).
        applicationId = "com.maqtoop.maqtoop_merchant"
        // You can update the following values to match your application needs.
        // For more information, see: https://flutter.dev/to/review-gradle-config.
        minSdk = flutter.minSdkVersion
        targetSdk = providers.gradleProperty("maqtoopCompileSdk").map(String::toInt).orElse(flutter.targetSdkVersion).get()
        // Uses the version code from pubspec.yaml. When using split APKs, 1000 * ABI_VERSION
        // is added automatically by Flutter. (https://developer.android.com/studio/build/configure-apk-splits#configure-APK-versions)
        // You can force using the value of versionCode by specifying the `-P force-version-code-ignoring-abi=true`
        // flag during build.
        versionCode = flutter.versionCode
        versionName = flutter.versionName
    }

    signingConfigs {
        create("demoRelease") {
            val sf = providers.gradleProperty("maqtoopStoreFile").orNull
            if (sf != null) {
                storeFile = file(sf)
                storePassword = providers.gradleProperty("maqtoopStorePassword").orNull
                keyAlias = providers.gradleProperty("maqtoopKeyAlias").orNull
                keyPassword = providers.gradleProperty("maqtoopKeyPassword").orNull
            }
        }
    }

    buildTypes {
        debug {
            if (providers.gradleProperty("maqtoopPreview").orNull == "true") {
                applicationIdSuffix = ".preview"
                versionNameSuffix = "-preview"
            }
        }
        release {
            val sf = providers.gradleProperty("maqtoopStoreFile").orNull
            signingConfig = if (sf != null) signingConfigs.getByName("demoRelease") else signingConfigs.getByName("debug")
        }
    }

    lint {
        checkReleaseBuilds = false
        abortOnError = false
    }
}

kotlin {
    compilerOptions {
        jvmTarget = org.jetbrains.kotlin.gradle.dsl.JvmTarget.JVM_17
    }
}

flutter {
    source = "../.."
}

tasks.configureEach {
    if (name == "compileReleaseJavaWithJavac") {
        doFirst {
            val reg = file("src/main/java/io/flutter/plugins/GeneratedPluginRegistrant.java")
            if (reg.exists()) {
                val src = reg.readText()
                val updated = src.replace(
                    Regex("""\s*try\s*\{\s*flutterEngine\.getPlugins\(\)\.add\(new\s+dev\.flutter\.plugins\.integration_test\.IntegrationTestPlugin\(\)\);\s*\}\s*catch\s*\(Exception\s+e\)\s*\{\s*Log\.e\([^;]+;\s*\}"""),
                    ""
                )
                if (updated != src) reg.writeText(updated)
            }
        }
    }
}
