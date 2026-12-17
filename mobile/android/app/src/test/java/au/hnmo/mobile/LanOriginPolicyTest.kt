package au.hnmo.mobile

import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class LanOriginPolicyTest {
    @Test
    fun acceptsValidPrivateLanAndLoopbackHosts() {
        val allowed = listOf(
            "10.0.0.1",
            "10.255.255.254",
            "172.16.0.1",
            "172.31.255.254",
            "192.168.0.1",
            "192.168.1.50",
            "100.64.0.1",
            "100.127.255.254",
            "myserver.local",
            "nas.local",
            "localhost",
            "127.0.0.1",
            "::1",
            "[::1]",
        )
        for (host in allowed) {
            assertTrue("Expected LAN/loopback host to be allowed: $host", LanOriginPolicy.isPrivateOrLanHost(host))
            assertTrue("Expected http:// allowed: $host", LanOriginPolicy.isAllowedCleartextNetworkUrl("http", null, host))
            assertTrue("Expected ws:// allowed: $host", LanOriginPolicy.isAllowedCleartextNetworkUrl("ws", null, host))
        }
    }

    @Test
    fun rejectsPublicBoundaryAndAmbiguousOctetHosts() {
        val refused = listOf(
            "",
            "play.hnmo.au",
            "public.example",
            "8.8.8.8",
            "172.15.255.255",
            "172.32.0.1",
            "100.63.255.255",
            "100.128.0.1",
            "11.0.0.1",
            "192.169.1.1",
            "app.hnmo.local",
            "010.1.2.3",
            "012.0.0.1",
            "192.168.01.1",
            "+10.0.0.1",
            "256.0.0.1",
        )
        for (host in refused) {
            assertFalse("Expected host to be rejected: $host", LanOriginPolicy.isPrivateOrLanHost(host))
            assertFalse("Expected public/bad http:// rejected: $host", LanOriginPolicy.isAllowedCleartextNetworkUrl("http", null, host))
            assertFalse("Expected public/bad ws:// rejected: $host", LanOriginPolicy.isAllowedCleartextNetworkUrl("ws", null, host))
            assertTrue("Expected https:// allowed for $host", LanOriginPolicy.isAllowedCleartextNetworkUrl("https", null, host))
            assertTrue("Expected wss:// allowed for $host", LanOriginPolicy.isAllowedCleartextNetworkUrl("wss", null, host))
        }
        assertFalse(LanOriginPolicy.isAllowedCleartextNetworkUrl("http", "user:pass", "192.168.1.50"))
    }
}
