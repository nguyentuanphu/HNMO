import SafariServices
import UIKit
import WebKit
import Capacitor

/// Custom Capacitor root ViewController for HNMO 1.0.8+ iOS shell.
/// Wire `HnmoBridgeViewController` as the Custom Class in `Main.storyboard`.
final class HnmoBridgeViewController: CAPBridgeViewController, WKScriptMessageHandler, WKNavigationDelegate, WKUIDelegate {

    private let scriptHandlerName = "hnmoNative"
    private let savedOriginsDefaultsKey = "hnmo.mobile.allowedHttpsOrigins"
    private let officialHttpsOrigin = "https://play.hnmo.au"
    /// Store compliance flag: read from Info.plist `HNMOStoreMode` (defaults false for TestFlight / APK test builds).
    private lazy var storeMode: Bool = (Bundle.main.object(forInfoDictionaryKey: "HNMOStoreMode") as? Bool) ?? false
    private var incomingUrlObserver: NSObjectProtocol?
    private weak var originalNavigationDelegate: WKNavigationDelegate?
    private weak var originalUiDelegate: WKUIDelegate?
    private var savedHttpsOrigins: Set<String> = []
    private var pendingDeepLinkUrl: String?
    private let unifiedNativeScriptMarker = "/* __HNMO_UNIFIED_NATIVE_BRIDGE__ */"
    private var currentUnifiedNativeScript: WKUserScript?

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
        loadSavedHttpsOrigins()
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

    private func localHostName() -> String {
        if let rawLocal = bridge?.config.localURL,
           let host = URLComponents(string: "\(rawLocal)")?.host?.lowercased(),
           !host.isEmpty {
            return host
        }
        return "app.hnmo.local"
    }

    private func launcherOrigins() -> Set<String> {
        let localHost = localHostName()
        var origins: Set<String> = [
            "capacitor://\(localHost)",
            "https://\(localHost)",
        ]
        if let rawLocal = bridge?.config.localURL,
           let normalized = normalizeOrigin("\(rawLocal)", allowCapacitorScheme: true) {
            origins.insert(normalized)
        }
        return origins
    }

    private func launcherOrigin() -> String {
        if let rawLocal = bridge?.config.localURL,
           let normalized = normalizeOrigin("\(rawLocal)", allowCapacitorScheme: true) {
            return normalized
        }
        return "capacitor://\(localHostName())"
    }

    private func isPrivateOrLanHost(_ rawHost: String) -> Bool {
        let cleaned = rawHost.trimmingCharacters(in: CharacterSet(charactersIn: "[] \t\r\n")).trimmingCharacters(in: CharacterSet(charactersIn: ".")).lowercased()
        guard !cleaned.isEmpty else { return false }
        if cleaned.hasSuffix(".local") {
            let prefix = String(cleaned.dropLast(".local".count))
            return !prefix.isEmpty && cleaned != "app.hnmo.local" && !prefix.hasSuffix(".")
        }
        if cleaned == "localhost" || cleaned.hasSuffix(".localhost") || cleaned == "::1" || cleaned == "0:0:0:0:0:0:0:1" {
            return true
        }
        let parts = cleaned.split(separator: ".", omittingEmptySubsequences: false)
        guard parts.count == 4 else { return false }
        var octets: [Int] = []
        for part in parts {
            let segment = String(part)
            guard segment.range(of: "^(0|[1-9][0-9]{0,2})$", options: .regularExpression) != nil,
                  let val = Int(segment),
                  (0...255).contains(val) else { return false }
            octets.append(val)
        }
        let a = octets[0]
        let b = octets[1]
        if a == 10 { return true } // 10.0.0.0/8
        if a == 172 && (16...31).contains(b) { return true } // 172.16.0.0/12
        if a == 192 && b == 168 { return true } // 192.168.0.0/16
        if a == 100 && (64...127).contains(b) { return true } // 100.64.0.0/10 (Tailscale CGNAT)
        if a == 127 { return true } // 127.0.0.0/8 loopback
        return false
    }

