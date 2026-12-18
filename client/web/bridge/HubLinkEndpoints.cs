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

        app.MapPost("/api/control/hub-link/complete", (HttpContext context) =>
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
}
