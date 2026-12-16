import SafariServices
import UIKit
import WebKit
import Capacitor

/// Custom Capacitor root ViewController for HNMO 1.0.8+ iOS shell.
/// Wire `HnmoBridgeViewController` as the Custom Class in `Main.storyboard`.
final class HnmoBridgeViewController: CAPBridgeViewController, WKScriptMessageHandler, WKNavigationDelegate, WKUIDelegate {

    private let scriptHandlerName = "hnmoNative"
    /// Store compliance flag: read from Info.plist `HNMOStoreMode` (defaults true for App Store Guideline 3.1.1).
    private lazy var storeMode: Bool = (Bundle.main.object(forInfoDictionaryKey: "HNMOStoreMode") as? Bool) ?? true
    private var incomingUrlObserver: NSObjectProtocol?
    private weak var originalNavigationDelegate: WKNavigationDelegate?

    // Keep accounts.google.com out of SFSafariViewController until external PKCE + hnmo:// ticket handoff lands.
    private let externalHosts = [
        "checkout.stripe.com",
        "discord.gg",
        "discord.com",
        "facebook.com",
        "m.facebook.com",
        "zalo.me",
        "pay.payos.vn",
        "youtu.be",
        "youtube.com",
    ]

    override var supportedInterfaceOrientations: UIInterfaceOrientationMask {
        if UIDevice.current.userInterfaceIdiom == .phone {
            return .landscape
        }
        return .all
    }

    override var prefersStatusBarHidden: Bool { true }

    override var prefersHomeIndicatorAutoHidden: Bool { true }

    override var preferredScreenEdgesDeferringSystemGestures: UIRectEdge { .all }

    override func viewDidLoad() {
        super.viewDidLoad()
        view.backgroundColor = UIColor(red: 0.04, green: 0.05, blue: 0.08, alpha: 1.0)
        UIApplication.shared.isIdleTimerDisabled = true

        incomingUrlObserver = NotificationCenter.default.addObserver(
            forName: .hnmoIncomingUrl,
            object: nil,
            queue: .main
        ) { [weak self] note in
            guard let url = note.object as? URL else { return }
            self?.forwardDeepLinkToWeb(url.absoluteString)
        }
    }

    deinit {
        if let observer = incomingUrlObserver {
            NotificationCenter.default.removeObserver(observer)
        }
    }

    override func viewSafeAreaInsetsDidChange() {
        super.viewSafeAreaInsetsDidChange()
        pushSafeAreaInsetsToWeb()
    }

    override func webViewConfiguration(for instanceConfiguration: CAPInstanceConfiguration) -> WKWebViewConfiguration {
        let config = super.webViewConfiguration(for: instanceConfiguration)
        config.allowsInlineMediaPlayback = true
        config.mediaTypesRequiringUserActionForPlayback = []

        let ucc = config.userContentController
        ucc.removeScriptMessageHandler(forName: scriptHandlerName)
        ucc.add(self, name: scriptHandlerName)
        ucc.addUserScript(buildUnifiedNativeUserScript())
        return config
    }

    override func capacitorDidLoad() {
        super.capacitorDidLoad()
        webView?.scrollView.contentInsetAdjustmentBehavior = .never
        webView?.scrollView.bounces = false
        webView?.allowsBackForwardNavigationGestures = false
        originalNavigationDelegate = webView?.navigationDelegate
        webView?.navigationDelegate = self
        webView?.uiDelegate = self
        pushSafeAreaInsetsToWeb()
    }

    private func isExternalHost(_ host: String?) -> Bool {
        guard let lower = host?.lowercased(), !lower.isEmpty else { return false }
        return externalHosts.contains { lower == $0 || lower.hasSuffix(".\($0)") }
    }

