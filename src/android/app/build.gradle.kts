plugins {
    id("com.android.application")
    id("org.jetbrains.kotlin.android")
    id("org.jetbrains.kotlin.plugin.compose")
}

val senderKeystoreDir = layout.buildDirectory.dir("generated/glasslink/res/raw")
val generateSenderKeystore = tasks.register("generateSenderKeystore") {
    val keystore = senderKeystoreDir.map { it.file("sender.p12") }
    outputs.file(keystore)
    doLast {
        val target = keystore.get().asFile
        target.parentFile.mkdirs()
        if (!target.exists()) {
            val keytool = File(
                System.getProperty("java.home"),
                if (System.getProperty("os.name").startsWith("Windows")) "bin/keytool.exe" else "bin/keytool"
            )
            exec {
                commandLine(
                    keytool.absolutePath,
                    "-genkeypair",
                    "-alias", "glasslink",
                    "-keyalg", "EC",
                    "-groupname", "secp256r1",
                    "-keystore", target.absolutePath,
                    "-storetype", "PKCS12",
                    "-storepass", "glasslink",
                    "-keypass", "glasslink",
                    "-dname", "CN=GlassLink Phone",
                    "-validity", "3650",
                    "-noprompt"
                )
            }
        }
    }
}
tasks.named("preBuild").configure { dependsOn(generateSenderKeystore) }

android {
    sourceSets["main"].res.srcDir(layout.buildDirectory.dir("generated/glasslink/res"))
    namespace = "com.glasslink.app"
    compileSdk = 35

    defaultConfig {
        applicationId = "com.glasslink.app"
        minSdk = 31
        targetSdk = 35
        versionCode = 3
        versionName = "0.1.2"
    }

    buildTypes {
        release {
            isMinifyEnabled = false
            proguardFiles(getDefaultProguardFile("proguard-android-optimize.txt"), "proguard-rules.pro")
        }
    }

    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }

    kotlinOptions {
        jvmTarget = "17"
    }

    buildFeatures {
        compose = true
    }

    packaging {
        resources.excludes += "/META-INF/{AL2.0,LGPL2.1}"
    }
}

dependencies {
    val composeBom = platform("androidx.compose:compose-bom:2024.12.01")
    implementation(composeBom)
    implementation("androidx.core:core-ktx:1.15.0")
    implementation("androidx.activity:activity-compose:1.9.3")
    implementation("androidx.lifecycle:lifecycle-runtime-ktx:2.8.7")
    implementation("androidx.compose.ui:ui")
    implementation("androidx.compose.ui:ui-graphics")
    implementation("androidx.compose.ui:ui-tooling-preview")
    implementation("androidx.compose.material3:material3")
    implementation("androidx.compose.material:material-icons-extended")
    debugImplementation("androidx.compose.ui:ui-tooling")
}