    private func normalizeOrigin(_ raw: String?, allowCapacitorScheme: Bool = false, allowPrivateLanHttp: Bool = false) -> String? {
        guard let trimmed = raw?.trimmingCharacters(in: .whitespacesAndNewlines),
              !trimmed.isEmpty,
              let components = URLComponents(string: trimmed),
              let scheme = components.scheme?.lowercased(),
              components.user == nil,
              components.password == nil,
              let host = components.host?.lowercased(),
              !host.isEmpty else {
            return nil
        }
        if scheme == "capacitor" {
            guard allowCapacitorScheme, host == localHostName() else { return nil }
            return "capacitor://\(host)"
        }
        if scheme == "https" {
            if let port = components.port, port != 443 {
                return "https://\(host):\(port)"
            }
            return "https://\(host)"
        }
        if scheme == "http" {
            guard allowPrivateLanHttp, isPrivateOrLanHost(host) else { return nil }
            if let port = components.port, port != 80 {
                return "http://\(host):\(port)"
            }
            return "http://\(host)"
        }
        return nil
    }

    private func normalizeHttpsOrigin(_ raw: String?) -> String? {
        return normalizeOrigin(raw, allowCapacitorScheme: false, allowPrivateLanHttp: false)
    }

    private func normalizeAllowedServerOrigin(_ raw: String?) -> String? {
        return normalizeOrigin(raw, allowCapacitorScheme: false, allowPrivateLanHttp: true)
    }

    private func isGoogleAuthHost(_ host: String) -> Bool {
        let lower = host.lowercased()
        return lower == "accounts.google.com" || lower.hasSuffix(".accounts.google.com")
    }

    private func isAuthorizedLauncherOrigin(_ raw: String?) -> Bool {
        guard let origin = normalizeOrigin(raw, allowCapacitorScheme: true) else { return false }
        return launcherOrigins().contains(origin)
    }

    private func isAuthorizedBridgeOrigin(_ raw: String?) -> Bool {
        if isAuthorizedLauncherOrigin(raw) { return true }
        guard let origin = normalizeAllowedServerOrigin(raw),
              let components = URLComponents(string: origin),
              let scheme = components.scheme?.lowercased(),
              let host = components.host?.lowercased() else {
            return false
        }
        if isGoogleAuthHost(host) { return false }
        if scheme == "https" {
            if origin == officialHttpsOrigin { return true }
            if host.hasSuffix(".hnmo.au") { return true }
        }
        return savedHttpsOrigins.contains(origin)
    }

    private func originFromSecurityOrigin(_ securityOrigin: WKSecurityOrigin) -> String? {
        let scheme = securityOrigin.protocol.lowercased()
        let host = securityOrigin.host.lowercased()
        guard !host.isEmpty else { return nil }
        if scheme == "capacitor" {
            return host == localHostName() ? "capacitor://\(host)" : nil
        }
        let port = securityOrigin.port
        if scheme == "https" {
            if port > 0 && port != 443 {
                return "https://\(host):\(port)"
            }
            return "https://\(host)"
        }
        if scheme == "http" && isPrivateOrLanHost(host) {
            if port > 0 && port != 80 {
                return "http://\(host):\(port)"
            }
            return "http://\(host)"
        }
        return nil
    }

    private func isAuthorizedOrigin(from securityOrigin: WKSecurityOrigin, url: URL? = nil) -> Bool {
        guard isAuthorizedBridgeOrigin(originFromSecurityOrigin(securityOrigin)) else {
            return false
        }
        if let url {
            return isAuthorizedBridgeOrigin(url.absoluteString)
        }
        return true
    }

    private func isAllowedNavigationUrl(_ url: URL) -> Bool {
        if isAuthorizedLauncherOrigin(url.absoluteString) {
            return true
        }
        guard let scheme = url.scheme?.lowercased(),
              url.user == nil,
              url.password == nil,
              let host = url.host?.lowercased(),
              !host.isEmpty else {
            return false
        }
        if scheme == "https" {
            if isGoogleAuthHost(host) { return true }
            return isAuthorizedBridgeOrigin(url.absoluteString)
        }
        if scheme == "http" {
            return isPrivateOrLanHost(host) && isAuthorizedBridgeOrigin(url.absoluteString)
        }
        return false
    }

