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

    public static string RenderHtml(string gameName, string host, int port, string clientUrl)
    {
        var safeName = WebUtility.HtmlEncode(string.IsNullOrWhiteSpace(gameName) ? "HenryN Mu Online" : gameName);
        var safeHost = WebUtility.HtmlEncode(SanitizeHost(host));
        var safeUrl = WebUtility.HtmlEncode(clientUrl);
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
    <p class="sub">Server: <code>{{safeHost}}:{{port}}</code></p>
    <div class="actions">
      <a class="btn primary" href="{{safeUrl}}" rel="noopener">Download HNMO-client.zip</a>
      <a class="btn secondary" href="/download/hnmo-server.json" download="hnmo-server.json">Download hnmo-server.json</a>
    </div>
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