    func webView(
        _ webView: WKWebView,
        decidePolicyFor navigationAction: WKNavigationAction,
        decisionHandler: @escaping (WKNavigationActionPolicy) -> Void
    ) {
        if let url = navigationAction.request.url {
            if url.scheme?.lowercased() == "hnmo" {
                forwardDeepLinkToWeb(url.absoluteString)
                decisionHandler(.cancel)
                return
            }
            if isExternalHost(url.host) {
                presentExternalSafari(url: url)
                decisionHandler(.cancel)
                return
            }
        }
        if let orig = originalNavigationDelegate,
           orig.responds(to: #selector(WKNavigationDelegate.webView(_:decidePolicyFor:decisionHandler:) as (WKNavigationDelegate) -> ((WKWebView, WKNavigationAction, @escaping (WKNavigationActionPolicy) -> Void) -> Void)?)) {
            orig.webView?(webView, decidePolicyFor: navigationAction, decisionHandler: decisionHandler)
            return
        }
        decisionHandler(.allow)
    }

    func webView(
        _ webView: WKWebView,
        createWebViewWith configuration: WKWebViewConfiguration,
        for navigationAction: WKNavigationAction,
        windowFeatures: WKWindowFeatures
    ) -> WKWebView? {
        if let url = navigationAction.request.url {
            let isGoogle = isExternalHost(url.host) == false && (url.host?.lowercased() == "accounts.google.com" || (url.host?.lowercased().hasSuffix(".accounts.google.com") ?? false))
            if isExternalHost(url.host) || (navigationAction.targetFrame == nil && !isGoogle && url.host != webView.url?.host) {
                presentExternalSafari(url: url)
            }
        }
        return nil
    }