    private func loadSavedHttpsOrigins() {
        let stored = UserDefaults.standard.stringArray(forKey: savedOriginsDefaultsKey) ?? []
        var next: Set<String> = [launcherOrigin(), officialHttpsOrigin]
        for item in stored {
            guard let origin = normalizeAllowedServerOrigin(item),
                  let host = URLComponents(string: origin)?.host?.lowercased(),
                  !isGoogleAuthHost(host) else {
                continue
            }
            next.insert(origin)
        }
        savedHttpsOrigins = next
    }

    private func persistSavedHttpsOrigins(_ rawJson: String, userContentController: WKUserContentController) {
        guard let data = rawJson.data(using: .utf8),
              let parsed = try? JSONSerialization.jsonObject(with: data) as? [String] else {
            return
        }
        var next: Set<String> = [launcherOrigin(), officialHttpsOrigin]
        for item in parsed {
            guard let origin = normalizeAllowedServerOrigin(item),
                  let host = URLComponents(string: origin)?.host?.lowercased(),
                  !isGoogleAuthHost(host) else {
                continue
            }
            next.insert(origin)
        }
        savedHttpsOrigins = next
        UserDefaults.standard.set(Array(next), forKey: savedOriginsDefaultsKey)
        refreshUserScripts(on: userContentController)
    }

    private func refreshUserScripts(on ucc: WKUserContentController) {
        // WKUserContentController only exposes removeAllUserScripts(); preserve Capacitor's
        // and any other non-HNMO scripts in original order before re-adding our updated script.
        let preservedScripts = ucc.userScripts.filter { script in
            if let current = currentUnifiedNativeScript, script === current {
                return false
            }
            return !script.source.contains(unifiedNativeScriptMarker)
        }
        let nextScript = buildUnifiedNativeUserScript()
        currentUnifiedNativeScript = nextScript
        ucc.removeAllUserScripts()
        for script in preservedScripts {
            ucc.addUserScript(script)
        }
        ucc.addUserScript(nextScript)
    }

    override func webViewConfiguration(for instanceConfiguration: CAPInstanceConfiguration) -> WKWebViewConfiguration {
        let config = super.webViewConfiguration(for: instanceConfiguration)
        config.allowsInlineMediaPlayback = true
        config.mediaTypesRequiringUserActionForPlayback = []

        loadSavedHttpsOrigins()
        let ucc = config.userContentController
        ucc.removeScriptMessageHandler(forName: scriptHandlerName)
        ucc.add(self, name: scriptHandlerName)
        refreshUserScripts(on: ucc)
        return config
    }

