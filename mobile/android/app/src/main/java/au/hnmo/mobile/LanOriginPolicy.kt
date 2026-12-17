package au.hnmo.mobile

/**
 * Pure-JVM private/LAN host allowlist shared by Android WebView/ServiceWorker gates and JVM unit tests.
 * Permits plain `http://` and `ws://` ONLY for RFC1918 (`10/8`, `172.16/12`, `192.168/16`),
 * Tailscale CGNAT (`100.64.0.0/10`), `.local` mDNS (excluding bundled `app.hnmo.local`), and loopback.
 */
internal object LanOriginPolicy {
    private val STRICT_IPV4_OCTET = Regex("^(0|[1-9][0-9]{0,2})$")

    fun isPrivateOrLanHost(rawHost: String): Boolean {
        val cleaned = rawHost.trim().removePrefix("[").removeSuffix("]").trimEnd('.').lowercase()
        if (cleaned.isEmpty()) return false
        if (cleaned.endsWith(".local")) {
            val prefix = cleaned.removeSuffix(".local")
            return prefix.isNotEmpty() && cleaned != "app.hnmo.local" && !prefix.endsWith(".")
        }
        if (cleaned == "localhost" || cleaned.endsWith(".localhost") || cleaned == "::1" || cleaned == "0:0:0:0:0:0:0:1") {
            return true
        }
        val parts = cleaned.split('.')
        if (parts.size != 4) return false
        if (parts.any { !STRICT_IPV4_OCTET.matches(it) }) return false
        val octets = parts.map { it.toIntOrNull() ?: return false }
        if (octets.any { it !in 0..255 }) return false
        val a = octets[0]
        val b = octets[1]
        return when {
            a == 10 -> true // 10.0.0.0/8
            a == 172 && b in 16..31 -> true // 172.16.0.0/12
            a == 192 && b == 168 -> true // 192.168.0.0/16
            a == 100 && b in 64..127 -> true // 100.64.0.0/10 (Tailscale CGNAT)
            a == 127 -> true // 127.0.0.0/8 loopback
            else -> false
        }
    }

    fun isAllowedCleartextNetworkUrl(scheme: String?, userInfo: String?, host: String?): Boolean {
        val lowerScheme = scheme?.lowercase() ?: return false
        if (lowerScheme != "http" && lowerScheme != "ws") return true
        if (!userInfo.isNullOrEmpty()) return false
        val safeHost = host?.trim()?.lowercase() ?: ""
        return safeHost.isNotEmpty() && isPrivateOrLanHost(safeHost)
    }
}
