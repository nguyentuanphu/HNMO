// <copyright file="ClientDownloadPage.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using System.Net;
using System.Text.Json;

/// <summary>
/// Serves the per-server desktop client download page (<c>/download/client</c>) and its <c>hnmo-server.json</c>
/// profile (<c>/download/hnmo-server.json</c>), linking to the official <c>HNMO-client.zip</c> on the hub.
/// </summary>
internal static class ClientDownloadPage
{
    public const int SchemaVersion = 1;
    public const int MaxDisplayNameLength = 64;
    private const string FallbackHubUrl = "https://hnmo.au";
    private static readonly string[] OfficialDownloadHosts = ["download.hnmo.au", "hnmo.au"];

    public static bool IsAllowedClientDownloadUri(Uri uri)
    {
        return uri.IsAbsoluteUri
            && uri.Scheme == Uri.UriSchemeHttps
            && string.IsNullOrEmpty(uri.UserInfo)
            && OfficialDownloadHosts.Any(allowed => uri.Host.Equals(allowed, StringComparison.OrdinalIgnoreCase));
    }

    public static string SanitizeHost(string? host, string? xForwardedHost = null)
    {
        // Never trust X-Forwarded-Host for hnmo-server.json profile generation.
        _ = xForwardedHost;
        var candidate = (host ?? string.Empty).Trim().Trim('[', ']');
        if (candidate.Length is 0 or > 253)
        {
            return "127.0.0.1";
        }

        foreach (var c in candidate)
        {
            if (char.IsControl(c) || char.IsWhiteSpace(c) || c is '/' or '\\' or '@' or '?' or '#')
            {
                return "127.0.0.1";
            }
        }

        if (candidate.Contains(':') && Uri.CheckHostName(candidate) != UriHostNameType.IPv6)
        {
            return "127.0.0.1";
        }

        return Uri.CheckHostName(candidate) is UriHostNameType.Dns or UriHostNameType.IPv4 or UriHostNameType.IPv6
            ? candidate
            : "127.0.0.1";
    }

    public static string BuildServerProfileJson(string? displayName, string? host, int port)
    {
        var cleanName = new string((displayName ?? string.Empty).Where(c => !char.IsControl(c)).ToArray()).Trim();
        if (cleanName.Length == 0)
        {
            cleanName = "HNMO";
        }
        else if (cleanName.Length > MaxDisplayNameLength)
        {
            cleanName = cleanName[..MaxDisplayNameLength];
        }

        var cleanHost = SanitizeHost(host);

        var validPort = port is >= 1 and <= 65535 ? port : 44406;

        return JsonSerializer.Serialize(
            new
            {
                schemaVersion = SchemaVersion,
                displayName = cleanName,
                host = cleanHost,
                port = validPort,
            },
            new JsonSerializerOptions { WriteIndented = true });
    }

    public static string FallbackClientUrl(string? hubBaseUrl)
    {
        var baseUrl = string.IsNullOrWhiteSpace(hubBaseUrl) ? FallbackHubUrl : hubBaseUrl.Trim().TrimEnd('/');
        return baseUrl + "/download?os=client";
    }