    override func capacitorDidLoad() {
        super.capacitorDidLoad()
        webView?.scrollView.contentInsetAdjustmentBehavior = .never
        webView?.scrollView.bounces = false
        webView?.allowsBackForwardNavigationGestures = false
        originalNavigationDelegate = webView?.navigationDelegate
        originalUiDelegate = webView?.uiDelegate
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
        guard let url = navigationAction.request.url else {
            decisionHandler(.cancel)
            return
        }
        let scheme = url.scheme?.lowercased() ?? ""
        let isMainFrame = navigationAction.targetFrame?.isMainFrame ?? true

        if scheme == "hnmo" {
            if isMainFrame {
                forwardDeepLinkToWeb(url.absoluteString)
            }
            decisionHandler(.cancel)
            return
        }

        // Bundled local launcher runs under capacitor://app.hnmo.local (or https://app.hnmo.local); delegate to Capacitor asset handler.
        if isAuthorizedLauncherOrigin(url.absoluteString) {
            if let orig = originalNavigationDelegate,
               orig.responds(to: #selector(WKNavigationDelegate.webView(_:decidePolicyFor:decisionHandler:) as (WKNavigationDelegate) -> ((WKWebView, WKNavigationAction, @escaping (WKNavigationActionPolicy) -> Void) -> Void)?)) {
                orig.webView?(webView, decidePolicyFor: navigationAction, decisionHandler: decisionHandler)
                return
            }
            decisionHandler(.allow)
            return
        }

        // External payment/social browsing stays HTTPS-only; private/LAN HTTP hosts are permitted only inside game WebView.
        guard (scheme == "https" || (scheme == "http" && isPrivateOrLanHost(url.host ?? ""))),
              url.user == nil,
              url.password == nil,
              let host = url.host?.lowercased(),
              !host.isEmpty else {
            decisionHandler(.cancel)
            return
        }

        if scheme == "https" && isExternalHost(host) {
            if isMainFrame {
                presentExternalSafari(url: url)
            }
            decisionHandler(.cancel)
            return
        }

        if isAllowedNavigationUrl(url) {
            if scheme == "https" && (host == "play.hnmo.au" || host.hasSuffix(".hnmo.au")) {
                if let orig = originalNavigationDelegate,
                   orig.responds(to: #selector(WKNavigationDelegate.webView(_:decidePolicyFor:decisionHandler:) as (WKNavigationDelegate) -> ((WKWebView, WKNavigationAction, @escaping (WKNavigationActionPolicy) -> Void) -> Void)?)) {
                    orig.webView?(webView, decidePolicyFor: navigationAction, decisionHandler: decisionHandler)
                    return
                }
            }
            // Saved verified community host (HTTPS or private/LAN HTTP) or Google OAuth: allow inside WebView without CapacitorHttp exposure.
            decisionHandler(.allow)
            return
        }

        if scheme == "https" && isMainFrame && navigationAction.navigationType == .linkActivated {
            presentExternalSafari(url: url)
        }
        decisionHandler(.cancel)
    }

    func webView(_ webView: WKWebView, didStartProvisionalNavigation navigation: WKNavigation!) {
        originalNavigationDelegate?.webView?(webView, didStartProvisionalNavigation: navigation)
    }

    func webView(_ webView: WKWebView, didCommit navigation: WKNavigation!) {
        originalNavigationDelegate?.webView?(webView, didCommit: navigation)
    }

    func webView(_ webView: WKWebView, didFinish navigation: WKNavigation!) {
        originalNavigationDelegate?.webView?(webView, didFinish: navigation)
        let currentUrl = webView.url?.absoluteString
        if isAuthorizedBridgeOrigin(currentUrl) {
            pushSafeAreaInsetsToWeb()
        }
        if isAuthorizedLauncherOrigin(currentUrl), let pending = pendingDeepLinkUrl {
            pendingDeepLinkUrl = nil
            forwardDeepLinkToWeb(pending)
        }
    }

    func webView(_ webView: WKWebView, didFail navigation: WKNavigation!, withError error: Error) {
        originalNavigationDelegate?.webView?(webView, didFail: navigation, withError: error)
    }

    func webView(_ webView: WKWebView, didFailProvisionalNavigation navigation: WKNavigation!, withError error: Error) {
        originalNavigationDelegate?.webView?(webView, didFailProvisionalNavigation: navigation, withError: error)
    }

    func webViewWebContentProcessDidTerminate(_ webView: WKWebView) {
        originalNavigationDelegate?.webViewWebContentProcessDidTerminate?(webView)
    }

    func webView(
        _ webView: WKWebView,
        createWebViewWith configuration: WKWebViewConfiguration,
        for navigationAction: WKNavigationAction,
        windowFeatures: WKWindowFeatures
    ) -> WKWebView? {
        if let url = navigationAction.request.url, url.scheme?.lowercased() == "https" {
            let isGoogle = isGoogleAuthHost(url.host ?? "")
            if isExternalHost(url.host) || (navigationAction.targetFrame == nil && !isGoogle && url.host != webView.url?.host) {
                presentExternalSafari(url: url)
            }
        }
        return nil
    }