    func userContentController(_ userContentController: WKUserContentController, didReceive message: WKScriptMessage) {
        guard message.name == scriptHandlerName,
              let body = message.body as? [String: Any],
              let action = body["action"] as? String else { return }

        switch action {
        case "haptic":
            let kind = (body["kind"] as? String) ?? "click"
            triggerHaptic(kind: kind)

        case "setKeepAwake":
            let enabled = (body["enabled"] as? Bool) ?? true
            UIApplication.shared.isIdleTimerDisabled = enabled

        case "openExternalBrowser":
            if let raw = body["url"] as? String, let url = URL(string: raw) {
                presentExternalSafari(url: url)
            }

        case "goToLauncher":
            if let local = bridge?.config.localURL,
               let target = URL(string: "\(local)/launcher.html") {
                webView?.load(URLRequest(url: target))
            }

        case "setOrientationMode":
            if #available(iOS 16.0, *) {
                setNeedsUpdateOfSupportedInterfaceOrientations()
            } else {
                UIViewController.attemptRotationToDeviceOrientation()
            }

        case "hideKeyboard":
            view.endEditing(true)

        default:
            break
        }
    }

    private func buildUnifiedNativeUserScript() -> WKUserScript {
        let isTablet = UIDevice.current.userInterfaceIdiom != .phone
        let insets = view.safeAreaInsets
        let js = """
        (function(){
          var post = function(payload){
            try { window.webkit.messageHandlers.\(scriptHandlerName).postMessage(payload); } catch(e){}
          };
          window.__hnmoSafeArea = {
            top: \(Int(ceil(insets.top))),
            right: \(Int(ceil(insets.right))),
            bottom: \(Int(ceil(insets.bottom))),
            left: \(Int(ceil(insets.left)))
          };
          window.HNMONative = Object.assign(window.HNMONative || {}, {
            platform: 'ios',
            isTablet: \(isTablet ? "true" : "false"),
            storeMode: \(storeMode ? "true" : "false"),
            haptic: function(kind){ post({ action: 'haptic', kind: String(kind || 'click') }); },
            openExternalBrowser: function(u){ post({ action: 'openExternalBrowser', url: String(u) }); },
            setKeepAwake: function(v){ post({ action: 'setKeepAwake', enabled: Boolean(v) }); },
            setOrientationMode: function(m){ post({ action: 'setOrientationMode', mode: String(m) }); },
            hideKeyboard: function(){ post({ action: 'hideKeyboard' }); },
            goToLauncher: function(){ post({ action: 'goToLauncher' }); },
            getSafeAreaInsets: function(){ return window.__hnmoSafeArea; }
          });
          if (document.documentElement) {
            document.documentElement.classList.toggle('hnmo-store-mode', \(storeMode ? "true" : "false"));
          }
          if (!window.__hnmoOpenWrapped && typeof window.open === 'function') {
            var origOpen = window.open;
            window.__hnmoOpenWrapped = true;
            window.open = function(u) {
              try {
                var raw = u ? String(u) : '';
                if (raw) {
                  var parsed = new URL(raw, window.location.href);
                  var host = parsed.hostname.toLowerCase();
                  var ext = ['checkout.stripe.com','pay.payos.vn','discord.gg','discord.com','facebook.com','m.facebook.com','zalo.me','youtube.com','youtu.be'];
                  if (parsed.origin !== window.location.origin && ext.some(function(d){ return host === d || host.endsWith('.' + d); })) {
                    post({ action: 'openExternalBrowser', url: parsed.href });
                    return null;
                  }
                }
              } catch(e){}
              return origOpen.apply(window, arguments);
            };
          }
        })();
        """
        return WKUserScript(source: js, injectionTime: .atDocumentStart, forMainFrameOnly: true)
    }

    private func pushSafeAreaInsetsToWeb() {
        guard let webView else { return }
        let insets = view.safeAreaInsets
        let top = Int(ceil(insets.top))
        let right = Int(ceil(insets.right))
        let bottom = Int(ceil(insets.bottom))
        let left = Int(ceil(insets.left))
        let js = """
        (function(){
          var detail = { top: \(top), right: \(right), bottom: \(bottom), left: \(left) };
          window.__hnmoSafeArea = detail;
          var root = document.documentElement;
          if (!root) return;
          root.style.setProperty('--hnmo-safe-top', '\(top)px');
          root.style.setProperty('--hnmo-safe-right', '\(right)px');
          root.style.setProperty('--hnmo-safe-bottom', '\(bottom)px');
          root.style.setProperty('--hnmo-safe-left', '\(left)px');
          window.dispatchEvent(new CustomEvent('hnmo-safe-area-changed', { detail: detail }));
        })();
        """
        webView.evaluateJavaScript(js, completionHandler: nil)
    }

    private func forwardDeepLinkToWeb(_ rawUrl: String) {
        guard let data = try? JSONSerialization.data(withJSONObject: [rawUrl]),
              let arrayJson = String(data: data, encoding: .utf8) else { return }
        let quotedUrl = String(arrayJson.dropFirst().dropLast())
        let js = """
        (function(){
          var url = \(quotedUrl);
          if (window.__hnmoOnDeepLink) { window.__hnmoOnDeepLink(url); }
          else { window.dispatchEvent(new CustomEvent('hnmo-deep-link', { detail: { url: url } })); }
        })();
        """
        webView?.evaluateJavaScript(js, completionHandler: nil)
    }

    private func triggerHaptic(kind: String) {
        switch kind {
        case "death", "error":
            let gen = UINotificationFeedbackGenerator()
            gen.prepare()
            gen.notificationOccurred(.error)
        case "confirm":
            let gen = UINotificationFeedbackGenerator()
            gen.prepare()
            gen.notificationOccurred(.success)
        case "potion":
            let gen = UINotificationFeedbackGenerator()
            gen.prepare()
            gen.notificationOccurred(.warning)
        case "crit":
            let gen = UIImpactFeedbackGenerator(style: .heavy)
            gen.prepare()
            gen.impactOccurred()
        case "skill", "hit":
            let gen = UIImpactFeedbackGenerator(style: .medium)
            gen.prepare()
            gen.impactOccurred()
        default:
            let gen = UIImpactFeedbackGenerator(style: .light)
            gen.prepare()
            gen.impactOccurred()
        }
    }

    private func presentExternalSafari(url: URL) {
        guard url.scheme == "http" || url.scheme == "https" else {
            UIApplication.shared.open(url, options: [:], completionHandler: nil)
            return
        }
        let safari = SFSafariViewController(url: url)
        safari.preferredBarTintColor = UIColor(red: 0.05, green: 0.07, blue: 0.11, alpha: 1.0)
        safari.preferredControlTintColor = UIColor(red: 0.83, green: 0.66, blue: 0.31, alpha: 1.0)
        present(safari, animated: true, completion: nil)
    }
}
