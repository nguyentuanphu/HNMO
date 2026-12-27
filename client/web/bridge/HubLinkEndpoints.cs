// <copyright file="HubLinkEndpoints.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;

/// <summary>
/// Maps host-only localhost endpoints under <c>/api/control/hub-link/*</c> for linking, polling,
/// refreshing, checking offline status, and safely unlinking the HNMO Hub account.
/// </summary>
internal static class HubLinkEndpoints
{
    /// <summary>Maps all <c>/api/control/hub-link/*</c> endpoints protected by <see cref="HostOnly.HasHostToken"/>.</summary>
    /// <param name="app">Bridge <see cref="WebApplication"/>.</param>
    /// <param name="options">Launcher options carrying <see cref="LauncherOptions.HostSetupToken"/>.</param>
    /// <param name="hubLinkService">Host-link coordination service.</param>
    public static void Map(WebApplication app, LauncherOptions options, HubLinkService hubLinkService)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(hubLinkService);

        app.MapGet("/api/control/hub-link/status", async (HttpContext context) =>
        {
            if (!HostOnly.HasHostToken(context, options.HostSetupToken))
            {
                await Results.StatusCode(StatusCodes.Status403Forbidden).ExecuteAsync(context).ConfigureAwait(false);
                return;
            }

            var status = await hubLinkService.GetStatusAndSyncFolderIfOnlineAsync(context.RequestAborted).ConfigureAwait(false);
            await Results.Json(new
            {
                ok = true,
                isLinked = status.IsLinked,
                maskedEmail = status.MaskedEmail,
                accountId = status.AccountId,
                authMethods = status.AuthMethods,
                linkedAtUtc = status.LinkedAtUtc,
                folderMismatchWarning = status.FolderMismatchWarning,
                reason = status.Reason,
            }).ExecuteAsync(context).ConfigureAwait(false);
        });

        app.MapPost("/api/control/hub-link/start", async (HttpContext context) =>
        {
            if (!HostOnly.HasHostToken(context, options.HostSetupToken))
            {
                await Results.StatusCode(StatusCodes.Status403Forbidden).ExecuteAsync(context).ConfigureAwait(false);
                return;
            }

            var res = await hubLinkService.StartAsync(context.RequestAborted).ConfigureAwait(false);
            await Results.Json(res.Body, statusCode: res.StatusCode).ExecuteAsync(context).ConfigureAwait(false);
        });

        app.MapPost("/api/control/hub-link/poll", (HttpContext context) =>
            HandlePollAsync(context, options, hubLinkService));

        app.MapPost("/api/control/hub-link/refresh", async (HttpContext context) =>
        {
            if (!HostOnly.HasHostToken(context, options.HostSetupToken))
            {
                await Results.StatusCode(StatusCodes.Status403Forbidden).ExecuteAsync(context).ConfigureAwait(false);
                return;
            }

            var res = await hubLinkService.RefreshAsync(context.RequestAborted).ConfigureAwait(false);
            await Results.Json(res.Body, statusCode: res.StatusCode).ExecuteAsync(context).ConfigureAwait(false);
        });

        app.MapPost("/api/control/hub-link/unlink", async (HttpContext context) =>
        {
            if (!HostOnly.HasHostToken(context, options.HostSetupToken))
            {
                await Results.StatusCode(StatusCodes.Status403Forbidden).ExecuteAsync(context).ConfigureAwait(false);
                return;
            }

            var res = await hubLinkService.UnlinkAsync(context.RequestAborted).ConfigureAwait(false);
            await Results.Json(res.Body, statusCode: res.StatusCode).ExecuteAsync(context).ConfigureAwait(false);
        });