    public static async Task<string> ResolveClientUrlAsync(HttpClient http, string? hubBaseUrl, string? latestReleaseUrl, CancellationToken cancellationToken)
    {
        var fallback = FallbackClientUrl(hubBaseUrl);
        if (string.IsNullOrWhiteSpace(latestReleaseUrl))
        {
            return fallback;
        }

        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(5));
            using var response = await http.GetAsync(latestReleaseUrl, timeout.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return fallback;
            }

            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false));
            if (document.RootElement.TryGetProperty("client_url", out var clientUrlProp)
                && clientUrlProp.GetString() is { } rawUrl
                && Uri.TryCreate(rawUrl, UriKind.Absolute, out var uri)
                && IsAllowedClientDownloadUri(uri))
            {
                return uri.ToString();
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException)
        {
            // Fall back to the hub's stable /download?os=client endpoint.
        }

        return fallback;
    }

    public static async Task<(HubDownloadStatus Status, bool Ok)> ResolveDownloadStatusAsync(
        HttpClient http,
        string? hubBaseUrl,
        string? downloadStatusUrl,
        string? latestReleaseUrl,
        CancellationToken cancellationToken)
    {
        var fallback = FallbackClientUrl(hubBaseUrl);
        if (string.IsNullOrWhiteSpace(downloadStatusUrl) && string.IsNullOrWhiteSpace(latestReleaseUrl))
        {
            return (HubDownloadStatus.FailOpen with { ClientUrl = fallback }, true);
        }

        var status = HubDownloadStatus.FailOpen;
        var statusOk = false;
        if (!string.IsNullOrWhiteSpace(downloadStatusUrl))
        {
            var rawStatus = await TryReadStringAsync(http, downloadStatusUrl, cancellationToken).ConfigureAwait(false);
            if (rawStatus is not null && TryParseDownloadStatus(rawStatus, out var parsed))
            {
                status = parsed;
                statusOk = true;
            }
        }

        var latestOk = false;
        if (!string.IsNullOrWhiteSpace(latestReleaseUrl) && (status.Client || !statusOk))
        {
            var rawLatest = await TryReadStringAsync(http, latestReleaseUrl, cancellationToken).ConfigureAwait(false);
            if (rawLatest is not null && TryApplyLatestOverlay(status, rawLatest, fallback, out var overlaid))
            {
                status = overlaid;
                latestOk = true;
            }
        }

        if (status.Client && string.IsNullOrWhiteSpace(status.ClientUrl))
        {
            status = status with { ClientUrl = fallback };
        }
        else if (!status.Client)
        {
            status = status with { ClientUrl = null };
        }

        return (status, statusOk || latestOk);
    }

    internal static bool TryParseDownloadStatus(string json, out HubDownloadStatus status)
    {
        status = HubDownloadStatus.FailOpen;
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            bool Flag(string name, bool defaultValue) =>
                root.TryGetProperty(name, out var prop) && prop.ValueKind is JsonValueKind.True or JsonValueKind.False
                    ? prop.GetBoolean()
                    : defaultValue;

            var macosComingSoon = Flag("macosComingSoon", false);
            var macosMessage = macosComingSoon
                ? CleanSingleLine(root.TryGetProperty("macosMessage", out var msgProp) && msgProp.ValueKind == JsonValueKind.String ? msgProp.GetString() : null, 200)
                    ?? "macOS version coming soon"
                : null;
            var macosTag = CleanSingleLine(root.TryGetProperty("macosTag", out var tagProp) && tagProp.ValueKind == JsonValueKind.String ? tagProp.GetString() : null, 64);
            var server = Flag("server", true);
            var macos = Flag("macos", true) && server && !macosComingSoon;

            status = new HubDownloadStatus(
                Client: Flag("client", true),
                Server: server,
                Windows: Flag("windows", true) && server,
                Macos: macos,
                MacosComingSoon: macosComingSoon,
                MacosMessage: macosMessage,
                MacosTag: macosTag,
                Linux: Flag("linux", true) && server,
                AutoUpdates: Flag("autoUpdates", true),
                ClientUrl: null);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    internal static bool TryApplyLatestOverlay(HubDownloadStatus current, string latestJson, string fallbackClientUrl, out HubDownloadStatus updated)
    {
        updated = current;
        try
        {
            using var document = JsonDocument.Parse(latestJson);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            var client = current.Client;
            var clientUrl = current.ClientUrl;
            if (root.TryGetProperty("client_url", out var clientUrlProp) && clientUrlProp.ValueKind == JsonValueKind.String)
            {
                var rawUrl = clientUrlProp.GetString() ?? string.Empty;
                if (rawUrl.Length == 0)
                {
                    client = false;
                    clientUrl = null;
                }
                else if (client)
                {
                    clientUrl = Uri.TryCreate(rawUrl, UriKind.Absolute, out var uri) && IsAllowedClientDownloadUri(uri)
                        ? uri.ToString()
                        : fallbackClientUrl;
                }
            }

            var macosComingSoon = current.MacosComingSoon
                || (root.TryGetProperty("macos_coming_soon", out var comingSoonProp) && comingSoonProp.ValueKind == JsonValueKind.True);
            var macos = current.Macos && !macosComingSoon;
            if (root.TryGetProperty("macos_available", out var macAvailProp) && macAvailProp.ValueKind == JsonValueKind.False)
            {
                macos = false;
            }

            var macosMessage = current.MacosMessage;
            if (macosComingSoon && string.IsNullOrWhiteSpace(macosMessage))
            {
                macosMessage = CleanSingleLine(root.TryGetProperty("macos_message", out var msgProp) && msgProp.ValueKind == JsonValueKind.String ? msgProp.GetString() : null, 200)
                    ?? "macOS version coming soon";
            }

            var macosTag = current.MacosTag
                ?? CleanSingleLine(root.TryGetProperty("macos_tag_name", out var tagProp) && tagProp.ValueKind == JsonValueKind.String ? tagProp.GetString() : null, 64);

            updated = current with
            {
                Client = client,
                Macos = macos,
                MacosComingSoon = macosComingSoon,
                MacosMessage = macosMessage,
                MacosTag = macosTag,
                ClientUrl = clientUrl,
            };
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static async Task<string?> TryReadStringAsync(HttpClient http, string requestUrl, CancellationToken cancellationToken)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(5));
            using var response = await http.GetAsync(requestUrl, timeout.Token).ConfigureAwait(false);
            return response.IsSuccessStatusCode
                ? await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false)
                : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
        {
            return null;
        }
    }

    private static string? CleanSingleLine(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var cleaned = new string(value.Where(c => !char.IsControl(c)).ToArray()).Trim();
        if (cleaned.Length == 0)
        {
            return null;
        }

        return cleaned.Length > maxLength ? cleaned[..maxLength] : cleaned;
    }

    public static string RenderHtml(string gameName, string host, int port, string clientUrl)
        => RenderHtml(gameName, host, port, clientUrl, downloadStatus: null);

    public static string RenderHtml(string gameName, string host, int port, string clientUrl, HubDownloadStatus? downloadStatus)
    {
        var safeName = WebUtility.HtmlEncode(string.IsNullOrWhiteSpace(gameName) ? "HenryN Mu Online" : gameName);
        var safeHost = WebUtility.HtmlEncode(SanitizeHost(host));
        var safeUrl = WebUtility.HtmlEncode(clientUrl);
        var clientEnabled = downloadStatus?.Client ?? true;
        var macosComingSoon = downloadStatus?.MacosComingSoon ?? false;
        var macosNoteHtml = macosComingSoon
            ? "\n    <p class=\"os-note\" data-macos-coming-soon=\"true\"><strong>macOS:</strong> macOS version coming soon · Phiên bản macOS sắp ra mắt</p>"
            : string.Empty;
        var actionsHtml = clientEnabled
            ? $"""
    <div class="actions">
      <a class="btn primary" href="{safeUrl}" rel="noopener">Download HNMO-client.zip</a>
      <a class="btn secondary" href="/download/hnmo-server.json" download="hnmo-server.json">Download hnmo-server.json</a>
    </div>
"""
            : """
    <div class="notice paused" role="status" data-client-paused="true">
      <p><strong>Desktop game client download is temporarily paused.</strong> Please try again later or play directly in your browser.</p>
      <p><strong>Tải bản game cho máy tính tạm thời đang tạm dừng.</strong> Vui lòng thử lại sau hoặc chơi ngay trên trình duyệt.</p>
    </div>
    <div class="actions">
      <a class="btn primary" href="/account.html?play=1">Play in browser / Chơi trên trình duyệt</a>
      <a class="btn secondary" href="/download/hnmo-server.json" download="hnmo-server.json">Download hnmo-server.json</a>
    </div>
""";
        return $$"""
<!doctype html>
<html lang="en">
<head>
  <meta charset="utf-8">
  <meta name="viewport" content="width=device-width, initial-scale=1">
  <title>{{safeName}} — Desktop client / Tải bản PC</title>
  <style>
    :root { color-scheme: dark; --bg: #0b0e16; --panel: #121725; --line: rgba(255,255,255,.14); --gold: #c9a24a; --text: #e6e8ef; --muted: #9aa0b2; }
    body { margin: 0; min-height: 100vh; display: grid; place-items: center; padding: 20px; background: radial-gradient(circle at top, #171d2e, var(--bg) 70%); color: var(--text); font: 15px/1.6 system-ui, -apple-system, "Segoe UI", sans-serif; }
    main { width: min(640px, 100%); background: var(--panel); border: 1px solid var(--line); border-radius: 12px; padding: 26px; box-shadow: 0 20px 50px rgba(0,0,0,.5); }
    h1 { margin: 0 0 6px; font-size: 22px; color: var(--gold); }
    .sub { margin: 0 0 18px; color: var(--muted); font-size: 14px; }
    .os-note { margin: -8px 0 14px; color: #f4e2b4; font-size: 13px; background: rgba(201,162,74,.10); border: 1px solid rgba(201,162,74,.35); border-radius: 8px; padding: 8px 12px; }
    .notice.paused { background: rgba(201,162,74,.12); border: 1px solid rgba(201,162,74,.5); border-radius: 8px; padding: 12px 14px; margin: 14px 0; font-size: 14px; }
    .notice.paused p { margin: 0 0 6px; }
    .notice.paused p:last-child { margin-bottom: 0; }
    .actions { display: flex; flex-wrap: wrap; gap: 10px; margin: 18px 0; }
    a.btn { display: inline-flex; align-items: center; justify-content: center; padding: 10px 16px; border-radius: 8px; text-decoration: none; font-weight: 600; border: 1px solid var(--gold); }
    a.primary { background: var(--gold); color: #191308; }
    a.secondary { background: rgba(201,162,74,.12); color: #f4e2b4; }
    .box { background: rgba(0,0,0,.28); border: 1px solid var(--line); border-radius: 8px; padding: 14px 16px; margin-top: 14px; }
    .box h2 { margin: 0 0 8px; font-size: 14px; color: var(--gold); text-transform: uppercase; letter-spacing: .04em; }
    ol { margin: 0; padding-left: 20px; }
    code { background: rgba(255,255,255,.08); padding: 1px 6px; border-radius: 4px; font-size: 13px; }
    .back { margin-top: 18px; display: inline-block; color: var(--muted); text-decoration: none; font-size: 13px; }
    .back:hover { color: var(--text); }
    #hnmo-dev-credit,
    .hnmo-dev-credit {
      display: block !important;
      visibility: visible !important;
      opacity: 1 !important;
      margin-top: 18px !important;
      padding: 6px 10px !important;
      font: 500 12px/1.5 system-ui, -apple-system, "Segoe UI", sans-serif !important;
      text-align: center !important;
      color: #eef1f7 !important;
      background: rgba(12, 16, 24, 0.88) !important;
      border: 1px solid rgba(212, 166, 74, 0.35) !important;
      border-radius: 6px !important;
    }
  </style>
</head>
<body>
  <main>
    <h1>{{safeName}} — Desktop client (Windows x64)</h1>
    <p class="sub">Server: <code>{{safeHost}}:{{port}}</code></p>{{macosNoteHtml}}
{{actionsHtml}}
    <div class="box">
      <h2>English</h2>
      <ol>
        <li>Download and extract <code>HNMO-client.zip</code> to a writable folder (e.g. <code>Documents\HNMO-client</code>).</li>
        <li>Download <code>hnmo-server.json</code> and drop it next to <code>HNMO Launcher.exe</code>.</li>
        <li>Open <code>HNMO Launcher.exe</code> and click <strong>Play</strong>.</li>
      </ol>
    </div>
    <div class="box">
      <h2>Tiếng Việt</h2>
      <ol>
        <li>Tải và giải nén <code>HNMO-client.zip</code> vào thư mục có quyền ghi (ví dụ <code>Documents\HNMO-client</code>).</li>
        <li>Tải file <code>hnmo-server.json</code> và đặt cạnh file <code>HNMO Launcher.exe</code>.</li>
        <li>Mở <code>HNMO Launcher.exe</code> và bấm <strong>Play</strong>.</li>
      </ol>
    </div>
    <a class="back" href="/home.html">← Back to home / Quay lại trang chủ</a>
    <footer id="hnmo-dev-credit" class="hnmo-dev-credit" style="display:block;visibility:visible;opacity:1;margin-top:18px;padding:6px 10px;font:500 12px/1.5 system-ui,-apple-system,&quot;Segoe UI&quot;,sans-serif;text-align:center;color:#eef1f7;background:rgba(12,16,24,0.88);border:1px solid rgba(212,166,74,0.35);border-radius:6px;">Powered by HNMO, developed by HenryN · Vận hành bởi HNMO, phát triển bởi HenryN</footer>
  </main>
</body>
</html>
""";
    }
}
