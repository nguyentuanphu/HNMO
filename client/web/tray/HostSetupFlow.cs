// <copyright file="HostSetupFlow.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Tray;

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;

/// <summary>Current setup step shown inside the launcher window (shared by Windows and Linux/macOS).</summary>
public enum SetupWizardStep
{
    /// <summary>Account exists and setup checklist is complete; normal launcher view is shown.</summary>
    None,

    /// <summary>No host admin account exists yet; embedded view opens <c>/create-host-account</c>.</summary>
    CreateAccount,

    /// <summary>Google sign-in opened in the normal browser; launcher waits for account/session completion.</summary>
    WaitingGoogleBrowser,

    /// <summary>Host account exists and setup checklist is not finished; embedded view opens <c>/finish-setup</c>.</summary>
    FinishSetup,

    /// <summary>Embedded web view runtime is missing or failed; plain EN/VI fallback opens the normal browser.</summary>
    FallbackBrowser,
}

/// <summary>Result of classifying a navigation request inside the embedded setup web view.</summary>
public enum SetupNavigationTarget
{
    /// <summary>Same-computer local AdminPanel URL; allowed to load inside the embedded web view.</summary>
    AllowedEmbedded,

    /// <summary>Google sign-in flow; must open in the normal system browser while the launcher waits.</summary>
    GoogleOAuthExternal,

    /// <summary>Any external or non-admin URL; must open in the normal system browser.</summary>
    ExternalBrowser,
}

/// <summary>Community link buttons read from <c>save/hub-community-links.json</c> (empty/disabled = hidden).</summary>
/// <param name="DiscordUrl">Validated <c>https://</c> Discord invite URL, or <see langword="null"/>.</param>
/// <param name="ZaloUrl">Validated <c>https://</c> Zalo group/page URL, or <see langword="null"/>.</param>
public sealed record LauncherCommunityLinks(string? DiscordUrl, string? ZaloUrl);

/// <summary>
/// Shared state, navigation allowlist, community link reader, and EN/VI strings for the embedded
/// Setup section inside the server launcher window (linked by both <c>HNMO.Tray</c> and <c>HNMO.HostWindow</c>).
/// </summary>
public static class HostSetupFlow
{
    /// <summary>Admin route for creating the first host account.</summary>
    public const string CreateAccountPath = "/create-host-account";

    /// <summary>Admin route for the post-login setup checklist wizard.</summary>
    public const string FinishSetupPath = "/finish-setup";

    /// <summary>Browser claim route exchanging <c>X-HNMO-Host-Token</c> for the HttpOnly <c>hnmo_admin_host_token</c> cookie.</summary>
    public const string BrowserClaimPath = "/api/host-setup/claim";

    /// <summary>Internal one-time loopback sign-in code exchange route on the local AdminPanel.</summary>
    public const string EmbeddedCodeIssuePath = "/api/host-setup/embedded-code";

    /// <summary>Embedded query/exchange route consuming a one-time short-lived sign-in code.</summary>
    public const string EmbeddedCodeRedeemPath = "/api/host-setup/embedded-redeem";

    /// <summary>Whether the Setup view should open by itself on launch (before showing the main controls).</summary>
    /// <param name="hasAdminAccount">Whether at least one host admin account exists.</param>
    /// <param name="setupCompleted">Whether the setup checklist is finished.</param>
    /// <returns><see langword="true"/> when setup must be shown by itself.</returns>
    public static bool ShouldShowSetupByItself(bool hasAdminAccount, bool setupCompleted)
        => !hasAdminAccount || !setupCompleted;

    /// <summary>Resolves the active setup step from account, checklist, Google-wait, and web-view state.</summary>
    /// <param name="hasAdminAccount">Whether a host admin account exists.</param>
    /// <param name="setupCompleted">Whether the setup checklist is complete.</param>
    /// <param name="waitingForGoogle">Whether the launcher is waiting for Google sign-in in the external browser.</param>
    /// <param name="webViewAvailable">Whether the embedded web view runtime (WebView2 / WKWebView) is available.</param>
    /// <returns>The resolved <see cref="SetupWizardStep"/>.</returns>
    public static SetupWizardStep ResolveStep(
        bool hasAdminAccount,
        bool setupCompleted,
        bool waitingForGoogle,
        bool webViewAvailable)
    {
        if (hasAdminAccount && setupCompleted)
        {
            return SetupWizardStep.None;
        }

        if (!webViewAvailable)
        {
            return SetupWizardStep.FallbackBrowser;
        }

        if (waitingForGoogle && !hasAdminAccount)
        {
            return SetupWizardStep.WaitingGoogleBrowser;
        }

        return hasAdminAccount ? SetupWizardStep.FinishSetup : SetupWizardStep.CreateAccount;
    }

