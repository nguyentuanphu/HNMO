package au.hnmo.mobile

import android.content.Context
import android.content.Intent
import android.content.pm.ActivityInfo
import android.content.pm.PackageManager
import android.content.res.Configuration
import android.graphics.Color
import android.net.Uri
import android.os.Build
import android.os.Bundle
import android.os.VibrationEffect
import android.os.Vibrator
import android.os.VibratorManager
import android.view.WindowManager
import android.view.inputmethod.InputMethodManager
import android.webkit.WebResourceRequest
import android.webkit.WebResourceResponse
import android.webkit.WebView
import androidx.activity.OnBackPressedCallback
import androidx.browser.customtabs.CustomTabColorSchemeParams
import androidx.browser.customtabs.CustomTabsIntent
import androidx.core.view.ViewCompat
import androidx.core.view.WindowCompat
import androidx.core.view.WindowInsetsCompat
import androidx.core.view.WindowInsetsControllerCompat
import androidx.webkit.JavaScriptReplyProxy
import androidx.webkit.WebMessageCompat
import androidx.webkit.WebViewCompat
import androidx.webkit.WebViewFeature
import com.getcapacitor.BridgeActivity
import com.getcapacitor.BridgeWebViewClient
import java.io.ByteArrayInputStream
import java.util.Collections
import kotlin.math.ceil
import org.json.JSONArray
import org.json.JSONObject

class MainActivity : BridgeActivity() {

    private var cachedInsetTop = 0
    private var cachedInsetRight = 0
    private var cachedInsetBottom = 0
    private var cachedInsetLeft = 0
    private val storeMode: Boolean by lazy { resolveStoreMode() }
    private val savedHttpsOrigins: MutableSet<String> = Collections.synchronizedSet(mutableSetOf())
    @Volatile
    private var pendingDeepLinkUrl: String? = null
    @Volatile
    private var latestReplyProxy: JavaScriptReplyProxy? = null

    private companion object {
        const val PREFS_NAME = "hnmo_mobile_security"
        const val PREFS_ALLOWED_ORIGINS_KEY = "allowed_https_origins"
        const val OFFICIAL_HTTPS_ORIGIN = "https://play.hnmo.au"
        const val WEB_MESSAGE_CHANNEL = "hnmoNativeChannel"
    }

    private fun resolveStoreMode(): Boolean {
        return try {
            val info = if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
                packageManager.getApplicationInfo(
                    packageName,
                    PackageManager.ApplicationInfoFlags.of(PackageManager.GET_META_DATA.toLong()),
                )
            } else {
                @Suppress("DEPRECATION")
                packageManager.getApplicationInfo(packageName, PackageManager.GET_META_DATA)
            }
            info.metaData?.getBoolean("au.hnmo.mobile.STORE_MODE", false) ?: false
        } catch (_: Exception) {
            false
        }
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        enforceOrientationPolicy()
        configureImmersiveWindow()
        super.onCreate(savedInstanceState)

        loadSavedHttpsOrigins()
        window.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
        registerWebViewBridge()
        registerBackButtonHandler()
        observeWindowInsets()

