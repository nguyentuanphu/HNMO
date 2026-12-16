package au.hnmo.mobile

import android.content.Intent
import android.content.pm.ActivityInfo
import android.content.pm.PackageManager
import android.content.res.Configuration
import kotlin.math.ceil
import android.graphics.Color
import android.net.Uri
import android.os.Build
import android.os.Bundle
import android.os.VibrationEffect
import android.os.Vibrator
import android.os.VibratorManager
import android.view.WindowManager
import android.view.inputmethod.InputMethodManager
import android.webkit.JavascriptInterface
import android.webkit.WebResourceRequest
import android.webkit.WebView
import androidx.activity.OnBackPressedCallback
import androidx.browser.customtabs.CustomTabColorSchemeParams
import androidx.browser.customtabs.CustomTabsIntent
import androidx.core.view.ViewCompat
import androidx.core.view.WindowCompat
import androidx.core.view.WindowInsetsCompat
import androidx.core.view.WindowInsetsControllerCompat
import com.getcapacitor.BridgeActivity
import com.getcapacitor.BridgeWebViewClient
import org.json.JSONObject

class MainActivity : BridgeActivity() {

    private var cachedInsetTop = 0
    private var cachedInsetRight = 0
    private var cachedInsetBottom = 0
    private var cachedInsetLeft = 0
    private val storeMode: Boolean by lazy { resolveStoreMode() }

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
        webView.post { webView.evaluateJavascript(script, null) }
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
        webView.addJavascriptInterface(NativeJsBridge(), "HNMONativeAndroid")

        val capBridge = bridge ?: return
        webView.webViewClient = object : BridgeWebViewClient(capBridge) {
            override fun shouldOverrideUrlLoading(view: WebView?, request: WebResourceRequest?): Boolean {
                val uri = request?.url ?: return super.shouldOverrideUrlLoading(view, request)
                val scheme = uri.scheme?.lowercase() ?: ""
                if (scheme == "hnmo") {
                    dispatchDeepLinkToWeb(uri.toString())
                    return true
                }
                val host = uri.host?.lowercase() ?: ""
                if (isExternalPaymentOrSocialHost(host)) {
                    openInCustomTab(uri)
                    return true
                }
                return super.shouldOverrideUrlLoading(view, request)
            }

            override fun onPageFinished(view: WebView?, url: String?) {
                super.onPageFinished(view, url)
                injectUnifiedNativeWrapper(view)
                pushSafeAreaInsetsToWeb()
            }
        }
    }

    private fun injectUnifiedNativeWrapper(view: WebView?) {
        if (view == null) return
        val tabletFlag = isTablet()
        val storeFlag = storeMode
        val shim = """
            (function(){
              var android = window.HNMONativeAndroid;
              if (!android) return;
              window.HNMONative = Object.assign(window.HNMONative || {}, {
                platform: 'android',
                isTablet: $tabletFlag,
                storeMode: $storeFlag,
                haptic: function(kind){ try { android.haptic(String(kind || 'click')); } catch(e){} },
                openExternalBrowser: function(u){ try { android.openExternalBrowser(String(u)); } catch(e){} },
                setKeepAwake: function(v){ try { android.setKeepAwake(Boolean(v)); } catch(e){} },
                setOrientationMode: function(m){ try { android.setOrientationMode(String(m)); } catch(e){} },
                hideKeyboard: function(){ try { android.hideKeyboard(); } catch(e){} },
                goToLauncher: function(){ try { android.goToLauncher(); } catch(e){} },
                exitApp: function(){ try { android.exitApp(); } catch(e){} },
                getSafeAreaInsets: function(){ try { return JSON.parse(android.getSafeAreaInsets()); } catch(e){ return {top:0,right:0,bottom:0,left:0}; } }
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
                      if (parsed.origin !== window.location.origin && ext.some(function(d){ return host === d || host.endsWith('.' + d); })) {
                        android.openExternalBrowser(parsed.href);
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

    private fun dispatchDeepLinkToWeb(rawUrl: String) {
        val webView = bridge?.webView ?: return
        val quoted = JSONObject.quote(rawUrl)
        val script = """
            (function(){
              var url = $quoted;
              try { localStorage.setItem('hnmo.pendingRawUrl', url); } catch(e){}
              if (window.__hnmoOnDeepLink) { window.__hnmoOnDeepLink(url); }
              else { window.dispatchEvent(new CustomEvent('hnmo-deep-link', { detail: { url: url } })); }
            })();
        """.trimIndent()
        webView.post { webView.evaluateJavascript(script, null) }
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
            "pay.payos.vn",
            "youtu.be",
            "youtube.com",
        )
        return externalHosts.any { host == it || host.endsWith(".$it") }
    }

    private fun openInCustomTab(uri: Uri) {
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
            startActivity(Intent(Intent.ACTION_VIEW, uri))
        }
    }

    private inner class NativeJsBridge {
        @JavascriptInterface
        fun haptic(kind: String) {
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

        @JavascriptInterface
        fun openExternalBrowser(url: String) {
            runOnUiThread {
                openInCustomTab(Uri.parse(url))
            }
        }

        @JavascriptInterface
        fun setKeepAwake(enabled: Boolean) {
            runOnUiThread {
                if (enabled) window.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
                else window.clearFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
            }
        }

        @JavascriptInterface
        fun setOrientationMode(mode: String) {
            runOnUiThread {
                requestedOrientation = if (mode == "tablet-free" && isTablet()) {
                    ActivityInfo.SCREEN_ORIENTATION_UNSPECIFIED
                } else if (!isTablet()) {
                    ActivityInfo.SCREEN_ORIENTATION_SENSOR_LANDSCAPE
                } else {
                    ActivityInfo.SCREEN_ORIENTATION_UNSPECIFIED
                }
            }
        }

        @JavascriptInterface
        fun hideKeyboard() {
            runOnUiThread {
                val imm = getSystemService(INPUT_METHOD_SERVICE) as? InputMethodManager
                val token = window.currentFocus?.windowToken ?: bridge?.webView?.windowToken
                if (token != null) {
                    imm?.hideSoftInputFromWindow(token, 0)
                }
                applyStickyImmersiveBars()
            }
        }

        @JavascriptInterface
        fun goToLauncher() {
            runOnUiThread {
                bridge?.webView?.loadUrl(bridge.localUrl + "/launcher.html")
            }
        }

        @JavascriptInterface
        fun exitApp() {
            runOnUiThread { finishAffinity() }
        }

        @JavascriptInterface
        fun getSafeAreaInsets(): String = safeAreaJson()
    }
}
