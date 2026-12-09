allprojects {
    repositories {
        google()
        mavenCentral()
    }
    configurations.configureEach {
        resolutionStrategy.force("androidx.annotation:annotation:1.8.1")
    }
}

val newBuildDir: Directory =
    rootProject.layout.buildDirectory
        .dir("../../build")
        .get()
rootProject.layout.buildDirectory.value(newBuildDir)

subprojects {
    buildscript {
        configurations.configureEach {
            resolutionStrategy.force(
                "com.android.tools.build:gradle:9.3.1",
                "org.jetbrains.kotlin:kotlin-gradle-plugin:2.4.20"
            )
        }
    }
    val newSubprojectBuildDir: Directory = newBuildDir.dir(project.name)
    project.layout.buildDirectory.value(newSubprojectBuildDir)
    afterEvaluate {
        if (project.name != "app" && plugins.hasPlugin("com.android.library")) {
            val lib = extensions.findByName("android") as? com.android.build.gradle.BaseExtension
            providers.gradleProperty("maqtoopCompileSdk").orNull?.toIntOrNull()?.let { lib?.compileSdkVersion(it) }
            providers.gradleProperty("maqtoopBuildTools").orNull?.let { lib?.buildToolsVersion = it }
            providers.gradleProperty("maqtoopPreviewNdk").orNull?.let { lib?.ndkVersion = it }
        }
    }
    tasks.configureEach {
        if (project.name == "integration_test" && name.contains("Release")) {
            enabled = false
        }
        if (name == "extractReleaseAnnotations" || name == "lintVitalAnalyzeRelease") {
            enabled = false
        }
        if (name == "syncReleaseLibJars") {
            val td = project.layout.buildDirectory.file("intermediates/annotations_typedef_file/release/extractReleaseAnnotations/typedefs.txt").get().asFile
            td.parentFile.mkdirs()
            if (!td.exists()) td.writeText("")
        }
    }
}
subprojects {
    project.evaluationDependsOn(":app")
}

tasks.register<Delete>("clean") {
    delete(rootProject.layout.buildDirectory)
}