    /// <summary>Returns the local AdminPanel relative path for <paramref name="step"/>.</summary>
    /// <param name="step">Current setup step.</param>
    /// <returns>Relative admin route.</returns>
    public static string TargetPathFor(SetupWizardStep step) => step switch
    {
        SetupWizardStep.CreateAccount or SetupWizardStep.WaitingGoogleBrowser => CreateAccountPath,
        _ => FinishSetupPath,
    };

    /// <summary>Builds the local AdminPanel URL for <paramref name="step"/> (never logs or embeds secrets in plain routes).</summary>
    /// <param name="adminBaseUrl">Local AdminPanel base URL (e.g. <c>http://127.0.0.1:8095</c>).</param>
    /// <param name="step">Target setup step.</param>
    /// <param name="embedded">When <see langword="true"/>, appends <c>embedded=1</c> for launcher WebView framing.</param>
    /// <param name="isVietnamese">Optional UI language (<c>vi</c>/<c>en</c>) to pass as <c>lang=</c>.</param>
    /// <returns>A validated loopback <see cref="Uri"/>.</returns>
    public static Uri BuildLocalAdminUri(string adminBaseUrl, SetupWizardStep step, bool embedded = false, bool? isVietnamese = null)
    {
        var baseUri = new Uri(adminBaseUrl.TrimEnd('/') + "/", UriKind.Absolute);
        var path = TargetPathFor(step).TrimStart('/');
        var query = new List<string>();
        if (embedded)
        {
            query.Add("embedded=1");
        }

        if (isVietnamese.HasValue)
        {
            query.Add($"lang={(isVietnamese.Value ? "vi" : "en")}");
        }

        var relative = query.Count > 0 ? $"{path}?{string.Join("&", query)}" : path;
        return new Uri(baseUri, relative);
    }