        intent?.dataString?.let { incoming ->
            dispatchDeepLinkToWeb(incoming)
        }
    }

    override fun onResume() {
        super.onResume()
        enforceOrientationPolicy()
        applyStickyImmersiveBars()
    }

    override fun onWindowFocusChanged(hasFocus: Boolean) {
        super.onWindowFocusChanged(hasFocus)
        if (hasFocus) {
            applyStickyImmersiveBars()
        }
    }

    override fun onConfigurationChanged(newConfig: Configuration) {
        super.onConfigurationChanged(newConfig)
        enforceOrientationPolicy(newConfig)
        applyStickyImmersiveBars()
    }

    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        setIntent(intent)
        intent.dataString?.let { incoming ->
            dispatchDeepLinkToWeb(incoming)
        }
    }

    private fun launcherOrigin(): String {
        return normalizeHttpsOrigin(bridge?.localUrl) ?: "https://app.hnmo.local"
    }

    private fun isPrivateOrLanHost(rawHost: String): Boolean {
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
        val strictOctet = Regex("^(0|[1-9][0-9]{0,2})$")
        if (parts.any { !strictOctet.matches(it) }) return false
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

    private fun normalizeAllowedOrigin(raw: String?, allowPrivateLanHttp: Boolean = true): String? {
        if (raw.isNullOrBlank()) return null
        return try {
            val uri = Uri.parse(raw.trim())
            val scheme = uri.scheme?.lowercase() ?: return null
            if (!uri.userInfo.isNullOrEmpty()) return null
            val host = uri.host?.lowercase()?.takeIf { it.isNotEmpty() } ?: return null
            val port = uri.port
            when (scheme) {
                "https" -> if (port != -1 && port != 443) "https://$host:$port" else "https://$host"
                "http" -> {
                    if (!allowPrivateLanHttp || !isPrivateOrLanHost(host)) return null
                    if (port != -1 && port != 80) "http://$host:$port" else "http://$host"
                }
                else -> null
            }
        } catch (_: Exception) {
            null
        }
    }

    private fun normalizeHttpsOrigin(raw: String?): String? {
        return normalizeAllowedOrigin(raw, allowPrivateLanHttp = false)
    }

    private fun isGoogleAuthHost(host: String): Boolean {
        return host == "accounts.google.com" || host.endsWith(".accounts.google.com")
    }

    private fun isAuthorizedLauncherOrigin(url: String?): Boolean {
        val origin = normalizeHttpsOrigin(url) ?: return false
        return origin == launcherOrigin()
    }

    private fun isAuthorizedBridgeOrigin(url: String?): Boolean {
        val origin = normalizeAllowedOrigin(url, allowPrivateLanHttp = true) ?: return false
        val uri = Uri.parse(origin)
        val scheme = uri.scheme?.lowercase() ?: return false
        val host = uri.host?.lowercase() ?: return false
        if (isGoogleAuthHost(host)) return false
        if (scheme == "https") {
            if (origin == launcherOrigin() || origin == OFFICIAL_HTTPS_ORIGIN) return true
            if (host.endsWith(".hnmo.au")) return true
        }
        return savedHttpsOrigins.contains(origin)
    }

    private fun isAllowedNavigationUrl(uri: Uri): Boolean {
        val scheme = uri.scheme?.lowercase() ?: return false
        if (!uri.userInfo.isNullOrEmpty()) return false
        val host = uri.host?.lowercase()?.takeIf { it.isNotEmpty() } ?: return false
        if (scheme == "https") {
            if (isGoogleAuthHost(host)) return true
            return isAuthorizedBridgeOrigin(uri.toString())
        }
        if (scheme == "http") {
            return isPrivateOrLanHost(host) && isAuthorizedBridgeOrigin(uri.toString())
        }
        return false
    }

    private fun isHttpsExternalUri(uri: Uri?): Boolean {
        if (uri == null) return false
        if (!uri.scheme.equals("https", ignoreCase = true)) return false
        if (!uri.userInfo.isNullOrEmpty()) return false
        return !uri.host.isNullOrBlank()
    }

    private fun loadSavedHttpsOrigins() {
        val prefs = getSharedPreferences(PREFS_NAME, Context.MODE_PRIVATE)
        val stored = prefs.getStringSet(PREFS_ALLOWED_ORIGINS_KEY, emptySet()) ?: emptySet()
        val normalized = mutableSetOf(launcherOrigin(), OFFICIAL_HTTPS_ORIGIN)
        for (entry in stored) {
            val origin = normalizeAllowedOrigin(entry, allowPrivateLanHttp = true) ?: continue
            val host = Uri.parse(origin).host?.lowercase() ?: continue
            if (!isGoogleAuthHost(host)) {
                normalized.add(origin)
            }
        }
        savedHttpsOrigins.clear()
        savedHttpsOrigins.addAll(normalized)
    }

    private fun persistSavedHttpsOrigins(rawJson: String) {
        try {
            val array = JSONArray(rawJson)
            val next = mutableSetOf(launcherOrigin(), OFFICIAL_HTTPS_ORIGIN)
            for (i in 0 until array.length()) {
                val origin = normalizeAllowedOrigin(array.optString(i), allowPrivateLanHttp = true) ?: continue
                val host = Uri.parse(origin).host?.lowercase() ?: continue
                if (!isGoogleAuthHost(host)) {
                    next.add(origin)
                }
            }
            savedHttpsOrigins.clear()
            savedHttpsOrigins.addAll(next)
            getSharedPreferences(PREFS_NAME, Context.MODE_PRIVATE)
                .edit()
                .putStringSet(PREFS_ALLOWED_ORIGINS_KEY, next.toSet())
                .apply()
        } catch (_: Exception) {
            // Ignore malformed host sync payloads.
        }
    }

    private fun buildAllowedOriginRules(): Set<String> {
        val rules = mutableSetOf(launcherOrigin(), OFFICIAL_HTTPS_ORIGIN, "https://*.hnmo.au")
        synchronized(savedHttpsOrigins) {
            for (origin in savedHttpsOrigins) {
                val normalized = normalizeAllowedOrigin(origin, allowPrivateLanHttp = true) ?: continue
                val host = Uri.parse(normalized).host?.lowercase() ?: continue
                if (!isGoogleAuthHost(host)) {
                    rules.add(normalized)
                }
            }
        }
        return rules
    }

    private fun installWebMessageListener(webView: WebView) {
        if (!WebViewFeature.isFeatureSupported(WebViewFeature.WEB_MESSAGE_LISTENER)) {
            return
        }
        try {
            WebViewCompat.removeWebMessageListener(webView, WEB_MESSAGE_CHANNEL)
        } catch (_: Exception) {
            // Ignore when no listener is registered yet.
        }
        val allowedOriginRules = buildAllowedOriginRules()
        WebViewCompat.addWebMessageListener(
            webView,
            WEB_MESSAGE_CHANNEL,
            allowedOriginRules,
        ) { _, message: WebMessageCompat, sourceOrigin: Uri, isMainFrame: Boolean, replyProxy: JavaScriptReplyProxy ->
            // Chromium verifies sourceOrigin and isMainFrame natively per frame: reject ALL iframes (third-party or nested).
            if (!isMainFrame) return@addWebMessageListener
            val originStr = sourceOrigin.toString()
            if (!isAuthorizedBridgeOrigin(originStr)) return@addWebMessageListener
            handleWebBridgeMessage(webView, message.data, originStr, replyProxy)
        }
    }

    private fun triggerHaptic(kind: String) {
        val (ms, amp) = when (kind) {
            "death", "error" -> 32L to 220
            "crit" -> 24L to 200
            "potion" -> 18L to 150
            "skill", "hit" -> 14L to 120
            else -> 8L to 75
        }
        val vibrator = if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.S) {
            getSystemService(VibratorManager::class.java)?.defaultVibrator
        } else {
            @Suppress("DEPRECATION")
            getSystemService(VIBRATOR_SERVICE) as? Vibrator
        } ?: return

        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O) {
            vibrator.vibrate(VibrationEffect.createOneShot(ms, amp))
        } else {
            @Suppress("DEPRECATION")
            vibrator.vibrate(ms)
        }
    }

    private fun handleWebBridgeMessage(
        webView: WebView,
        rawPayload: String?,
        originStr: String,
        replyProxy: JavaScriptReplyProxy,
    ) {
        val json = try {
            JSONObject(rawPayload ?: return)
        } catch (_: Exception) {
            return
        }
        when (json.optString("action")) {
            "syncSavedHosts" -> {
                if (!isAuthorizedLauncherOrigin(originStr)) return
                persistSavedHttpsOrigins(json.optString("originsJson", "[]"))
                runOnUiThread {
                    if (isAuthorizedLauncherOrigin(webView.url)) {
                        installWebMessageListener(webView)
                    }
                }
            }
            "getSafeAreaInsets" -> {
                latestReplyProxy = replyProxy
                try {
                    replyProxy.postMessage(safeAreaJson())
                } catch (_: Exception) {
                    // Fallback to evaluateJavascript push on resume/page finish.
                }
            }
            "haptic" -> {
                triggerHaptic(json.optString("kind", "click"))
            }
            "openExternalBrowser" -> {
                val parsed = try {
                    Uri.parse(json.optString("url").trim())
                } catch (_: Exception) {
                    null
                }
                if (!isHttpsExternalUri(parsed) || parsed == null) return
                runOnUiThread {
                    if (isAuthorizedBridgeOrigin(webView.url)) {
                        openInCustomTab(parsed)
                    }
                }
            }
            "setKeepAwake" -> {
                val enabled = json.optBoolean("enabled", true)
                runOnUiThread {
                    if (!isAuthorizedBridgeOrigin(webView.url)) return@runOnUiThread
                    if (enabled) window.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
                    else window.clearFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
                }
            }
            "setOrientationMode" -> {
                val mode = json.optString("mode")
                runOnUiThread {
                    if (!isAuthorizedBridgeOrigin(webView.url)) return@runOnUiThread
                    requestedOrientation = if (mode == "tablet-free" && isTablet()) {
                        ActivityInfo.SCREEN_ORIENTATION_UNSPECIFIED
                    } else if (!isTablet()) {
                        ActivityInfo.SCREEN_ORIENTATION_SENSOR_LANDSCAPE
                    } else {
                        ActivityInfo.SCREEN_ORIENTATION_UNSPECIFIED
                    }
                }
            }
            "hideKeyboard" -> {
                runOnUiThread {
                    if (!isAuthorizedBridgeOrigin(webView.url)) return@runOnUiThread
                    val imm = getSystemService(INPUT_METHOD_SERVICE) as? InputMethodManager
                    val token = window.currentFocus?.windowToken ?: webView.windowToken
                    if (token != null) {
                        imm?.hideSoftInputFromWindow(token, 0)
                    }
                    applyStickyImmersiveBars()
                }
            }
            "goToLauncher" -> {
                runOnUiThread {
                    if (!isAuthorizedBridgeOrigin(webView.url)) return@runOnUiThread
                    webView.loadUrl("${launcherOrigin()}/launcher.html")
                }
            }
            "exitApp" -> {
                runOnUiThread {
                    if (isAuthorizedBridgeOrigin(webView.url)) {
                        finishAffinity()
                    }
                }
            }
        }
    }

    private fun isTablet(config: Configuration = resources.configuration): Boolean {
        return config.smallestScreenWidthDp >= 600
    }

    /**
     * Orientation policy:
     * - Phones (smallestScreenWidthDp < 600): Landscape-only (sensorLandscape).
     * - Tablets (smallestScreenWidthDp >= 600): Allow both landscape & portrait.
     */
    private fun enforceOrientationPolicy(config: Configuration = resources.configuration) {
        val targetOrientation = if (isTablet(config)) {
            ActivityInfo.SCREEN_ORIENTATION_UNSPECIFIED
        } else {
            ActivityInfo.SCREEN_ORIENTATION_SENSOR_LANDSCAPE
        }
        if (requestedOrientation != targetOrientation) {
            requestedOrientation = targetOrientation
        }
    }

    private fun configureImmersiveWindow() {
        WindowCompat.setDecorFitsSystemWindows(window, false)
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.P) {
            window.attributes.layoutInDisplayCutoutMode =
                WindowManager.LayoutParams.LAYOUT_IN_DISPLAY_CUTOUT_MODE_SHORT_EDGES
        }
        window.statusBarColor = Color.TRANSPARENT
        window.navigationBarColor = Color.TRANSPARENT
        applyStickyImmersiveBars()
    }

    private fun applyStickyImmersiveBars() {
        val controller = WindowInsetsControllerCompat(window, window.decorView)
        controller.systemBarsBehavior =
            WindowInsetsControllerCompat.BEHAVIOR_SHOW_TRANSIENT_BARS_BY_SWIPE
        controller.hide(WindowInsetsCompat.Type.systemBars())
    }

    private fun observeWindowInsets() {
        val decor = window.decorView
        ViewCompat.setOnApplyWindowInsetsListener(decor) { _, insets ->
            val mask = WindowInsetsCompat.Type.systemBars() or WindowInsetsCompat.Type.displayCutout()
            val bars = insets.getInsetsIgnoringVisibility(mask)
            val density = resources.displayMetrics.density.coerceAtLeast(1f)
            cachedInsetTop = ceil(bars.top / density).toInt()
            cachedInsetRight = ceil(bars.right / density).toInt()
            cachedInsetBottom = ceil(bars.bottom / density).toInt()
            cachedInsetLeft = ceil(bars.left / density).toInt()
            pushSafeAreaInsetsToWeb()
            insets
        }
        ViewCompat.requestApplyInsets(decor)
    }

    private fun pushSafeAreaInsetsToWeb() {
        val webView = bridge?.webView ?: return
        val json = safeAreaJson()
        val script = """
            (function(){
              var root = document.documentElement;
              if (!root) return;
              root.style.setProperty('--hnmo-safe-top', '${cachedInsetTop}px');
              root.style.setProperty('--hnmo-safe-right', '${cachedInsetRight}px');
              root.style.setProperty('--hnmo-safe-bottom', '${cachedInsetBottom}px');
              root.style.setProperty('--hnmo-safe-left', '${cachedInsetLeft}px');
              window.dispatchEvent(new CustomEvent('hnmo-safe-area-changed', { detail: $json }));
            })();
        """.trimIndent()
        webView.post {
            if (isAuthorizedBridgeOrigin(webView.url)) {
                webView.evaluateJavascript(script, null)
            }
        }
    }

    private fun safeAreaJson(): String {
        return JSONObject().apply {
            put("top", cachedInsetTop)
            put("right", cachedInsetRight)
            put("bottom", cachedInsetBottom)
            put("left", cachedInsetLeft)
        }.toString()
    }

    private fun registerWebViewBridge() {
        val webView = bridge?.webView ?: return
        webView.settings.apply {
            mediaPlaybackRequiresUserGesture = false
            domStorageEnabled = true
            databaseEnabled = true
            builtInZoomControls = false
            displayZoomControls = false
        }
        installWebMessageListener(webView)

        val capBridge = bridge ?: return
        webView.webViewClient = object : BridgeWebViewClient(capBridge) {
            override fun shouldInterceptRequest(view: WebView?, request: WebResourceRequest?): WebResourceResponse? {
                val uri = request?.url ?: return super.shouldInterceptRequest(view, request)
                val scheme = uri.scheme?.lowercase() ?: ""
                if (scheme == "http") {
                    val host = uri.host?.lowercase() ?: ""
                    // Dual-gate cleartext protection: network_security_config enables base-config cleartext so private
                    // RFC1918/Tailscale IPs can load, so subresource/redirect http:// fetches to ANY public host must be blocked here.
                    if (host.isEmpty() || !uri.userInfo.isNullOrEmpty() || !isPrivateOrLanHost(host)) {
                        return WebResourceResponse(
                            "text/plain",
                            "utf-8",
                            403,
                            "Forbidden",
                            emptyMap(),
                            ByteArrayInputStream(ByteArray(0)),
                        )
                    }
                }
                return super.shouldInterceptRequest(view, request)
            }

            override fun shouldOverrideUrlLoading(view: WebView?, request: WebResourceRequest?): Boolean {
                val uri = request?.url ?: return true
                val scheme = uri.scheme?.lowercase() ?: ""
                val isMainFrame = request.isForMainFrame

                if (scheme == "hnmo") {
                    if (isMainFrame) {
                        dispatchDeepLinkToWeb(uri.toString())
                    }
                    return true
                }

                // Payment & social links route to Custom Tabs strictly over https://
                if (isHttpsExternalUri(uri)) {
                    val httpsHost = uri.host?.lowercase() ?: return true
                    if (isExternalPaymentOrSocialHost(httpsHost)) {
                        if (isMainFrame) {
                            openInCustomTab(uri)
                        }
                        return true
                    }
                }

                // Permit verified HTTPS hosts and saved RFC1918/CGNAT/.local LAN http:// hosts inside WebView;
                // public http:// and non-http(s) schemes (javascript:, file:, intent:, tel:, data:) stay blocked.
                if (isAllowedNavigationUrl(uri)) {
                    val allowedHost = uri.host?.lowercase() ?: return true
                    if (isAuthorizedLauncherOrigin(uri.toString()) || (scheme == "https" && (allowedHost == "play.hnmo.au" || allowedHost.endsWith(".hnmo.au")))) {
                        return super.shouldOverrideUrlLoading(view, request)
                    }
                    // Saved verified community host (HTTPS or LAN HTTP) or Google OAuth: keep inside WebView without exposing CapacitorHttp.
                    return false
                }

                if (isMainFrame && request.hasGesture() && isHttpsExternalUri(uri)) {
                    openInCustomTab(uri)
                }
                return true
            }

            override fun onPageFinished(view: WebView?, url: String?) {
                super.onPageFinished(view, url)
                if (isAuthorizedBridgeOrigin(url)) {
                    injectUnifiedNativeWrapper(view, isAuthorizedLauncherOrigin(url))
                    pushSafeAreaInsetsToWeb()
                } else {
                    latestReplyProxy = null
                }
                if (isAuthorizedLauncherOrigin(url)) {
                    val pending = pendingDeepLinkUrl
                    if (pending != null) {
                        pendingDeepLinkUrl = null
                        dispatchDeepLinkToWeb(pending)
                    }
                }
            }
        }
    }

    private fun injectUnifiedNativeWrapper(view: WebView?, isLauncher: Boolean) {
        if (view == null) return
        val tabletFlag = isTablet()
        val storeFlag = storeMode
        val safeJson = safeAreaJson()
        val launcherHook = if (isLauncher) {
            "syncSavedHosts: function(j){ post({ action: 'syncSavedHosts', originsJson: String(j) }); },"
        } else {
            ""
        }
        val shim = """
            (function(){
              var channel = window.hnmoNativeChannel;
              if (!channel || window.self !== window.top) return;
              var post = function(payload){
                try { channel.postMessage(JSON.stringify(payload)); } catch(e){}
              };
              window.__hnmoSafeArea = window.__hnmoSafeArea || $safeJson;
              var prevOnMessage = channel.onmessage;
              channel.onmessage = function(ev){
                try {
                  var parsed = JSON.parse(String((ev && ev.data) || ''));
                  if (parsed && typeof parsed === 'object' && typeof parsed.top === 'number') {
                    window.__hnmoSafeArea = parsed;
                    if (window.HNMOMobileBridge) {
                      window.HNMOMobileBridge.applySafeAreaCssVars(parsed);
                    }
                  }
                } catch(e){}
                if (typeof prevOnMessage === 'function') {
                  try { prevOnMessage(ev); } catch(e){}
                }
              };
              post({ action: 'getSafeAreaInsets' });
              window.HNMONative = Object.assign(window.HNMONative || {}, {
                platform: 'android',
                isTablet: $tabletFlag,
                storeMode: $storeFlag,
                $launcherHook
                haptic: function(kind){ post({ action: 'haptic', kind: String(kind || 'click') }); },
                openExternalBrowser: function(u){ post({ action: 'openExternalBrowser', url: String(u) }); },
                setKeepAwake: function(v){ post({ action: 'setKeepAwake', enabled: Boolean(v) }); },
                setOrientationMode: function(m){ post({ action: 'setOrientationMode', mode: String(m) }); },
                hideKeyboard: function(){ post({ action: 'hideKeyboard' }); },
                goToLauncher: function(){ post({ action: 'goToLauncher' }); },
                exitApp: function(){ post({ action: 'exitApp' }); },
                getSafeAreaInsets: function(){ return window.__hnmoSafeArea || {top:0,right:0,bottom:0,left:0}; }
              });
              if (document.documentElement) {
                document.documentElement.classList.toggle('hnmo-store-mode', $storeFlag);
              }
              if (!window.__hnmoOpenWrapped && typeof window.open === 'function') {
                var origOpen = window.open;
                window.__hnmoOpenWrapped = true;
                window.open = function(u, target, features) {
                  try {
                    var raw = u ? String(u) : '';
                    if (raw) {
                      var parsed = new URL(raw, window.location.href);
                      var host = parsed.hostname.toLowerCase();
                      var ext = ['checkout.stripe.com','pay.payos.vn','discord.gg','discord.com','facebook.com','m.facebook.com','zalo.me','youtube.com','youtu.be'];
                      if (parsed.protocol === 'https:' && parsed.origin !== window.location.origin && ext.some(function(d){ return host === d || host.endsWith('.' + d); })) {
                        post({ action: 'openExternalBrowser', url: parsed.href });
                        return null;
                      }
                    }
                  } catch(e){}
                  return origOpen.apply(window, arguments);
                };
              }
              if (!window.__hnmoHandleBackButton) {
                window.__hnmoHandleBackButton = function() {
                  var sheet = document.getElementById('mobileHudSheet');
                  if (sheet && !sheet.hidden) { sheet.hidden = true; return true; }
                  var more = document.getElementById('touchMore');
                  if (more && more.classList.contains('open')) { more.classList.remove('open'); return true; }
                  var stage = document.getElementById('stage');
                  if (stage && getComputedStyle(stage).display !== 'none') {
                    document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', code: 'Escape', keyCode: 27, which: 27, bubbles: true, cancelable: true }));
                    return true;
                  }
                  return false;
                };
              }
              if (window.HNMOMobileBridge) {
                window.HNMOMobileBridge.applySafeAreaCssVars();
              }
            })();
        """.trimIndent()
        view.evaluateJavascript(shim, null)
    }

    private fun registerBackButtonHandler() {
        onBackPressedDispatcher.addCallback(this, object : OnBackPressedCallback(true) {
            override fun handleOnBackPressed() {
                val webView = bridge?.webView
                if (webView == null) {
                    isEnabled = false
                    onBackPressedDispatcher.onBackPressed()
                    return
                }
                webView.evaluateJavascript(
                    "(function(){ return window.__hnmoHandleBackButton ? Boolean(window.__hnmoHandleBackButton()) : false; })();",
                ) { result ->
                    if (result != "true") {
                        runOnUiThread {
                            if (webView.canGoBack()) {
                                webView.goBack()
                            } else {
                                moveTaskToBack(true)
                            }
                        }
                    }
                }
            }
        })
    }

    private fun isValidIncomingDeepLink(rawUrl: String): Boolean {
        return try {
            val uri = Uri.parse(rawUrl.trim())
            val scheme = uri.scheme?.lowercase() ?: return false
            if (scheme == "hnmo") {
                val action = (uri.host ?: uri.path?.trimStart('/'))?.lowercase()
                return action == "join"
            }
            scheme == "https" && !uri.host.isNullOrBlank() && uri.userInfo.isNullOrEmpty()
        } catch (_: Exception) {
            false
        }
    }

    private fun resolveTargetOriginFromDeepLink(rawUrl: String): String? {
        return try {
            val uri = Uri.parse(rawUrl.trim())
            val scheme = uri.scheme?.lowercase() ?: return null
            if (scheme == "hnmo") {
                normalizeAllowedOrigin(uri.getQueryParameter("url"), allowPrivateLanHttp = true)
            } else {
                normalizeAllowedOrigin(uri.getQueryParameter("url"), allowPrivateLanHttp = true)
                    ?: normalizeAllowedOrigin(rawUrl, allowPrivateLanHttp = true)
            }
        } catch (_: Exception) {
            null
        }
    }

    private fun dispatchDeepLinkToWeb(rawUrl: String) {
        if (!isValidIncomingDeepLink(rawUrl)) return
        val webView = bridge?.webView ?: run {
            pendingDeepLinkUrl = rawUrl
            return
        }
        webView.post {
            val currentUrl = webView.url
            val targetOrigin = resolveTargetOriginFromDeepLink(rawUrl)
            val currentOrigin = normalizeAllowedOrigin(currentUrl, allowPrivateLanHttp = true)
            val onLauncher = isAuthorizedLauncherOrigin(currentUrl)
            val sameSavedOrigin = currentOrigin != null && targetOrigin == currentOrigin && isAuthorizedBridgeOrigin(currentUrl)

            if (!onLauncher && !sameSavedOrigin) {
                pendingDeepLinkUrl = rawUrl
                webView.loadUrl("${launcherOrigin()}/launcher.html")
                return@post
            }

            val quoted = JSONObject.quote(rawUrl)
            val script = """
                (function(){
                  var url = $quoted;
                  try { localStorage.setItem('hnmo.pendingRawUrl', url); } catch(e){}
                  if (window.__hnmoOnDeepLink) { window.__hnmoOnDeepLink(url); }
                  else { window.dispatchEvent(new CustomEvent('hnmo-deep-link', { detail: { url: url } })); }
                })();
            """.trimIndent()
            webView.evaluateJavascript(script, null)
        }
    }

    private fun isExternalPaymentOrSocialHost(host: String): Boolean {
        // Note: keep accounts.google.com in WebView until external PKCE + hnmo:// ticket exchange lands.
        val externalHosts = listOf(
            "checkout.stripe.com",
            "discord.gg",
            "discord.com",
            "facebook.com",
            "m.facebook.com",
            "zalo.me",
            "youtube.com",
            "youtu.be",
            "pay.payos.vn",
        )
        return externalHosts.any { host == it || host.endsWith(".$it") }
    }

    private fun openInCustomTab(uri: Uri) {
        if (!isHttpsExternalUri(uri)) return
        try {
            val colors = CustomTabColorSchemeParams.Builder()
                .setToolbarColor(Color.parseColor("#0e131d"))
                .build()
            val tabs = CustomTabsIntent.Builder()
                .setDefaultColorSchemeParams(colors)
                .setShowTitle(true)
                .build()
            tabs.launchUrl(this, uri)
        } catch (_: Exception) {
            val fallback = Intent(Intent.ACTION_VIEW, uri).apply {
                addCategory(Intent.CATEGORY_BROWSABLE)
            }
            startActivity(fallback)
        }
    }
}
