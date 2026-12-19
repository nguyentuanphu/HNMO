package au.hnmo.mobile

import android.content.Context
import android.content.Intent
import android.content.pm.ActivityInfo
import android.content.pm.PackageManager
import android.content.res.Configuration
import android.graphics.Bitmap
import android.graphics.Color
import android.net.Uri
import android.os.Build
import android.os.Bundle
import android.os.Looper
import android.os.VibrationEffect
import android.os.Vibrator
import android.os.VibratorManager
import android.view.HapticFeedbackConstants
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
import androidx.webkit.ServiceWorkerClientCompat
import androidx.webkit.ServiceWorkerControllerCompat
import androidx.webkit.WebMessageCompat
import androidx.webkit.WebViewCompat
import androidx.webkit.WebViewFeature
import com.getcapacitor.BridgeActivity
import com.getcapacitor.BridgeWebViewClient
import java.io.ByteArrayInputStream
import java.util.concurrent.CountDownLatch
import java.util.concurrent.TimeUnit
import kotlin.math.ceil
import org.json.JSONArray
import org.json.JSONObject

class MainActivity : BridgeActivity() {

    private var cachedInsetTop = 0
    private var cachedInsetRight = 0
    private var cachedInsetBottom = 0
    private var cachedInsetLeft = 0
    private val storeMode: Boolean by lazy { resolveStoreMode() }
    private val savedOriginsLock = Any()
    @Volatile
    private var savedHttpsOrigins: Set<String> = emptySet()
    @Volatile
    private var pendingDeepLinkUrl: String? = null
    @Volatile
    private var latestReplyProxy: JavaScriptReplyProxy? = null
    @Volatile
    private var documentStartCleartextGuardInstalled = false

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
        return LanOriginPolicy.isPrivateOrLanHost(rawHost)
    }

    private fun interceptDisallowedCleartextRequest(request: WebResourceRequest?): WebResourceResponse? {
        val uri = request?.url ?: return null
        val scheme = uri.scheme?.lowercase() ?: ""
        if (scheme == "http") {
            if (!LanOriginPolicy.isAllowedCleartextNetworkUrl(scheme, uri.userInfo, uri.host)) {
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
        return null
    }

    private fun installServiceWorkerCleartextGuard() {
        if (!WebViewFeature.isFeatureSupported(WebViewFeature.SERVICE_WORKER_BASIC_USAGE) ||
            !WebViewFeature.isFeatureSupported(WebViewFeature.SERVICE_WORKER_SHOULD_INTERCEPT_REQUEST)) {
            return
        }
        val controller = ServiceWorkerControllerCompat.getInstance()
        controller.setServiceWorkerClient(object : ServiceWorkerClientCompat() {
            override fun shouldInterceptRequest(request: WebResourceRequest): WebResourceResponse? {
                return interceptDisallowedCleartextRequest(request)
            }
        })
    }

    private fun installDocumentStartCleartextGuard(webView: WebView) {
        if (WebViewFeature.isFeatureSupported(WebViewFeature.DOCUMENT_START_JAVASCRIPT)) {
            WebViewCompat.addDocumentStartJavaScript(
                webView,
                cleartextNetworkGuardScript(),
                setOf("*"),
            )
            documentStartCleartextGuardInstalled = true
        } else {
            documentStartCleartextGuardInstalled = false
        }
    }

    private fun cleartextNetworkGuardScript(): String {
        return """
            (function(){
              if (window.__hnmoCleartextGuardInstalled) return;
              window.__hnmoCleartextGuardInstalled = true;
              var strictOctet = /^(0|[1-9][0-9]{0,2})$/;
              var isPrivateHost = function(h) {
                var c = String(h || '').trim().replace(/^\[|\]$/g, '').replace(/\.+$/, '').toLowerCase();
                if (!c) return false;
                if (c.slice(-6) === '.local') {
                  var prefix = c.slice(0, -6);
                  return Boolean(prefix) && c !== 'app.hnmo.local' && prefix.slice(-1) !== '.';
                }
                if (c === 'localhost' || c.slice(-10) === '.localhost' || c === '::1' || c === '0:0:0:0:0:0:0:1') return true;
                var parts = c.split('.');
                if (parts.length !== 4) return false;
                for (var i = 0; i < 4; i++) {
                  if (!strictOctet.test(parts[i])) return false;
                  var n = Number(parts[i]);
                  if (n < 0 || n > 255) return false;
                }
                var a = Number(parts[0]), b = Number(parts[1]);
                if (a === 10 || a === 127) return true;
                if (a === 172 && b >= 16 && b <= 31) return true;
                if (a === 192 && b === 168) return true;
                if (a === 100 && b >= 64 && b <= 127) return true;
                return false;
              };
              var isAllowedUrl = function(raw) {
                var trimmed = String(raw || '').trim();
                var m = /^[a-zA-Z][a-zA-Z0-9+.-]*:\/\/([^\/?#]+)/.exec(trimmed);
                if (m) {
                  var auth = m[1];
                  if (auth.indexOf('@') !== -1) return false;
                  if (auth.charAt(0) !== '[') {
                    var rh = auth.replace(/:\d+$/, '');
                    var segs = rh.split('.');
                    if (segs.every(function(s){ return /^[+-]?(?:0[xX][0-9a-fA-F]+|[0-9]+)$/.test(s); })) {
                      if (segs.length !== 4 || !segs.every(function(s){ return strictOctet.test(s) && Number(s) <= 255; })) return false;
                    }
                  }
                }
                try {
                  var u = new URL(trimmed, window.location.href);
                  if (u.protocol === 'https:' || u.protocol === 'wss:' || u.protocol === 'data:' || u.protocol === 'blob:') return true;
                  if (u.protocol === 'http:' || u.protocol === 'ws:') {
                    return !u.username && !u.password && isPrivateHost(u.hostname);
                  }
                  return false;
                } catch(e) { return false; }
              };
              var wrapGuardedCtor = function(propName, blockedMsg, constants) {
                var RawCtor = window[propName];
                if (typeof RawCtor !== 'function') return;
                var rawProto = RawCtor.prototype;
                var GuardedCtor = function(url, opts) {
                  if (!isAllowedUrl(url)) {
                    throw new DOMException(blockedMsg, 'SecurityError');
                  }
                  var instance = arguments.length > 1 ? new RawCtor(url, opts) : new RawCtor(url);
                  try {
                    if (Object.setPrototypeOf && instance && typeof instance === 'object') {
                      Object.setPrototypeOf(instance, GuardedCtor.prototype);
                    }
                  } catch(e){}
                  return instance;
                };
                GuardedCtor.prototype = Object.create(rawProto);
                Object.defineProperty(GuardedCtor.prototype, 'constructor', {
                  value: GuardedCtor,
                  writable: true,
                  configurable: true
                });
                try {
                  Object.defineProperty(rawProto, 'constructor', {
                    value: GuardedCtor,
                    writable: true,
                    configurable: true
                  });
                } catch(e){}
                constants.forEach(function(k){
                  if (k in RawCtor) Object.defineProperty(GuardedCtor, k, { value: RawCtor[k] });
                });
                window[propName] = GuardedCtor;
              };
              wrapGuardedCtor('WebSocket', 'Blocked insecure public ws:// WebSocket in HNMO mobile shell.', ['CONNECTING','OPEN','CLOSING','CLOSED']);
              wrapGuardedCtor('EventSource', 'Blocked insecure public http:// EventSource in HNMO mobile shell.', ['CONNECTING','OPEN','CLOSED']);
              if (window.XMLHttpRequest && window.XMLHttpRequest.prototype && window.XMLHttpRequest.prototype.open) {
                var origXhrOpen = window.XMLHttpRequest.prototype.open;
                window.XMLHttpRequest.prototype.open = function(method, url) {
                  if (!isAllowedUrl(url)) {
                    throw new DOMException('Blocked insecure public http:// XMLHttpRequest in HNMO mobile shell.', 'SecurityError');
                  }
                  return origXhrOpen.apply(this, arguments);
                };
              }
              if (typeof window.fetch === 'function') {
                var origFetch = window.fetch.bind(window);
                window.fetch = function(input, init) {
                  var targetUrl = typeof input === 'string' ? input : (input && typeof input === 'object' && 'url' in input ? input.url : String(input));
                  if (!isAllowedUrl(targetUrl)) {
                    return Promise.reject(new DOMException('Blocked insecure public http:// fetch in HNMO mobile shell.', 'SecurityError'));
                  }
                  return origFetch(input, init);
                };
              }
            })();
        """.trimIndent()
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
        val snapshot = normalized.toSet()
        synchronized(savedOriginsLock) {
            savedHttpsOrigins = snapshot
        }
    }

    private fun persistSavedHttpsOrigins(rawJson: String): Boolean {
        return try {
            val array = JSONArray(rawJson)
            val next = mutableSetOf(launcherOrigin(), OFFICIAL_HTTPS_ORIGIN)
            for (i in 0 until array.length()) {
                val origin = normalizeAllowedOrigin(array.optString(i), allowPrivateLanHttp = true) ?: continue
                val host = Uri.parse(origin).host?.lowercase() ?: continue
                if (!isGoogleAuthHost(host)) {
                    next.add(origin)
                }
            }
            val snapshot = next.toSet()
            synchronized(savedOriginsLock) {
                savedHttpsOrigins = snapshot
            }
            getSharedPreferences(PREFS_NAME, Context.MODE_PRIVATE)
                .edit()
                .putStringSet(PREFS_ALLOWED_ORIGINS_KEY, snapshot)
                .apply()
            true
        } catch (_: Exception) {
            // Ignore malformed host sync payloads.
            false
        }
    }

    private fun buildAllowedOriginRules(): Set<String> {
        val rules = mutableSetOf(launcherOrigin(), OFFICIAL_HTTPS_ORIGIN, "https://*.hnmo.au")
        val snapshot = savedHttpsOrigins
        for (origin in snapshot) {
            val normalized = normalizeAllowedOrigin(origin, allowPrivateLanHttp = true) ?: continue
            val host = Uri.parse(normalized).host?.lowercase() ?: continue
            if (!isGoogleAuthHost(host)) {
                rules.add(normalized)
            }
        }
        return rules
    }

    private fun refreshWebMessageListenerSync(webView: WebView) {
        val applyUpdate = {
            val currentUrl = webView.url
            if (currentUrl == null || isAuthorizedLauncherOrigin(currentUrl) || isAuthorizedBridgeOrigin(currentUrl)) {
                installWebMessageListener(webView)
            }
        }
        if (Looper.myLooper() == Looper.getMainLooper()) {
            applyUpdate()
            return
        }
        val latch = CountDownLatch(1)
        runOnUiThread {
            try {
                applyUpdate()
            } finally {
                latch.countDown()
            }
        }
        try {
            latch.await(500L, TimeUnit.MILLISECONDS)
        } catch (_: InterruptedException) {
            Thread.currentThread().interrupt()
        }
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
        when (kind) {
            "confirm" -> {
                val targetView = bridge?.webView ?: window.decorView
                val feedbackConstant = when {
                    Build.VERSION.SDK_INT >= Build.VERSION_CODES.R -> HapticFeedbackConstants.CONFIRM
                    Build.VERSION.SDK_INT >= Build.VERSION_CODES.M -> HapticFeedbackConstants.CONTEXT_CLICK
                    else -> HapticFeedbackConstants.KEYBOARD_TAP
                }
                runOnUiThread {
                    if (!targetView.performHapticFeedback(feedbackConstant)) {
                        vibrateOneShot(16L, 140)
                    }
                }
            }
            "death", "error" -> vibrateOneShot(32L, 220)
            "crit" -> vibrateOneShot(24L, 200)
            "potion" -> vibrateOneShot(18L, 150)
            "skill", "hit" -> vibrateOneShot(14L, 120)
            else -> vibrateOneShot(8L, 75)
        }
    }

    private fun vibrateOneShot(ms: Long, amp: Int) {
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
                if (!persistSavedHttpsOrigins(json.optString("originsJson", "[]"))) return
                refreshWebMessageListenerSync(webView)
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
        // Leave Capacitor's BridgeWebChromeClient and single-window mode (supportMultipleWindows = false)
        // intact so file/permission/dialog handlers stay functional and no popup WebView inherits bridge access.
        webView.settings.apply {
            mediaPlaybackRequiresUserGesture = false
            domStorageEnabled = true
            databaseEnabled = true
            builtInZoomControls = false
            displayZoomControls = false
        }
        installWebMessageListener(webView)
        installServiceWorkerCleartextGuard()
        installDocumentStartCleartextGuard(webView)

        val capBridge = bridge ?: return
        webView.webViewClient = object : BridgeWebViewClient(capBridge) {
            override fun onPageStarted(view: WebView?, url: String?, favicon: Bitmap?) {
                super.onPageStarted(view, url, favicon)
                if (!documentStartCleartextGuardInstalled) {
                    view?.evaluateJavascript(cleartextNetworkGuardScript(), null)
                }
            }

            override fun shouldInterceptRequest(view: WebView?, request: WebResourceRequest?): WebResourceResponse? {
                interceptDisallowedCleartextRequest(request)?.let { return it }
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
                if (!documentStartCleartextGuardInstalled) {
                    view?.evaluateJavascript(cleartextNetworkGuardScript(), null)
                }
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
        // Keep accounts.google.com in-WebView (without bridge exposure or custom onCreateWindow popups
        // that would risk BridgeWebChromeClient or window.HNMONative/hnmoNativeChannel leaks) until
        // external PKCE + hnmo:// ticket exchange lands.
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