    /// <summary>
    /// Classifies a navigation URL from the embedded web view: only the local loopback AdminPanel origin
    /// on <paramref name="expectedAdminPort"/> is permitted inside the embedded view; Google OAuth routes
    /// open in the normal browser with wait mode; all other URLs open in the normal browser.
    /// </summary>
    /// <param name="targetUri">Requested navigation URI.</param>
    /// <param name="expectedAdminPort">Expected local AdminPanel port.</param>
    /// <returns>A <see cref="SetupNavigationTarget"/>.</returns>
    public static SetupNavigationTarget ClassifyNavigation(Uri? targetUri, int expectedAdminPort)
    {
        if (targetUri is null || !targetUri.IsAbsoluteUri)
        {
            return SetupNavigationTarget.ExternalBrowser;
        }

        if (string.Equals(targetUri.Host, "accounts.google.com", StringComparison.OrdinalIgnoreCase))
        {
            return SetupNavigationTarget.GoogleOAuthExternal;
        }

        var isLoopback = string.Equals(targetUri.Host, "127.0.0.1", StringComparison.OrdinalIgnoreCase)
            || string.Equals(targetUri.Host, "localhost", StringComparison.OrdinalIgnoreCase);

        if (!isLoopback
            || !string.Equals(targetUri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
            || targetUri.Port != expectedAdminPort)
        {
            return SetupNavigationTarget.ExternalBrowser;
        }

        var path = targetUri.AbsolutePath;
        if (path.StartsWith("/admin-auth/google", StringComparison.OrdinalIgnoreCase)
            || path.StartsWith("/signin-google", StringComparison.OrdinalIgnoreCase)
            || path.StartsWith("/api/hub-link/start", StringComparison.OrdinalIgnoreCase))
        {
            return SetupNavigationTarget.GoogleOAuthExternal;
        }

        return SetupNavigationTarget.AllowedEmbedded;
    }

    /// <summary>
    /// Reads <c>save/host-setup-checklist.json</c> and returns whether setup is finished or skipped.
    /// Recognizes <see cref="SetupWizardService"/> fields (<c>WizardCompleted</c>, <c>CompletedAtUtc</c>,
    /// <c>WizardDismissed</c>) and treats a missing checklist file on an existing host with an admin account
    /// (e.g. upgraded from 1.0.9) as already configured so setup does not auto-open unprompted.
    /// </summary>
    /// <param name="saveDirectory">Path to the host <c>save</c> directory.</param>
    /// <param name="hasAdminAccount">Whether at least one host admin account already exists.</param>
    /// <returns><see langword="true"/> when setup is finished, skipped, or pre-existing.</returns>
    public static bool IsChecklistCompletedOrSkipped(string? saveDirectory, bool hasAdminAccount)
    {
        if (string.IsNullOrWhiteSpace(saveDirectory))
        {
            return false;
        }

        var path = Path.Combine(saveDirectory, "host-setup-checklist.json");
        if (!File.Exists(path))
        {
            return hasAdminAccount;
        }

        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllBytes(path));
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            if (HasTrueBool(root, "WizardCompleted")
                || HasTrueBool(root, "wizardCompleted")
                || HasTrueBool(root, "completed")
                || HasTrueBool(root, "WizardDismissed")
                || HasTrueBool(root, "wizardDismissed"))
            {
                return true;
            }

            if (HasNonEmptyString(root, "CompletedAtUtc") || HasNonEmptyString(root, "completedAtUtc"))
            {
                return true;
            }

            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return false;
        }
    }

    /// <summary>
    /// Atomically marks <c>save/host-setup-checklist.json</c> as started/pending (<c>WizardCompleted: false</c>,
    /// <c>WizardDismissed: false</c>, <c>PendingFirstRunAutoOpen: true</c>) when a brand-new host account is
    /// created so the setup wizard stays open across polls and launcher restarts until finished or dismissed.
    /// </summary>
    /// <param name="saveDirectory">Path to the host <c>save</c> directory.</param>
    public static void MarkChecklistPending(string? saveDirectory)
    {
        UpdateChecklistFileAtomic(saveDirectory, obj =>
        {
            if (obj["WizardCompleted"]?.GetValue<bool>() == true || obj["WizardDismissed"]?.GetValue<bool>() == true)
            {
                return;
            }

            obj["WizardCompleted"] = false;
            obj["WizardDismissed"] = false;
            obj["PendingFirstRunAutoOpen"] = true;
        });
    }

    /// <summary>
    /// Persists <c>WizardDismissed = true</c> into <c>save/host-setup-checklist.json</c> (atomically via temp file
    /// and preserving existing fields) so clicking Later/Skip is remembered across launcher restarts.
    /// </summary>
    /// <param name="saveDirectory">Path to the host <c>save</c> directory.</param>
    public static void MarkChecklistDismissed(string? saveDirectory)
    {
        UpdateChecklistFileAtomic(saveDirectory, obj =>
        {
            obj["WizardDismissed"] = true;
            obj["PendingFirstRunAutoOpen"] = false;
            obj["DismissedAtUtc"] = DateTime.UtcNow.ToString("O");
        });
    }

    private static void UpdateChecklistFileAtomic(string? saveDirectory, Action<JsonObject> mutate)
    {
        if (string.IsNullOrWhiteSpace(saveDirectory))
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(saveDirectory);
            var path = Path.Combine(saveDirectory, "host-setup-checklist.json");
            JsonObject obj;
            if (File.Exists(path))
            {
                obj = JsonNode.Parse(File.ReadAllText(path)) as JsonObject ?? new JsonObject();
            }
            else
            {
                obj = new JsonObject();
            }

            mutate(obj);
            var tempPath = $"{path}.{Guid.NewGuid():N}.tmp";
            File.WriteAllText(tempPath, obj.ToJsonString());
            File.Move(tempPath, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
        }
    }

    private static bool HasTrueBool(JsonElement root, string name)
        => root.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.True;

    private static bool HasNonEmptyString(JsonElement root, string name)
        => root.TryGetProperty(name, out var prop)
            && prop.ValueKind == JsonValueKind.String
            && !string.IsNullOrWhiteSpace(prop.GetString());

    /// <summary>Reads Discord and Zalo links from <c>save/hub-community-links.json</c> (disabled/missing/invalid = <see langword="null"/>).</summary>
    /// <param name="saveDirectory">Path to the host <c>save</c> directory.</param>
    /// <returns>Validated <see cref="LauncherCommunityLinks"/>.</returns>
    public static LauncherCommunityLinks ReadCommunityLinks(string? saveDirectory)
    {
        if (string.IsNullOrWhiteSpace(saveDirectory))
        {
            return new LauncherCommunityLinks(null, null);
        }

        var filePath = Path.Combine(saveDirectory, "hub-community-links.json");
        if (!File.Exists(filePath))
        {
            return new LauncherCommunityLinks(null, null);
        }

        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllBytes(filePath));
            var root = doc.RootElement;
            var config = root.TryGetProperty("config", out var cfgProp) && cfgProp.ValueKind == JsonValueKind.Object
                ? cfgProp
                : root;

            if (config.TryGetProperty("masterEnabled", out var masterProp) && masterProp.ValueKind == JsonValueKind.False)
            {
                return new LauncherCommunityLinks(null, null);
            }

            if (!config.TryGetProperty("links", out var linksProp) || linksProp.ValueKind != JsonValueKind.Array)
            {
                return new LauncherCommunityLinks(null, null);
            }

            string? discord = null;
            string? zalo = null;

            foreach (var item in linksProp.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                if (item.TryGetProperty("enabled", out var itemEnabled) && itemEnabled.ValueKind == JsonValueKind.False)
                {
                    continue;
                }

                var kind = item.TryGetProperty("kind", out var k) && k.ValueKind == JsonValueKind.String ? k.GetString() : null;
                var rawUrl = item.TryGetProperty("url", out var u) && u.ValueKind == JsonValueKind.String ? u.GetString() : null;
                if (!TryValidateHttpsUrl(rawUrl, out var validUrl))
                {
                    continue;
                }

                if (string.Equals(kind, "discord", StringComparison.OrdinalIgnoreCase) && discord is null)
                {
                    discord = validUrl;
                }
                else if (string.Equals(kind, "zalo", StringComparison.OrdinalIgnoreCase) && zalo is null)
                {
                    zalo = validUrl;
                }
            }

            return new LauncherCommunityLinks(discord, zalo);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return new LauncherCommunityLinks(null, null);
        }
    }

    /// <summary>Localized EN/VI labels for the embedded Setup view, Google wait state, fallback, and Quick Help.</summary>
    public static class Text
    {
        public static string SetupTitle(bool vi) => vi ? "Thiết lập server" : "Server Setup";

        public static string LaterButton(bool vi) => vi ? "Để sau" : "Later";

        public static string BackToLauncherButton(bool vi) => vi ? "Quay lại cửa sổ chính" : "Back to launcher";

        public static string SettingsSetupButton(bool vi) => vi ? "Thiết lập..." : "Setup...";

        public static string WaitingGoogleTitle(bool vi) => vi
            ? "Hoàn tất đăng nhập Google trong trình duyệt"
            : "Finish Google sign-in in your browser";

        public static string WaitingGoogleBody(bool vi) => vi
            ? "Trình duyệt đã được mở để đăng nhập Google an toàn. Sau khi xong, cửa sổ này sẽ tự chuyển sang bước tiếp theo."
            : "Your browser was opened for secure Google sign-in. Once done, this window will continue automatically.";

        public static string WebViewMissingTitle(bool vi) => vi
            ? "Không thể mở màn hình thiết lập nhúng"
            : "Embedded setup view unavailable";

        public static string WebViewMissingBody(bool vi) => vi
            ? "Máy tính chưa có WebView2 Runtime hoặc không khởi tạo được. Hãy mở trình duyệt để tiếp tục thiết lập bình thường."
            : "WebView2 Runtime is missing or could not start on this PC. Open your normal browser to continue setup without getting stuck.";

        public static string OpenInBrowserButton(bool vi) => vi ? "Mở trong trình duyệt" : "Open in browser";

        public static string CancelWaitButton(bool vi) => vi ? "Dùng mật khẩu tại đây" : "Use password here instead";

        public static string DiscordButton(bool vi) => "Discord";

        public static string ZaloButton(bool vi) => "Zalo";

        public static string QuickHelpHeading(bool vi) => vi ? "Trợ giúp nhanh" : "Quick help";

        public static string QuickHelpBody(bool vi) => vi
            ? "• Tạo tài khoản quản trị (Google hoặc mật khẩu cục bộ).\n• Hoàn tất danh sách kiểm tra thiết lập rồi bấm Hoàn tất.\n• Cần hỗ trợ? Dùng nút Discord / Zalo nếu server có bật."
            : "• Create your host admin account (Google or local password).\n• Finish the setup checklist and save.\n• Need help? Use the Discord / Zalo buttons when enabled.";
    }

    private static bool TryValidateHttpsUrl(string? raw, out string validated)
    {
        validated = string.Empty;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        if (!Uri.TryCreate(raw.Trim(), UriKind.Absolute, out var uri)
            || !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
            || uri.UserInfo.Length > 0)
        {
            return false;
        }

        validated = uri.ToString();
        return true;
    }
}
