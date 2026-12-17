plugins {
    kotlin("jvm") version "2.4.20"
}

repositories {
    mavenCentral()
}

dependencies {
    testImplementation("junit:junit:4.13.2")
}

kotlin {
    sourceSets {
        named("main") {
            kotlin {
                setSrcDirs(listOf("../app/src/main/java"))
                include("au/hnmo/mobile/LanOriginPolicy.kt")
            }
        }
        named("test") {
            kotlin {
                setSrcDirs(listOf("../app/src/test/java"))
                include("au/hnmo/mobile/LanOriginPolicyTest.kt")
            }
        }
    }
}

tasks.withType<Test> {
    useJUnit()
    testLogging {
        events("passed", "skipped", "failed")
        showStandardStreams = true
    }
}