        app.MapGet("/auth/callback", (HttpContext context) =>
            HandleCallbackAsync(context, hubLinkService));
    }

    private const string CallbackCleanupScript = "if(window.location.search||window.location.hash){try{window.history.replaceState(null,\"\",window.location.pathname);}catch(e){}}";

    private static readonly string CallbackCleanupScriptSha256 =
        Convert.ToBase64String(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(CallbackCleanupScript)));

    private static async Task HandleCallbackAsync(HttpContext context, HubLinkService hubLinkService)
    {
        if (!HostOnly.IsHostBrowserCallbackRequest(context))
        {
            await Results.StatusCode(StatusCodes.Status403Forbidden).ExecuteAsync(context).ConfigureAwait(false);
            return;
        }

        // Read state solely from this program's own link session; never display, log, or persist URL parameters.
        var outcome = hubLinkService.GetCallbackState(context.Request.Query["state"].ToString());
        var isVietnamese = PrefersVietnamese(context);

        context.Response.Headers.CacheControl = "no-store";
        context.Response.Headers.Pragma = "no-cache";
        context.Response.Headers["Referrer-Policy"] = "no-referrer";
        context.Response.Headers["X-Content-Type-Options"] = "nosniff";
        context.Response.Headers["X-Frame-Options"] = "DENY";
        context.Response.Headers.Vary = "Accept-Language";
        context.Response.Headers.ContentSecurityPolicy =
            $"default-src 'none'; style-src 'unsafe-inline'; script-src 'sha256-{CallbackCleanupScriptSha256}'; frame-ancestors 'none'; base-uri 'none'";

        var html = BuildCallbackHtml(outcome, isVietnamese);
        await Results.Content(html, "text/html; charset=utf-8").ExecuteAsync(context).ConfigureAwait(false);
    }

    private static bool PrefersVietnamese(HttpContext context)
    {
        var languages = context.Request.GetTypedHeaders().AcceptLanguage;
        if (languages is null || languages.Count == 0)
        {
            return false;
        }

        string? best = null;
        double bestQuality = -1;
        foreach (var lang in languages)
        {
            var quality = lang.Quality ?? 1.0;
            if (quality <= 0)
            {
                continue;
            }

            if (quality > bestQuality)
            {
                bestQuality = quality;
                best = lang.Value.Value;
            }
        }

        return best is not null
            && (string.Equals(best, "vi", StringComparison.OrdinalIgnoreCase)
                || best.StartsWith("vi-", StringComparison.OrdinalIgnoreCase));
    }

    private static string BuildCallbackHtml(HubLinkService.HubLinkCallbackState outcome, bool isVietnamese)
    {
        var (title, body) = (outcome, isVietnamese) switch
        {
            (HubLinkService.HubLinkCallbackState.Linked, false) => (
                "Server linked",
                "The server is linked. You can close this page and go back to HNMO."),
            (HubLinkService.HubLinkCallbackState.Linked, true) => (
                "Đã liên kết server",
                "Server đã được liên kết. Bạn có thể đóng trang này và quay lại HNMO."),
            (HubLinkService.HubLinkCallbackState.Pending, false) => (
                "Link not confirmed yet",
                "This link is not confirmed yet. Go back to HNMO to finish linking."),
            (HubLinkService.HubLinkCallbackState.Pending, true) => (
                "Chưa xác nhận liên kết",
                "Liên kết này chưa được xác nhận. Hãy quay lại HNMO để hoàn tất."),
            (HubLinkService.HubLinkCallbackState.Refused, false) => (
                "Link refused",
                "This server link request was refused. Go back to HNMO."),
            (HubLinkService.HubLinkCallbackState.Refused, true) => (
                "Liên kết bị từ chối",
                "Yêu cầu liên kết server đã bị từ chối. Hãy quay lại HNMO."),
            (_, false) => (
                "Return to HNMO",
                "You can close this page and go back to HNMO."),
            (_, true) => (
                "Quay lại HNMO",
                "Bạn có thể đóng trang này và quay lại HNMO."),
        };

        var langAttr = isVietnamese ? "vi" : "en";
        var encodedTitle = EncodeHtmlText(title);
        var encodedBody = EncodeHtmlText(body);
        return $$"""
            <!doctype html>
            <html lang="{{langAttr}}">
            <head>
              <meta charset="utf-8">
              <meta name="viewport" content="width=device-width, initial-scale=1">
              <meta name="referrer" content="no-referrer">
              <title>{{encodedTitle}}</title>
              <style>
                body { margin: 0; font-family: system-ui, -apple-system, sans-serif; background: #121216; color: #f1f1f4; display: grid; place-items: center; min-height: 100vh; padding: 24px; }
                main { max-width: 440px; padding: 24px 28px; border: 1px solid #2b2b34; border-radius: 10px; background: #1a1a20; }
                h1 { margin: 0 0 10px; font-size: 20px; }
                p { margin: 0; line-height: 1.5; color: #c9c9d4; }
              </style>
            </head>
            <body>
              <main>
                <h1>{{encodedTitle}}</h1>
                <p>{{encodedBody}}</p>
              </main>
              <script>{{CallbackCleanupScript}}</script>
            </body>
            </html>
            """;
    }

    private static async Task HandlePollAsync(HttpContext context, LauncherOptions options, HubLinkService hubLinkService)
    {
        if (!HostOnly.HasHostToken(context, options.HostSetupToken))
        {
            await Results.StatusCode(StatusCodes.Status403Forbidden).ExecuteAsync(context).ConfigureAwait(false);
            return;
        }

        var sessionId = context.Request.Query["sessionId"].ToString();
        if (string.IsNullOrWhiteSpace(sessionId) && context.Request.ContentLength is > 0)
        {
            try
            {
                var node = await JsonNode.ParseAsync(context.Request.Body, cancellationToken: context.RequestAborted).ConfigureAwait(false);
                sessionId = node?["sessionId"]?.GetValue<string>() ?? string.Empty;
            }
            catch
            {
            }
        }

        var res = await hubLinkService.PollAsync(sessionId, context.RequestAborted).ConfigureAwait(false);
        await Results.Json(res.Body, statusCode: res.StatusCode).ExecuteAsync(context).ConfigureAwait(false);
    }

    private static string EncodeHtmlText(string value)
        => value
            .Replace("&", "&amp;", StringComparison.Ordinal)
            .Replace("<", "&lt;", StringComparison.Ordinal)
            .Replace(">", "&gt;", StringComparison.Ordinal)
            .Replace("\"", "&quot;", StringComparison.Ordinal)
            .Replace("'", "&#39;", StringComparison.Ordinal);
}
