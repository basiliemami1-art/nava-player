// Google's Maven repository is not reachable from every country. A mirror can be named once per machine, in
// ~/.gradle/gradle.properties:  nava.googleMirror=https://…
pluginManagement {
    val mirror = providers.gradleProperty("nava.googleMirror").orNull
    repositories {
        if (mirror != null) maven(mirror) else google()
        mavenCentral()
        gradlePluginPortal()
    }
}

dependencyResolutionManagement {
    repositoriesMode = RepositoriesMode.FAIL_ON_PROJECT_REPOS
    val mirror = providers.gradleProperty("nava.googleMirror").orNull
    repositories {
        if (mirror != null) maven(mirror) else google()
        mavenCentral()
    }
}

rootProject.name = "Nava"
include(":app")