    @available(iOS 15.0, *)
    func webView(
        _ webView: WKWebView,
        requestMediaCapturePermissionFor origin: WKSecurityOrigin,
        initiatedByFrame frame: WKFrameInfo,
        type: WKMediaCaptureType,
        decisionHandler: @escaping (WKPermissionDecision) -> Void
    ) {
        guard frame.isMainFrame,
              isAuthorizedOrigin(from: origin, url: webView.url),
              isAuthorizedOrigin(from: frame.securityOrigin, url: webView.url) else {
            decisionHandler(.deny)
            return
        }
        if originalUiDelegate?.webView?(
            webView,
            requestMediaCapturePermissionFor: origin,
            initiatedByFrame: frame,
            type: type,
            decisionHandler: decisionHandler
        ) != nil {
            return
        }
        decisionHandler(.prompt)
    }

    @available(iOS 15.0, *)
    func webView(
        _ webView: WKWebView,
        requestDeviceOrientationAndMotionPermissionFor origin: WKSecurityOrigin,
        initiatedByFrame frame: WKFrameInfo,
        decisionHandler: @escaping (WKPermissionDecision) -> Void
    ) {
        guard frame.isMainFrame,
              isAuthorizedOrigin(from: frame.securityOrigin, url: webView.url),
              isAuthorizedOrigin(from: origin, url: webView.url) else {
            decisionHandler(.deny)
            return
        }
        if originalUiDelegate?.webView?(
            webView,
            requestDeviceOrientationAndMotionPermissionFor: origin,
            initiatedByFrame: frame,
            decisionHandler: decisionHandler
        ) != nil {
            return
        }
        decisionHandler(.prompt)
    }

    func webViewDidClose(_ webView: WKWebView) {
        originalUiDelegate?.webViewDidClose?(webView)
    }

    private func runOnMainThread(_ work: @escaping () -> Void) {
        if Thread.isMainThread {
            work()
        } else {
            DispatchQueue.main.async(execute: work)
        }
    }

    private func presentJavaScriptAlert(_ alert: UIAlertController, onFallback: @escaping () -> Void) {
        var presenter: UIViewController = self
        while let next = presenter.presentedViewController, !next.isBeingDismissed {
            presenter = next
        }
        guard presenter.isViewLoaded,
              presenter.view.window != nil,
              !presenter.isBeingDismissed,
              presenter.presentedViewController == nil else {
            onFallback()
            return
        }
        presenter.present(alert, animated: true, completion: nil)
    }

    func webView(
        _ webView: WKWebView,
        runJavaScriptAlertPanelWithMessage message: String,
        initiatedByFrame frame: WKFrameInfo,
        completionHandler: @escaping () -> Void
    ) {
        runOnMainThread { [weak self] in
            var completed = false
            let finish = {
                guard !completed else { return }
                completed = true
                completionHandler()
            }
            guard let self else {
                finish()
                return
            }
            let alert = UIAlertController(title: nil, message: message, preferredStyle: .alert)
            alert.addAction(UIAlertAction(title: NSLocalizedString("OK", comment: ""), style: .default) { _ in
                finish()
            })
            self.presentJavaScriptAlert(alert, onFallback: finish)
        }
    }

    func webView(
        _ webView: WKWebView,
        runJavaScriptConfirmPanelWithMessage message: String,
        initiatedByFrame frame: WKFrameInfo,
        completionHandler: @escaping (Bool) -> Void
    ) {
        runOnMainThread { [weak self] in
            var completed = false
            let finish: (Bool) -> Void = { confirmed in
                guard !completed else { return }
                completed = true
                completionHandler(confirmed)
            }
            guard let self else {
                finish(false)
                return
            }
            let alert = UIAlertController(title: nil, message: message, preferredStyle: .alert)
            alert.addAction(UIAlertAction(title: NSLocalizedString("Cancel", comment: ""), style: .cancel) { _ in
                finish(false)
            })
            alert.addAction(UIAlertAction(title: NSLocalizedString("OK", comment: ""), style: .default) { _ in
                finish(true)
            })
            self.presentJavaScriptAlert(alert) { finish(false) }
        }
    }

    func webView(
        _ webView: WKWebView,
        runJavaScriptTextInputPanelWithPrompt prompt: String,
        defaultText: String?,
        initiatedByFrame frame: WKFrameInfo,
        completionHandler: @escaping (String?) -> Void
    ) {
        runOnMainThread { [weak self] in
            var completed = false
            let finish: (String?) -> Void = { value in
                guard !completed else { return }
                completed = true
                completionHandler(value)
            }
            guard let self else {
                finish(nil)
                return
            }
            let alert = UIAlertController(title: nil, message: prompt, preferredStyle: .alert)
            alert.addTextField { textField in
                textField.text = defaultText
            }
            alert.addAction(UIAlertAction(title: NSLocalizedString("Cancel", comment: ""), style: .cancel) { _ in
                finish(nil)
            })
            alert.addAction(UIAlertAction(title: NSLocalizedString("OK", comment: ""), style: .default) { [weak alert] _ in
                finish(alert?.textFields?.first?.text)
            })
            self.presentJavaScriptAlert(alert) { finish(nil) }
        }
    }

    func userContentController(_ userContentController: WKUserContentController, didReceive message: WKScriptMessage) {
        guard message.name == scriptHandlerName,
              message.frameInfo.isMainFrame,
              isAuthorizedOrigin(from: message.frameInfo.securityOrigin),
              isAuthorizedBridgeOrigin(message.webView?.url?.absoluteString),
              let body = message.body as? [String: Any],
              let action = body["action"] as? String else { return }

        switch action {
        case "syncSavedHosts":
            guard isAuthorizedLauncherOrigin(originFromSecurityOrigin(message.frameInfo.securityOrigin)),
                  isAuthorizedLauncherOrigin(message.webView?.url?.absoluteString),
                  let originsJson = body["originsJson"] as? String else { return }
            persistSavedHttpsOrigins(originsJson, userContentController: userContentController)

        case "haptic":
            let kind = (body["kind"] as? String) ?? "click"
            triggerHaptic(kind: kind)

        case "setKeepAwake":
            let enabled = (body["enabled"] as? Bool) ?? true
            UIApplication.shared.isIdleTimerDisabled = enabled

        case "openExternalBrowser":
            if let raw = body["url"] as? String, let url = URL(string: raw.trimmingCharacters(in: .whitespacesAndNewlines)) {
                presentExternalSafari(url: url)
            }

        case "goToLauncher":
            if let target = URL(string: "\(launcherOrigin())/launcher.html") {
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

        case "exitApp":
            // Apple HIG / App Store Review disallows exit(0); in store mode return cleanly to the
            // bundled launcher, and in non-store builds gracefully suspend to background via public selector.
            view.endEditing(true)
            UIApplication.shared.isIdleTimerDisabled = false
            if storeMode {
                presentedViewController?.dismiss(animated: true, completion: nil)
                if !isAuthorizedLauncherOrigin(webView?.url?.absoluteString),
                   let target = URL(string: "\(launcherOrigin())/launcher.html") {
                    webView?.load(URLRequest(url: target))
                }
            } else {
                UIControl().sendAction(#selector(URLSessionTask.suspend), to: UIApplication.shared, for: nil)
            }

        default:
            break
        }
    }

    private func buildUnifiedNativeUserScript() -> WKUserScript {
        let isTablet = UIDevice.current.userInterfaceIdiom != .phone
        let insets = view.safeAreaInsets
        let launchers = launcherOrigins()
        let originsList = Array(savedHttpsOrigins.union(launchers).union([officialHttpsOrigin])).sorted()
        let originsJson = (try? String(data: JSONSerialization.data(withJSONObject: originsList), encoding: .utf8)) ?? "[]"
        let launchersJson = (try? String(data: JSONSerialization.data(withJSONObject: Array(launchers).sorted()), encoding: .utf8)) ?? "[\"capacitor://app.hnmo.local\"]"

        let js = """
        \(unifiedNativeScriptMarker)
        (function(){
          var allowedOrigins = \(originsJson);
          var launcherOrigins = \(launchersJson);
          var isAuthorized = function(origin) {
            if (allowedOrigins.indexOf(origin) !== -1) return true;
            try {
              var u = new URL(origin);
              if (u.protocol !== 'https:') return false;
              var h = u.hostname.toLowerCase();
              if (h === 'accounts.google.com' || h.endsWith('.accounts.google.com')) return false;
              return h === 'play.hnmo.au' || h.endsWith('.hnmo.au');
            } catch(e) { return false; }
          };
          if (!isAuthorized(window.location.origin)) return;

          var post = function(payload){
            try { window.webkit.messageHandlers.\(scriptHandlerName).postMessage(payload); } catch(e){}
          };
          window.__hnmoSafeArea = {
            top: \(Int(ceil(insets.top))),
            right: \(Int(ceil(insets.right))),
            bottom: \(Int(ceil(insets.bottom))),
            left: \(Int(ceil(insets.left)))
          };
          var nativeApi = {
            platform: 'ios',
            isTablet: \(isTablet ? "true" : "false"),
            storeMode: \(storeMode ? "true" : "false"),
            haptic: function(kind){ post({ action: 'haptic', kind: String(kind || 'click') }); },
            openExternalBrowser: function(u){ post({ action: 'openExternalBrowser', url: String(u) }); },
            setKeepAwake: function(v){ post({ action: 'setKeepAwake', enabled: Boolean(v) }); },
            setOrientationMode: function(m){ post({ action: 'setOrientationMode', mode: String(m) }); },
            hideKeyboard: function(){ post({ action: 'hideKeyboard' }); },
            goToLauncher: function(){ post({ action: 'goToLauncher' }); },
            exitApp: function(){ post({ action: 'exitApp' }); },
            getSafeAreaInsets: function(){ return window.__hnmoSafeArea; }
          };
          if (launcherOrigins.indexOf(window.location.origin) !== -1) {
            nativeApi.syncSavedHosts = function(json){ post({ action: 'syncSavedHosts', originsJson: String(json) }); };
          }
          window.HNMONative = Object.assign(window.HNMONative || {}, nativeApi);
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
                  if (parsed.protocol === 'https:' && parsed.origin !== window.location.origin && ext.some(function(d){ return host === d || host.endsWith('.' + d); })) {
                    post({ action: 'openExternalBrowser', url: parsed.href });
                    return null;
                  }
                }
              } catch(e){}
              return origOpen.apply(window, arguments);
            };
          }
          if (!window.__hnmoCleartextGuardInstalled) {
            window.__hnmoCleartextGuardInstalled = true;
            var strictOctet = /^(0|[1-9][0-9]{0,2})$/;
            var isPrivateHost = function(h) {
              var c = String(h || '').trim().replace(/^\\[|\\]$/g, '').replace(/\\.+$/, '').toLowerCase();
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
            var isAllowedNetUrl = function(raw, allowHttp) {
              var trimmed = String(raw || '').trim();
              var m = /^[a-zA-Z][a-zA-Z0-9+.-]*:\\/\\/([^\\/?#]+)/.exec(trimmed);
              if (m) {
                var auth = m[1];
                if (auth.indexOf('@') !== -1) return false;
                if (auth.charAt(0) !== '[') {
                  var rh = auth.replace(/:\\d+$/, '');
                  var segs = rh.split('.');
                  if (segs.every(function(s){ return /^[+-]?(?:0[xX][0-9a-fA-F]+|[0-9]+)$/.test(s); })) {
                    if (segs.length !== 4 || !segs.every(function(s){ return strictOctet.test(s) && Number(s) <= 255; })) return false;
                  }
                }
              }
              try {
                var u = new URL(trimmed, window.location.href);
                if (allowHttp) {
                  if (u.protocol === 'https:' || u.protocol === 'capacitor:' || u.protocol === 'data:' || u.protocol === 'blob:') return true;
                  if (u.protocol === 'http:') return !u.username && !u.password && isPrivateHost(u.hostname);
                  return false;
                }
                if (u.protocol === 'wss:') return true;
                if (u.protocol === 'ws:') return !u.username && !u.password && isPrivateHost(u.hostname);
                return false;
              } catch(e) { return false; }
            };
            var wrapGuardedCtor = function(propName, allowHttp, blockedMsg, constants) {
              var RawCtor = window[propName];
              if (typeof RawCtor !== 'function') return;
              var rawProto = RawCtor.prototype;
              var GuardedCtor = function(url, opts) {
                if (!isAllowedNetUrl(url, allowHttp)) {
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
            wrapGuardedCtor('WebSocket', false, 'Blocked insecure public ws:// WebSocket in HNMO mobile shell.', ['CONNECTING','OPEN','CLOSING','CLOSED']);
            wrapGuardedCtor('EventSource', true, 'Blocked insecure public http:// EventSource in HNMO mobile shell.', ['CONNECTING','OPEN','CLOSED']);
          }
        })();
        """
        return WKUserScript(source: js, injectionTime: .atDocumentStart, forMainFrameOnly: true)
    }

    private func pushSafeAreaInsetsToWeb() {
        guard let webView, isAuthorizedBridgeOrigin(webView.url?.absoluteString) else { return }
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

    private func isValidIncomingDeepLink(_ rawUrl: String) -> Bool {
        guard let components = URLComponents(string: rawUrl.trimmingCharacters(in: .whitespacesAndNewlines)),
              let scheme = components.scheme?.lowercased() else {
            return false
        }
        if scheme == "hnmo" {
            let action = (components.host ?? components.path.trimmingCharacters(in: CharacterSet(charactersIn: "/"))).lowercased()
            return action == "join"
        }
        return scheme == "https" && !(components.host ?? "").isEmpty && components.user == nil && components.password == nil
    }

    private func resolveTargetOriginFromDeepLink(_ rawUrl: String) -> String? {
        guard let components = URLComponents(string: rawUrl.trimmingCharacters(in: .whitespacesAndNewlines)),
              let scheme = components.scheme?.lowercased() else {
            return nil
        }
        let explicit = components.queryItems?.first(where: { $0.name == "url" })?.value
        if scheme == "hnmo" {
            return normalizeAllowedServerOrigin(explicit)
        }
        return normalizeAllowedServerOrigin(explicit) ?? normalizeAllowedServerOrigin(rawUrl)
    }

    private func forwardDeepLinkToWeb(_ rawUrl: String) {
        guard isValidIncomingDeepLink(rawUrl) else { return }
        guard let webView else {
            pendingDeepLinkUrl = rawUrl
            return
        }
        let currentUrl = webView.url?.absoluteString
        let currentOrigin = normalizeAllowedServerOrigin(currentUrl)
        let targetOrigin = resolveTargetOriginFromDeepLink(rawUrl)
        let onLauncher = isAuthorizedLauncherOrigin(currentUrl)
        let sameSavedOrigin = currentOrigin != nil && targetOrigin == currentOrigin && isAuthorizedBridgeOrigin(currentUrl)

        if !onLauncher && !sameSavedOrigin {
            pendingDeepLinkUrl = rawUrl
            if let target = URL(string: "\(launcherOrigin())/launcher.html") {
                webView.load(URLRequest(url: target))
            }
            return
        }

        guard let data = try? JSONSerialization.data(withJSONObject: [rawUrl]),
              let arrayJson = String(data: data, encoding: .utf8) else { return }
        let quotedUrl = String(arrayJson.dropFirst().dropLast())
        let js = """
        (function(){
          var url = \(quotedUrl);
          try { localStorage.setItem('hnmo.pendingRawUrl', url); } catch(e){}
          if (window.__hnmoOnDeepLink) { window.__hnmoOnDeepLink(url); }
          else { window.dispatchEvent(new CustomEvent('hnmo-deep-link', { detail: { url: url } })); }
        })();
        """
        webView.evaluateJavaScript(js, completionHandler: nil)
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
        guard url.scheme?.lowercased() == "https",
              let host = url.host,
              !host.isEmpty,
              url.user == nil,
              url.password == nil else {
            return
        }
        let safari = SFSafariViewController(url: url)
        safari.preferredBarTintColor = UIColor(red: 0.05, green: 0.07, blue: 0.11, alpha: 1.0)
        safari.preferredControlTintColor = UIColor(red: 0.83, green: 0.66, blue: 0.31, alpha: 1.0)
        present(safari, animated: true, completion: nil)
    }
}
