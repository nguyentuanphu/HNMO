// <copyright file="HostSetupEndpoints.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Auth;

using System.IO;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using HNMO.Interfaces;
using HNMO.Persistence.AdminAuth;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

/// <summary>
/// The endpoints the host's launcher uses to make the first host account and to reset a lost password. Not for
/// browsers: they answer only to a program on this computer (no forwarding headers, not through the website, no
/// browser origin), and the launcher's secret (<see cref="TokenVariableName"/>) must match when one is configured.
/// </summary>
public static class HostSetupEndpoints
{
    /// <summary>The environment variable which carries the launcher's secret to the admin panel.</summary>
    public const string TokenVariableName = "HNMO_HOST_SETUP_TOKEN";

    /// <summary>The header which carries the secret.</summary>
    public const string TokenHeaderName = "X-HNMO-Host-Token";

    /// <summary>The path of the state and of the account creation.</summary>
    public const string FirstAccountPath = "/api/host-setup/first-account";

    /// <summary>The path of the password reset.</summary>
    public const string ResetPasswordPath = "/api/host-setup/reset-password";

    /// <summary>The path of the launcher's host update notice (countdown, saving the players, log line).</summary>
    public const string UpdateNoticePath = "/api/host-setup/update-notice";

    /// <summary>The path of this program's endpoint snapshot (the web bridge on this computer only).</summary>
    public const string EndpointsPath = "/api/internal/endpoints";

    /// <summary>The path of this season's measured figures for the launcher's season panel.</summary>
    public const string HostWindowDiagnosticsPath = "/api/internal/host-window/diagnostics";

    /// <summary>The path of the browser loopback host-claim endpoint.</summary>
    public const string BrowserClaimPath = "/api/host-setup/claim";

    /// <summary>The path of the browser loopback first-run status endpoint.</summary>
    public const string BrowserStatusPath = "/api/host-setup/browser-status";

    /// <summary>The path of the browser loopback first host account creation endpoint.</summary>
    public const string BrowserFirstAccountPath = "/api/host-setup/browser-first-account";

    /// <summary>The path which opens the web game as the host, from the test tools page (i230).</summary>
    public const string PlayAsHostPath = "/api/test-tools/play";

    /// <summary>Loopback launcher endpoint issuing a one-time short-lived sign-in code for the embedded setup view.</summary>
    public const string EmbeddedCodeIssuePath = "/api/host-setup/embedded-code";

    /// <summary>Loopback embedded setup endpoint redeeming a one-time short-lived sign-in code.</summary>
    public const string EmbeddedCodeRedeemPath = "/api/host-setup/embedded-redeem";

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, DateTimeOffset> EmbeddedSignInCodes = new(StringComparer.Ordinal);

    private const int MaxBrowserBodyBytes = 8 * 1024;

    /// <summary>
    /// Maps the endpoints.
    /// </summary>
    /// <param name="endpoints">The endpoint route builder.</param>
    /// <returns>The same builder.</returns>
    public static IEndpointRouteBuilder MapHostSetupEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet(PlayAsHostPath, PlayAsHost).RequireAuthorization(AdminPolicies.Administrator);
        endpoints.MapPost(
                EmbeddedCodeIssuePath,
                async (HttpContext context, FirstHostAccountService service, IAdminUserRepository users) =>
                {
                    context.Response.Headers.CacheControl = "no-store";
                    if (!IsAllowedCaller(context, tokenRequired: true))
                    {
                        return Results.StatusCode(StatusCodes.Status403Forbidden);
                    }

                    var state = await service.GetStateAsync(context.RequestAborted).ConfigureAwait(false);
                    if (!state.DatabaseReady || state.NeedsFirstAccount)
                    {
                        return Results.StatusCode(StatusCodes.Status409Conflict);
                    }

                    var hostAdmin = await ResolvePinnedHostAdminAsync(users, context.RequestAborted).ConfigureAwait(false);
                    if (hostAdmin is null)
                    {
                        return Results.StatusCode(StatusCodes.Status403Forbidden);
                    }

                    if (hostAdmin.IsTwoFactorEnabled)
                    {
                        return Results.Json(new { requiresTwoFactor = true }, statusCode: StatusCodes.Status409Conflict);
                    }

                    var now = DateTimeOffset.UtcNow;
                    foreach (var kv in EmbeddedSignInCodes)
                    {
                        if (kv.Value <= now)
                        {
                            EmbeddedSignInCodes.TryRemove(kv.Key, out _);
                        }
                    }

                    if (EmbeddedSignInCodes.Count >= 32)
                    {
                        return Results.StatusCode(StatusCodes.Status429TooManyRequests);
                    }

                    var rawBytes = RandomNumberGenerator.GetBytes(32);
                    var code = Convert.ToBase64String(rawBytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
                    var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(code)));
                    EmbeddedSignInCodes[hash] = now.AddSeconds(60);
                    return Results.Json(new { code });
                })
            .AllowAnonymous()
            .DisableAntiforgery();

        endpoints.MapGet(
                EmbeddedCodeRedeemPath,
                async (HttpContext context, IAdminUserRepository users, string? code = null, string? next = null) =>
                {
                    context.Response.Headers.CacheControl = "no-store";
                    if (!HostComputerRequest.IsFromHostComputer(context)
                        || WebsitePrefixMiddleware.IsThroughWebsite(context.Request)
                        || string.IsNullOrWhiteSpace(code))
                    {
                        return Results.StatusCode(StatusCodes.Status403Forbidden);
                    }

                    var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(code.Trim())));
                    if (!EmbeddedSignInCodes.TryRemove(hash, out var expiresAt) || DateTimeOffset.UtcNow > expiresAt)
                    {
                        return Results.StatusCode(StatusCodes.Status403Forbidden);
                    }

                    var admin = await ResolvePinnedHostAdminAsync(users, context.RequestAborted).ConfigureAwait(false);
                    if (admin is null || admin.IsTwoFactorEnabled)
                    {
                        return Results.StatusCode(StatusCodes.Status403Forbidden);
                    }

                    await context.SignInAsync(
                        CookieAuthenticationDefaults.AuthenticationScheme,
                        CreateAutoSignInPrincipal(admin),
                        new AuthenticationProperties { IsPersistent = false }).ConfigureAwait(false);

                    var target = !string.IsNullOrWhiteSpace(next)
                        && next.StartsWith('/')
                        && !next.StartsWith("//", StringComparison.Ordinal)
                        && !next.StartsWith("/\\", StringComparison.Ordinal)
                        ? next
                        : "/finish-setup";
                    return Results.Redirect(target);
                })
            .AllowAnonymous();
        endpoints.MapPost(
                BrowserClaimPath,
                (HttpContext context) =>
                {
                    context.Response.Headers.CacheControl = "no-store";
                    if (!HostSetupBrowserGuard.HasValidHostToken(context, allowCookie: false))
                    {
                        return Results.StatusCode(StatusCodes.Status403Forbidden);
                    }

                    var expected = Environment.GetEnvironmentVariable(TokenVariableName)!;
                    HostSetupBrowserGuard.IssueHostCookie(context, expected);
                    return Results.Ok(new { ok = true });
                })
            .AllowAnonymous()
            .DisableAntiforgery();

        endpoints.MapGet(
                BrowserStatusPath,
                async (HttpContext context, FirstHostAccountService service) =>
                {
                    context.Response.Headers.CacheControl = "no-store";
                    if (!HostSetupBrowserGuard.HasValidHostToken(context, allowCookie: true))
                    {
                        return Results.StatusCode(StatusCodes.Status403Forbidden);
                    }

                    var saveDir = HostAccountReadyMarker.ResolveSaveDir(context.RequestServices);
                    var state = await service.GetStateAsync(context.RequestAborted).ConfigureAwait(false);
                    var ready = HostAccountReadyMarker.IsReady(saveDir);
                    if (!ready && state.DatabaseReady && !state.NeedsFirstAccount)
                    {
                        // 1.0.7 -> 1.0.8 upgrade: record existing account once so future starts go straight to /login.
                        var logger = context.RequestServices.GetService(typeof(Microsoft.Extensions.Logging.ILoggerFactory)) is Microsoft.Extensions.Logging.ILoggerFactory lf
                            ? lf.CreateLogger(nameof(HostSetupEndpoints))
                            : null;
                        HostAccountReadyMarker.EnsureWrittenIfMissing(saveDir, logger);
                        ready = HostAccountReadyMarker.IsReady(saveDir);
                    }

                    return Results.Json(new
                    {
                        databaseReady = state.DatabaseReady,
                        needsFirstAccount = !ready && state.NeedsFirstAccount,
                        hostAccountReady = ready,
                    });
                })
            .AllowAnonymous();

        endpoints.MapPost(
                BrowserFirstAccountPath,
                async (HttpContext context, FirstHostAccountService service, IAdminUserRepository users) =>
                    await HandleBrowserFirstAccountAsync(context, service, users).ConfigureAwait(false))
            .AllowAnonymous()
            .DisableAntiforgery();
        endpoints.MapGet(
                FirstAccountPath,
                async (HttpContext context, FirstHostAccountService service) =>
                {
                    if (!IsAllowedCaller(context, tokenRequired: false))
                    {
                        return Results.StatusCode(StatusCodes.Status403Forbidden);
                    }

                    var state = await service.GetStateAsync(context.RequestAborted).ConfigureAwait(false);
                    return Results.Json(new { databaseReady = state.DatabaseReady, needsFirstAccount = state.NeedsFirstAccount });
                })
            .AllowAnonymous();

        endpoints.MapPost(
                FirstAccountPath,
                async (HttpContext context, FirstAccountRequest request, FirstHostAccountService service)
                    => await HandleFirstAccountAsync(context, request, service).ConfigureAwait(false))
            .AllowAnonymous()
            .DisableAntiforgery();

        endpoints.MapGet(
                "/api/host-setup/auto-signin",
                async (HttpContext context, string? token, FirstHostAccountService service, IAdminUserRepository users) =>
                {
                    if (!HostComputerRequest.IsFromHostComputer(context) || WebsitePrefixMiddleware.IsThroughWebsite(context.Request))
                    {
                        return Results.StatusCode(StatusCodes.Status403Forbidden);
                    }

                    if (!service.TryConsumeOneTimeSignInToken(token, out var loginName))
                    {
                        return Results.Redirect("/login");
                    }

                    var user = await users.GetByNormalizedLoginNameAsync(loginName.Trim().ToUpperInvariant(), context.RequestAborted).ConfigureAwait(false);
                    if (user is null)
                    {
                        return Results.Redirect("/login");
                    }

                    await context.SignInAsync(
                        CookieAuthenticationDefaults.AuthenticationScheme,
                        CreateAutoSignInPrincipal(user),
                        new AuthenticationProperties { IsPersistent = true }).ConfigureAwait(false);
                    var wizardService = context.RequestServices.GetService(typeof(ISetupWizardService)) as ISetupWizardService;
                    // Owner rule (21 Dec): auto-open the 5-step /finish-setup wizard once after the first host account is created (with Skip).
                    return Results.Redirect(GetRedirectAfterAutoSignIn(wizardService));
                })
            .AllowAnonymous();

        endpoints.MapPost(
                ResetPasswordPath,
                async (HttpContext context, ResetPasswordRequest request, FirstHostAccountService service) =>
                {
                    if (!IsAllowedCaller(context, tokenRequired: true))
                    {
                        return Results.StatusCode(StatusCodes.Status403Forbidden);
                    }

                    var status = await service.ResetPasswordAsync(request.Name, request.Password, request.Confirmation, context.RequestAborted).ConfigureAwait(false);
                    return ToResult(status);
                })
            .AllowAnonymous()
            .DisableAntiforgery();

        endpoints.MapPost(
                AdminPanelEdgeProtection.ShutdownPath,
                async (HttpContext context, Microsoft.Extensions.Hosting.IHostApplicationLifetime lifetime) =>
                {
                    if (!AdminPanelEdgeProtection.IsAuthorizedLauncherShutdownCaller(context))
                    {
                        return Results.StatusCode(StatusCodes.Status403Forbidden);
                    }

                    var (saved, saveError) = await SaveAllPlayersAsync(context).ConfigureAwait(false);
                    if (saveError is not null)
                    {
                        return Results.Json(new { ok = false, saved, error = saveError }, statusCode: StatusCodes.Status500InternalServerError);
                    }

                    if (context.Request.Headers.ContainsKey(AdminPanelEdgeProtection.StartsAgainHeader))
                    {
                        HNMO.GameLogic.FolderSeat.KeepForRestart();
                    }

                    lifetime.StopApplication();
                    return Results.Ok(new { ok = true, saved });
                })
            .AllowAnonymous()
            .DisableAntiforgery();

        endpoints.MapPost(
                AdminPanelEdgeProtection.SavePlayersPath,
                async (HttpContext context) =>
                {
                    if (!AdminPanelEdgeProtection.IsAuthorizedLauncherShutdownCaller(context))
                    {
                        return Results.StatusCode(StatusCodes.Status403Forbidden);
                    }

                    var (saved, saveError) = await SaveAllPlayersAsync(context).ConfigureAwait(false);
                    if (saveError is not null)
                    {
                        return Results.Json(new { ok = false, saved, error = saveError }, statusCode: StatusCodes.Status500InternalServerError);
                    }

                    return Results.Ok(new { ok = true, saved });
                })
            .AllowAnonymous()
            .DisableAntiforgery();

        endpoints.MapGet(
                AdminPanelEdgeProtection.HealthPath,
                (HttpContext context) =>
                {
                    if (!AdminPanelEdgeProtection.IsAuthorizedLauncherShutdownCaller(context))
                    {
                        return Results.StatusCode(StatusCodes.Status403Forbidden);
                    }

                    context.Response.Headers.CacheControl = "no-store";
                    return Results.Ok(new { ok = true, realm = HNMO.Interfaces.HnmoSeasonInstance.Current });
                })
            .AllowAnonymous();

        // The endpoints of this program (this Realm) as they really are: role, ports, advertised port, bridge listener and
        // the state of each bind (finding 3 of the bridge readiness audit). For the web bridge on this computer only:
        // never through the website, never from a browser, with the launcher's secret when it set one.
        endpoints.MapGet(
                EndpointsPath,
                (HttpContext context) =>
                {
                    if (!IsAllowedCaller(context, tokenRequired: false))
                    {
                        return Results.StatusCode(StatusCodes.Status403Forbidden);
                    }

                    context.Response.Headers.CacheControl = "no-store";
                    return Results.Json(new
                    {
                        realm = HNMO.Interfaces.HnmoSeasonInstance.Current,
                        processId = Environment.ProcessId,
                        processStartedUtc = HNMO.Network.EndpointRegistry.ProcessStartedUtc,
                        bridgePortOffset = HNMO.Network.ProxyHeader.BridgePortOffset,
                        bridgePortOffsetError = HNMO.Network.ProxyHeader.BridgePortOffsetError,
                        endpoints = HNMO.Network.EndpointRegistry.Snapshot().Select(e => new
                        {
                            role = e.Role,
                            serverId = e.ServerId,
                            clientVariant = e.ClientVariant,
                            primaryBindAddress = e.PrimaryBindAddress,
                            primaryPort = e.PrimaryPort,
                            primaryState = e.PrimaryState.ToString(),
                            primaryError = e.PrimaryError,
                            advertisedHost = e.AdvertisedHost,
                            advertisedPort = e.AdvertisedPort,
                            bridgeBindAddress = e.BridgeBindAddress,
                            bridgePort = e.BridgePort,
                            bridgeState = e.BridgeState.ToString(),
                            bridgeError = e.BridgeError,
                            bridgeAttempts = e.BridgeAttempts,
                            bridgeBoundUtc = e.BridgeBoundUtc,
                        }),
                    });
                })
            .AllowAnonymous();

        // The host update flow of the launcher (owner, 12 Dec 2026): the in-game countdown before an update restart (EN/VI,
        // each player in the player's language), saving every player, and a line in the activity log for each step. For
        // the launcher on this computer only, with its secret.
        endpoints.MapPost(
                UpdateNoticePath,
                async (HttpContext context, UpdateNoticeRequest request) =>
                {
                    if (!IsAllowedCaller(context, tokenRequired: true))
                    {
                        return Results.StatusCode(StatusCodes.Status403Forbidden);
                    }

                    var servers = context.RequestServices.GetService(typeof(IDictionary<int, HNMO.Interfaces.IGameServer>)) as IDictionary<int, HNMO.Interfaces.IGameServer>;
                    var (players, saved, _) = await RunUpdateNoticeAsync(servers?.Values ?? [], request).ConfigureAwait(false);
                    return Results.Json(new { players, saved });
                })
            .AllowAnonymous()
            .DisableAntiforgery();

        endpoints.MapGet(
                "/api/internal/host-window/snapshot",
                async (HttpContext context) =>
                {
                    if (!IsAllowedCaller(context, tokenRequired: true))
                    {
                        return Results.StatusCode(StatusCodes.Status403Forbidden);
                    }

                    var servers = context.RequestServices.GetService(typeof(IDictionary<int, HNMO.Interfaces.IGameServer>)) as IDictionary<int, HNMO.Interfaces.IGameServer>;
                    var players = new List<object>();
                    var totalOnline = 0;
                    if (servers is not null)
                    {
                        foreach (var server in servers.Values)
                        {
                            totalOnline += server.CurrentConnections;
                            if (server is HNMO.GameLogic.IGameServerContextProvider provider)
                            {
                                foreach (var p in await provider.Context.GetPlayersAsync().ConfigureAwait(false))
                                {
                                    if (p is not HNMO.GameLogic.Offline.OfflinePlayer && p.Account?.LoginName is { } login)
                                    {
                                        players.Add(new
                                        {
                                            name = p.Name,
                                            account = login,
                                            map = p.CurrentMap?.Definition?.Name.ToString() ?? p.CurrentMap?.MapId.ToString() ?? "—",
                                            serverId = server.Id,
                                            season = HNMO.Interfaces.HnmoSeasonInstance.Current,
                                        });
                                    }
                                }
                            }
                        }
                    }

                    var hostSettings = HNMO.Interfaces.HostSettingsStore.TryLoad(HNMO.Interfaces.HostSettingsStore.ResolveDefaultPath(AppContext.BaseDirectory));
                    var tz = HNMO.Interfaces.HostSettings.ResolveTimeZone(hostSettings?.TimeZoneId);
                    var utcNow = DateTimeOffset.UtcNow;
                    var nowLocal = TimeZoneInfo.ConvertTime(utcNow, tz);
                    var uptimeSeconds = Math.Max(0, (int)(DateTime.UtcNow - HNMO.Network.EndpointRegistry.ProcessStartedUtc).TotalSeconds);
                    var toggleState = HNMO.GameLogic.PlugIns.HostWindowRuntimeState.Load(ResolveHostWindowStateFile(context));
                    var developerMachineExempt = HNMO.GameLogic.DeveloperHub.IsDeveloperMachineExempt();

                    return Results.Json(new
                    {
                        realm = HNMO.Interfaces.HnmoSeasonInstance.Current,
                        onlineCount = Math.Max(totalOnline, players.Count),
                        uptimeSeconds,
                        serverTime = nowLocal.ToString("HH:mm:ss"),
                        timeZone = FormatCurrentTimeZoneLabel(tz, utcNow),
                        players,
                        maintenanceMode = toggleState.MaintenanceMode,
                        weekendBoost = toggleState.WeekendBoost,
                        developerMachineExempt,
                    });
                })
            .AllowAnonymous()
            .DisableAntiforgery();

        endpoints.MapGet(
                HostWindowDiagnosticsPath,
                async (HttpContext context) =>
                {
                    if (!IsAllowedCaller(context, tokenRequired: true))
                    {
                        return Results.StatusCode(StatusCodes.Status403Forbidden);
                    }

                    var servers = context.RequestServices.GetService(typeof(IDictionary<int, HNMO.Interfaces.IGameServer>)) as IDictionary<int, HNMO.Interfaces.IGameServer>;
                    var measured = await SeasonDiagnostics.MeasureAsync(servers?.Values ?? [], context.RequestAborted).ConfigureAwait(false);
                    return Results.Json(new
                    {
                        realm = measured.Realm,
                        players = measured.Players,
                        offlinePlayers = measured.OfflinePlayers,
                        bots = measured.Bots,
                        activeMaps = measured.ActiveMaps,
                        cpuPercent = measured.CpuPercent,
                        ramMb = measured.RamMb,
                    });
                })
            .AllowAnonymous()
            .DisableAntiforgery();

        endpoints.MapPost(
                "/api/internal/host-window/message",
                async (HttpContext context, HostWindowMessageRequest request) =>
                {
                    if (!IsAllowedCaller(context, tokenRequired: true))
                    {
                        return Results.StatusCode(StatusCodes.Status403Forbidden);
                    }

                    var trimmed = (request.Message ?? string.Empty).Trim();
                    if (trimmed.Length == 0)
                    {
                        return Results.BadRequest(new { error = "Message cannot be empty." });
                    }

                    if (trimmed.Length > 160)
                    {
                        trimmed = trimmed[..160];
                    }

                    var gameName = "HNMO";
                    var notice = $"[{gameName}] {trimmed}";

                    var servers = context.RequestServices.GetService(typeof(IDictionary<int, HNMO.Interfaces.IGameServer>)) as IDictionary<int, HNMO.Interfaces.IGameServer>;
                    var sentServers = 0;
                    if (servers is not null)
                    {
                        foreach (var server in servers.Values)
                        {
                            if (!string.IsNullOrWhiteSpace(request.PlayerName) && server is HNMO.GameLogic.IGameServerContextProvider provider)
                            {
                                var target = (await provider.Context.GetPlayersAsync().ConfigureAwait(false))
                                    .FirstOrDefault(p => string.Equals(p.Name, request.PlayerName.Trim(), StringComparison.OrdinalIgnoreCase));
                                if (target?.ViewPlugIns.GetPlugIn<HNMO.GameLogic.Views.IShowMessagePlugIn>() is { } view)
                                {
                                    await view.ShowMessageAsync(notice, HNMO.Interfaces.MessageType.BlueNormal).ConfigureAwait(false);
                                    sentServers++;
                                }
                            }
                            else
                            {
                                await server.SendGlobalMessageAsync(notice, HNMO.Interfaces.MessageType.GoldenCenter).ConfigureAwait(false);
                                sentServers++;
                            }
                        }
                    }

                    HNMO.GameLogic.PlugIns.ActivityLog.ActivityLogPlugIn.RecordExternal(new HNMO.GameLogic.PlugIns.ActivityLog.ActivityLogEntry
                    {
                        Id = $"host-msg-{Guid.NewGuid():N}",
                        TimestampUtc = DateTime.UtcNow,
                        Kind = HNMO.GameLogic.PlugIns.ActivityLog.ActivityKind.Administration,
                        Account = "host",
                        Details = string.IsNullOrWhiteSpace(request.PlayerName)
                            ? $"Host notice to all: {notice}"
                            : $"Host message to {request.PlayerName.Trim()}: {notice}",
                    });

                    return Results.Ok(new { ok = true, sentServers, notice });
                })
            .AllowAnonymous()
            .DisableAntiforgery();

        endpoints.MapPost(
                "/api/internal/host-window/kick",
                async (HttpContext context, HostWindowKickRequest request) =>
                {
                    if (!IsAllowedCaller(context, tokenRequired: true))
                    {
                        return Results.StatusCode(StatusCodes.Status403Forbidden);
                    }

                    var playerName = (request.PlayerName ?? string.Empty).Trim();
                    if (playerName.Length == 0)
                    {
                        return Results.BadRequest(new { error = "Player name is required." });
                    }

                    var servers = context.RequestServices.GetService(typeof(IDictionary<int, HNMO.Interfaces.IGameServer>)) as IDictionary<int, HNMO.Interfaces.IGameServer>;
                    var kicked = false;
                    if (servers is not null)
                    {
                        foreach (var server in servers.Values)
                        {
                            if (await server.DisconnectPlayerAsync(playerName).ConfigureAwait(false))
                            {
                                kicked = true;
                            }
                        }
                    }

                    HNMO.GameLogic.PlugIns.ActivityLog.ActivityLogPlugIn.RecordExternal(new HNMO.GameLogic.PlugIns.ActivityLog.ActivityLogEntry
                    {
                        Id = $"host-kick-{Guid.NewGuid():N}",
                        TimestampUtc = DateTime.UtcNow,
                        Kind = HNMO.GameLogic.PlugIns.ActivityLog.ActivityKind.Administration,
                        Account = "host",
                        Details = $"Host kicked player '{playerName}' (disconnected={kicked}).",
                    });

                    return Results.Ok(new { ok = true, kicked });
                })
            .AllowAnonymous()
            .DisableAntiforgery();

        endpoints.MapPost(
                "/api/internal/host-window/maintenance",
                (HttpContext context, HostWindowToggleRequest request) =>
                {
                    if (!IsAllowedCaller(context, tokenRequired: true))
                    {
                        return Results.StatusCode(StatusCodes.Status403Forbidden);
                    }

                    var updated = SetMaintenanceMode(request.Enabled, ResolveHostWindowStateFile(context), ResolveActivityLogFile(context));
                    return Results.Ok(new { ok = true, enabled = updated.MaintenanceMode });
                })
            .AllowAnonymous()
            .DisableAntiforgery();

        endpoints.MapPost(
                "/api/internal/host-window/weekend-boost",
                (HttpContext context, HostWindowToggleRequest request) =>
                {
                    if (!IsAllowedCaller(context, tokenRequired: true))
                    {
                        return Results.StatusCode(StatusCodes.Status403Forbidden);
                    }

                    var updated = SetWeekendBoost(request.Enabled, ResolveHostWindowStateFile(context), ResolveActivityLogFile(context));
                    return Results.Ok(new { ok = true, enabled = updated.WeekendBoost });
                })
            .AllowAnonymous()
            .DisableAntiforgery();

        return endpoints;
    }

    /// <summary>
    /// Persists and applies the host-window maintenance toggle, recording an activity log entry.
    /// </summary>
    /// <param name="enabled">Desired maintenance mode state.</param>
    /// <param name="stateFile">Optional isolated state file path for tests.</param>
    /// <param name="activityLogFile">Optional isolated activity log file path for tests.</param>
    /// <returns>The updated <see cref="HNMO.GameLogic.PlugIns.HostWindowToggleState"/>.</returns>
    public static HNMO.GameLogic.PlugIns.HostWindowToggleState SetMaintenanceMode(bool enabled, string? stateFile = null, string? activityLogFile = null)
    {
        var updated = HNMO.GameLogic.PlugIns.HostWindowRuntimeState.SetMaintenanceMode(enabled, stateFile);
        HNMO.GameLogic.PlugIns.ActivityLog.ActivityLogPlugIn.RecordExternal(
            new HNMO.GameLogic.PlugIns.ActivityLog.ActivityLogEntry
            {
                Id = $"host-maint-{Guid.NewGuid():N}",
                TimestampUtc = DateTime.UtcNow,
                Kind = HNMO.GameLogic.PlugIns.ActivityLog.ActivityKind.Administration,
                Account = "host",
                Details = $"Host set maintenance mode: {(enabled ? "ON" : "OFF")}.",
            },
            activityLogFile);
        return updated;
    }

    /// <summary>
    /// Persists and applies the host-window weekend 2x EXP boost toggle, recording an activity log entry.
    /// </summary>
    /// <param name="enabled">Desired weekend boost state.</param>
    /// <param name="stateFile">Optional isolated state file path for tests.</param>
    /// <param name="activityLogFile">Optional isolated activity log file path for tests.</param>
    /// <returns>The updated <see cref="HNMO.GameLogic.PlugIns.HostWindowToggleState"/>.</returns>
    public static HNMO.GameLogic.PlugIns.HostWindowToggleState SetWeekendBoost(bool enabled, string? stateFile = null, string? activityLogFile = null)
    {
        var updated = HNMO.GameLogic.PlugIns.HostWindowRuntimeState.SetWeekendBoost(enabled, stateFile);
        HNMO.GameLogic.PlugIns.ActivityLog.ActivityLogPlugIn.RecordExternal(
            new HNMO.GameLogic.PlugIns.ActivityLog.ActivityLogEntry
            {
                Id = $"host-boost-{Guid.NewGuid():N}",
                TimestampUtc = DateTime.UtcNow,
                Kind = HNMO.GameLogic.PlugIns.ActivityLog.ActivityKind.Administration,
                Account = "host",
                Details = $"Host set weekend 2x EXP boost: {(enabled ? "ON" : "OFF")}.",
            },
            activityLogFile);
        return updated;
    }

    /// <summary>
    /// Decides whether the caller is the launcher on this computer.
    /// </summary>
    /// <param name="context">The request.</param>
    /// <param name="tokenRequired">Whether the launcher's secret must be configured (then it must match).</param>
    /// <returns>Whether the request may go on.</returns>
    public static bool IsAllowedCaller(HttpContext context, bool tokenRequired)
    {
        if (!HostComputerRequest.IsFromHostComputer(context) || WebsitePrefixMiddleware.IsThroughWebsite(context.Request))
        {
            return false;
        }

        // A browser always adds these; the launcher (a program) never does. A web page can't use these endpoints.
        if (context.Request.Headers.ContainsKey("Origin") || context.Request.Headers.ContainsKey("Sec-Fetch-Site"))
        {
            return false;
        }

        var expected = Environment.GetEnvironmentVariable(TokenVariableName);
        if (string.IsNullOrEmpty(expected))
        {
            return !tokenRequired;
        }

        var given = context.Request.Headers[TokenHeaderName].ToString();
        return CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(given), Encoding.UTF8.GetBytes(expected));
    }

    /// <summary>
    /// Runs a step of the launcher's host update flow: the in-game notice on every game server (each player in the
    /// player's language), saving every player, and a line in the activity log.
    /// </summary>
    /// <param name="servers">The game servers of this program.</param>
    /// <param name="request">The step.</param>
    /// <param name="activityLogFile">The activity log's store key (tests); the default one otherwise.</param>
    /// <returns>How many players were told and saved, and the activity log line (if any).</returns>
    public static async Task<(int Players, int Saved, string? Logged)> RunUpdateNoticeAsync(IEnumerable<HNMO.Interfaces.IGameServer> servers, UpdateNoticeRequest request, string? activityLogFile = null)
    {
        var list = servers.ToList();
        var players = 0;
        var saved = 0;
        if (request.MinutesLeft is { } minutes and >= 0 and <= 60)
        {
            foreach (var server in list)
            {
                players += await server.SendHostUpdateNoticeAsync(minutes).ConfigureAwait(false);
            }
        }

        if (request.SavePlayers)
        {
            foreach (var server in list)
            {
                saved += await server.SaveAllPlayersAsync().ConfigureAwait(false);
            }
        }

        var text = request.Log is { Length: > 0 } log
            ? log.Length <= 1000 ? log : log[..1000]
            : request.MinutesLeft is { } m and >= 0 and <= 60
                ? $"Restart notice ({m} min) sent to {players} player(s){(request.SavePlayers ? $"; {saved} saved" : string.Empty)}."
                : null;
        if (text is not null)
        {
            HNMO.GameLogic.PlugIns.ActivityLog.ActivityLogPlugIn.RecordExternal(new HNMO.GameLogic.PlugIns.ActivityLog.ActivityLogEntry
            {
                Id = $"host-update-{Guid.NewGuid():N}",
                TimestampUtc = DateTime.UtcNow,
                Kind = HNMO.GameLogic.PlugIns.ActivityLog.ActivityKind.Administration,
                Account = "host",
                Details = $"Host update: {text}",
            },
            activityLogFile);
        }

        return (players, saved, text);
    }

    /// <summary>
    /// Resolves the post-auto-signin destination: opens the 5-step <c>/finish-setup</c> wizard once right after
    /// the first host account is created (when <see cref="SetupWizardChecklistState.ShouldAutoOpenOnFirstRun"/> is set);
    /// otherwise opens the Dashboard (<c>/</c>). Per owner rule (21 Dec), the wizard auto-opens with Skip and does not
    /// re-open once opened, skipped, or completed.
    /// </summary>
    /// <param name="wizardService">Optional setup wizard state service.</param>
    /// <returns>The local redirect URL (<c>/finish-setup</c> or <c>/</c>).</returns>
    internal static string GetRedirectAfterAutoSignIn(ISetupWizardService? wizardService)
        => wizardService?.LoadChecklist().ShouldAutoOpenOnFirstRun == true ? "/finish-setup" : "/";

    /// <summary>
    /// The cookie principal of the one-time sign-in after the first host account: the same claims as a password login
    /// (security stamp included), so the cookie's revalidation (<see cref="AdminPrincipalValidator"/>) keeps it.
    /// </summary>
    /// <param name="user">The new host account.</param>
    /// <returns>The principal.</returns>
    internal static ClaimsPrincipal CreateAutoSignInPrincipal(AdminUser user)
        => new(new ClaimsIdentity(
            AdminLoginService.CreateClaims(user, usedSecondFactor: false),
            CookieAuthenticationDefaults.AuthenticationScheme,
            ClaimTypes.Name,
            ClaimTypes.Role));

    internal static async Task<IResult> HandleFirstAccountAsync(HttpContext context, FirstAccountRequest request, FirstHostAccountService service)
    {
        if (!IsAllowedCaller(context, tokenRequired: false))
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        var isVi = HNMO.Interfaces.HostAgreement.LanguageOf(request.Language) == HNMO.Interfaces.HostAgreement.Vietnamese;
        if (AgreementRefusal(HNMO.Interfaces.HostAgreement.Check(request.DisclaimerAccepted, request.DisclaimerVersion, request.Language), isVi) is { } refusal)
        {
            context.Response.Headers.CacheControl = "no-store";
            return refusal;
        }

        var gameAddress = request.GameAddress?.Trim() ?? string.Empty;
        if (!HNMO.Interfaces.HostSettingsValidator.IsValidGameAddress(gameAddress))
        {
            context.Response.Headers.CacheControl = "no-store";
            return Results.Json(new { status = "InvalidGameAddress" }, statusCode: StatusCodes.Status400BadRequest);
        }

        if (request.GameAddressRefreshSeconds is { } refresh && refresh != 0 && refresh is < 30 or > 86400)
        {
            context.Response.Headers.CacheControl = "no-store";
            return Results.Json(new { status = "InvalidGameAddressRefresh" }, statusCode: StatusCodes.Status400BadRequest);
        }

        var created = await service.CreateFirstBrowserWithWebsiteKeyAsync(
            request.Name,
            request.Email,
            request.Password,
            request.Confirmation,
            context.RequestAborted,
            new HostAgreementRecording(context.RequestServices, request.Language, HNMO.Interfaces.HostAgreementVia.CommandLine, isOpened: false, LoggerOf(context))).ConfigureAwait(false);
        context.Response.Headers.CacheControl = "no-store";
        if (created.Status == HostAccountStatus.Done)
        {
            var settingsPath = HostAccountReadyMarker.ResolveSettingsPath(context.RequestServices);
            var settings = HNMO.Interfaces.HostSettingsStore.LoadOrCreateStrict(settingsPath);
            settings.HostDisclaimerAcceptedAtUtc = DateTimeOffset.UtcNow;
            settings.HostLoginName = request.Name?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(settings.HostAdminUserId)
                && !string.IsNullOrWhiteSpace(request.Name)
                && context.RequestServices.GetService(typeof(IAdminUserRepository)) is IAdminUserRepository userRepo)
            {
                var createdUser = await userRepo.GetByNormalizedLoginNameAsync(request.Name.Trim().ToUpperInvariant(), context.RequestAborted).ConfigureAwait(false);
                if (createdUser is not null)
                {
                    settings.HostAdminUserId = createdUser.Id.ToString();
                }
            }

            settings.HostDisclaimerVersion = HNMO.Interfaces.HostAgreement.Version;
            if (gameAddress.Length > 0)
            {
                settings.GameAddress = gameAddress;
            }

            if (request.GameAddressRefreshSeconds is { } validRefresh)
            {
                settings.GameAddressRefreshSeconds = validRefresh;
            }

            HNMO.Interfaces.HostSettingsStore.Save(settingsPath, settings);

            var hostName = request.HostName?.Trim() ?? string.Empty;
            var hostContact = request.HostContact?.Trim() ?? string.Empty;
            var heardFrom = HNMO.GameLogic.DeveloperHub.NormalizeHeardFrom(request.HeardFrom);
            if (hostName.Length > 0 || hostContact.Length > 0 || heardFrom is not null)
            {
                HNMO.GameLogic.DeveloperHub.ChangeState(s =>
                {
                    if (hostName.Length > 0)
                    {
                        s.HostName = hostName;
                    }

                    if (hostContact.Length > 0)
                    {
                        s.HostContact = hostContact;
                    }

                    if (heardFrom is not null)
                    {
                        s.HeardFrom = heardFrom;
                    }
                });
            }

            // Owner rule (21 Dec): auto-open the 5-step /finish-setup wizard once after first host account creation (with Skip).
            if (context.RequestServices.GetService(typeof(ISetupWizardService)) is ISetupWizardService wizardService)
            {
                wizardService.MarkFirstRunAutoOpenPending();
            }
        }

        var signInToken = created.Status == HostAccountStatus.Done && !string.IsNullOrWhiteSpace(request.Name)
            ? service.CreateOneTimeSignInToken(request.Name.Trim())
            : null;
        return ToResult(created.Status, created.WebsiteKey, signInToken, isVi);
    }

    /// <summary>
    /// Sends the host's browser to the web game with a code which works once and only marks it as the host's own one, see
    /// <see cref="HostPlayerLink"/>. The host name stays the same, so that both addresses belong to the same site.
    /// </summary>
    /// <param name="context">The HTTP request context.</param>
    /// <returns>The redirect; 403 for anyone who isn't at the host computer, and without Test mode.</returns>
    internal static IResult PlayAsHost(HttpContext context)
    {
        context.Response.Headers.CacheControl = "no-store";
        var secret = Environment.GetEnvironmentVariable(TokenVariableName);
        if (!AdminPanelEnvironment.AreTestToolsAvailable || string.IsNullOrEmpty(secret) || !HostSetupBrowserGuard.IsHostBrowserRequest(context))
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        var port = int.TryParse(Environment.GetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName), out var given) && given is > 0 and <= 65535
            ? given
            : HostSettingsStore.TryLoad(HostSettingsStore.ResolveDefaultPath(AppContext.BaseDirectory))?.WebPort ?? 8080;
        return Results.Redirect($"http://{context.Request.Host.Host}:{port}{HostPlayerLink.Path}?code={HostPlayerLink.CreateCode(secret, DateTimeOffset.UtcNow)}");
    }

    private static async Task<bool> IsOfflineHostAccountAsync(IServiceProvider services, System.Threading.CancellationToken cancellationToken)
    {
        var users = services.GetService(typeof(IAdminUserRepository)) as IAdminUserRepository;
        var externalLogins = services.GetService(typeof(IAdminUserExternalLoginRepository)) as IAdminUserExternalLoginRepository;
        if (users is null || externalLogins is null)
        {
            return false;
        }

        return await AdminGoogleAuthService.IsOfflineHostAccountAsync(users, externalLogins, cancellationToken).ConfigureAwait(false);
    }

    internal static async Task<IResult> HandleBrowserFirstAccountAsync(
        HttpContext context,
        FirstHostAccountService service,
        IAdminUserRepository users)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (!HostSetupBrowserGuard.HasValidHostToken(context, allowCookie: true))
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        if (!string.Equals(context.Request.Headers[HostSetupBrowserGuard.BrowserRequestHeaderName].ToString(), "1", StringComparison.Ordinal))
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        if (!context.Request.HasJsonContentType())
        {
            return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
        }

        var settingsPath = HostAccountReadyMarker.ResolveSettingsPath(context.RequestServices);
        var saveDir = HostAccountReadyMarker.ResolveSaveDir(context.RequestServices) ?? Path.GetDirectoryName(settingsPath) ?? AppContext.BaseDirectory;
        if (HostAccountReadyMarker.IsReady(saveDir))
        {
            // Fail closed when the ready marker already exists, even if the database is empty or swapped.
            var isOffline = await IsOfflineHostAccountAsync(context.RequestServices, context.RequestAborted).ConfigureAwait(false);
            return Results.Json(new { status = "NotAllowed", redirectUrl = "/login", offlineAccount = isOffline }, statusCode: StatusCodes.Status409Conflict);
        }

        using var buffer = new MemoryStream();
        var chunk = new byte[1024];
        int read;
        while ((read = await context.Request.Body.ReadAsync(chunk, context.RequestAborted).ConfigureAwait(false)) > 0)
        {
            await buffer.WriteAsync(chunk.AsMemory(0, read), context.RequestAborted).ConfigureAwait(false);
            if (buffer.Length > MaxBrowserBodyBytes)
            {
                return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
            }
        }

        BrowserFirstAccountRequest? request;
        try
        {
            request = System.Text.Json.JsonSerializer.Deserialize<BrowserFirstAccountRequest>(
                buffer.ToArray(),
                new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
        }
        catch (System.Text.Json.JsonException)
        {
            return Results.Json(new { status = "InvalidRequest" }, statusCode: StatusCodes.Status400BadRequest);
        }

        if (request is null)
        {
            return Results.Json(new { status = "InvalidRequest" }, statusCode: StatusCodes.Status400BadRequest);
        }

        var isVi = request.Language?.StartsWith("vi", StringComparison.OrdinalIgnoreCase) == true
            || (string.IsNullOrWhiteSpace(request.Language)
                && context.Request.Headers.AcceptLanguage.ToString().StartsWith("vi", StringComparison.OrdinalIgnoreCase));

        var logger = LoggerOf(context);
        if (AgreementRefusal(HNMO.Interfaces.HostAgreement.Check(request.DisclaimerAccepted, request.DisclaimerVersion, request.Language), isVi) is { } refusal)
        {
            return refusal;
        }

        if (!ValidateMandatoryServerName(
                request.ServerName ?? request.BrandName,
                isVi,
                out var serverNameStatus,
                out var serverNameCode,
                out var serverNameMessage,
                out var normalizedServerName))
        {
            return Results.Json(
                new
                {
                    status = serverNameStatus,
                    error = serverNameCode,
                    message = serverNameMessage,
                },
                statusCode: StatusCodes.Status400BadRequest);
        }

        if (!ValidateOptionalSetupFields(
                request.GameAddress,
                request.GameAddressRefreshSeconds,
                normalizedServerName,
                request.BrandDescription,
                request.BrandAccent,
                isVi,
                out var errorStatus,
                out var errorCode,
                out var errorMessage,
                out var errorList,
                out var hasBrand))
        {
            if (errorList is not null)
            {
                return Results.Json(
                    new
                    {
                        status = errorStatus,
                        error = errorCode,
                        message = errorMessage,
                        errors = errorList,
                    },
                    statusCode: StatusCodes.Status400BadRequest);
            }

            return Results.Json(new { status = errorStatus }, statusCode: StatusCodes.Status400BadRequest);
        }

        var gameAddress = request.GameAddress?.Trim() ?? string.Empty;
        var brandName = normalizedServerName;
        var brandDesc = request.BrandDescription?.Trim() ?? string.Empty;
        var brandAccent = request.BrandAccent?.Trim() ?? string.Empty;

        var created = await service.CreateFirstBrowserWithWebsiteKeyAsync(
            request.Name,
            request.Email,
            request.Password,
            request.Confirmation,
            context.RequestAborted,
            new HostAgreementRecording(context.RequestServices, request.Language, HNMO.Interfaces.HostAgreementVia.Offline, request.Opened, logger)).ConfigureAwait(false);
        if (created.Status == HostAccountStatus.NotAllowed)
        {
            HostAccountReadyMarker.EnsureWrittenIfMissing(saveDir, logger);
            var isOffline = await IsOfflineHostAccountAsync(context.RequestServices, context.RequestAborted).ConfigureAwait(false);
            return Results.Json(new { status = "NotAllowed", redirectUrl = "/login", offlineAccount = isOffline }, statusCode: StatusCodes.Status409Conflict);
        }

        if (created.Status != HostAccountStatus.Done)
        {
            return ToResult(created.Status, isVi: isVi);
        }

        var trimmedName = request.Name?.Trim() ?? string.Empty;
        var createdUser = trimmedName.Length > 0
            ? await users.GetByNormalizedLoginNameAsync(trimmedName.ToUpperInvariant(), context.RequestAborted).ConfigureAwait(false)
            : null;

        var (websiteConnection, brandSaved, brandSaveError) = PersistFirstHostSetupMetadata(
            context.RequestServices,
            settingsPath,
            saveDir,
            trimmedName,
            createdUser?.Id,
            request.HostName,
            request.HostContact,
            request.HeardFrom,
            gameAddress,
            request.GameAddressRefreshSeconds,
            hasBrand,
            brandName,
            brandDesc,
            brandAccent,
            isVi,
            created.WebsiteKey,
            logger);

        var wizardService = context.RequestServices.GetService(typeof(ISetupWizardService)) as ISetupWizardService;
        wizardService?.MarkFirstRunAutoOpenPending();
        var postSignInUrl = GetRedirectAfterAutoSignIn(wizardService);
        var redirectUrl = $"/login?user={Uri.EscapeDataString(trimmedName)}&returnUrl={Uri.EscapeDataString(postSignInUrl)}";
        if (createdUser is not null)
        {
            await context.SignInAsync(
                CookieAuthenticationDefaults.AuthenticationScheme,
                CreateAutoSignInPrincipal(createdUser),
                new AuthenticationProperties { IsPersistent = true }).ConfigureAwait(false);
            redirectUrl = postSignInUrl;
        }

        // Never return the raw websiteKey to the browser; it is stored only in save/api-key.txt.
        return Results.Json(new
        {
            status = "Done",
            websiteConnection,
            brandSaved,
            brandSaveError,
            redirectUrl,
        });
    }

    /// <summary>Gets the answer to an acceptance that doesn't count.</summary>
    /// <param name="check">What the acceptance is worth.</param>
    /// <param name="isVi">Whether to answer in Vietnamese.</param>
    /// <returns>The answer; <c>null</c>, when the current agreement was accepted.</returns>
    internal static IResult? AgreementRefusal(HNMO.Interfaces.HostAgreementCheck check, bool isVi) => check switch
    {
        HNMO.Interfaces.HostAgreementCheck.Accepted => null,
        HNMO.Interfaces.HostAgreementCheck.Outdated => Results.Json(
            new { status = "DisclaimerOutdated", message = HostAgreementService.OutdatedMessage(isVi) },
            statusCode: StatusCodes.Status400BadRequest),
        _ => Results.Json(new { status = "DisclaimerRequired" }, statusCode: StatusCodes.Status400BadRequest),
    };

    internal static bool ValidateMandatoryServerName(
        string? rawServerName,
        bool isVi,
        out string errorStatus,
        out string errorCode,
        out string errorMessage,
        out string normalizedServerName)
    {
        errorStatus = string.Empty;
        errorCode = string.Empty;
        errorMessage = string.Empty;
        normalizedServerName = string.Join(
            ' ',
            (rawServerName ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

        if (normalizedServerName.Length == 0
            || string.Equals(normalizedServerName, "HenryN Mu Online", StringComparison.OrdinalIgnoreCase)
            || string.Equals(normalizedServerName, "HNMO", StringComparison.OrdinalIgnoreCase))
        {
            errorStatus = "InvalidServerName";
            errorCode = "invalid-server-name";
            errorMessage = isVi
                ? "Vui lòng đặt tên riêng cho máy chủ của bạn (không dùng tên mặc định 'HenryN Mu Online')."
                : "Please choose your own server name (cannot use the default 'HenryN Mu Online').";
            return false;
        }

        if (normalizedServerName.Length is < 3 or > 40)
        {
            errorStatus = "InvalidServerName";
            errorCode = "invalid-server-name-length";
            errorMessage = isVi
                ? "Tên máy chủ phải từ 3 đến 40 ký tự."
                : "Server name must be 3 to 40 characters.";
            return false;
        }

        if (normalizedServerName.IndexOfAny(['<', '>']) >= 0 || (rawServerName ?? string.Empty).Any(char.IsControl))
        {
            errorStatus = "InvalidServerName";
            errorCode = "invalid-server-name-chars";
            errorMessage = isVi
                ? "Tên máy chủ không được chứa ký tự <, > hoặc ký tự điều khiển."
                : "Server name cannot contain <, >, or control characters.";
            return false;
        }

        return true;
    }

    internal static bool ValidateOptionalSetupFields(
        string? rawGameAddress,
        int? gameAddressRefreshSeconds,
        string? rawBrandName,
        string? rawBrandDescription,
        string? rawBrandAccent,
        bool isVi,
        out string errorStatus,
        out string? errorCode,
        out string? errorMessage,
        out IReadOnlyList<string>? errors,
        out bool hasBrand)
    {
        errorStatus = string.Empty;
        errorCode = null;
        errorMessage = null;
        errors = null;
        hasBrand = false;

        var gameAddress = rawGameAddress?.Trim() ?? string.Empty;
        if (!HNMO.Interfaces.HostSettingsValidator.IsValidGameAddress(gameAddress))
        {
            errorStatus = "InvalidGameAddress";
            return false;
        }

        if (gameAddressRefreshSeconds is { } refresh && refresh != 0 && refresh is < 30 or > 86400)
        {
            errorStatus = "InvalidGameAddressRefresh";
            return false;
        }

        var brandName = rawBrandName?.Trim();
        var brandDesc = rawBrandDescription?.Trim();
        var brandAccent = rawBrandAccent?.Trim();
        hasBrand = !string.IsNullOrWhiteSpace(brandName)
            || !string.IsNullOrWhiteSpace(brandDesc)
            || !string.IsNullOrWhiteSpace(brandAccent);
        if (hasBrand)
        {
            var candidateBrand = new HNMO.Interfaces.HostBrandSettings
            {
                Name = brandName ?? string.Empty,
                ShortDescription = brandDesc ?? string.Empty,
                AccentColor = brandAccent ?? string.Empty,
                MigratedFromSeasonSix = true,
            };
            var brandErrors = HNMO.Interfaces.HostSettingsValidator.ValidateBrand(candidateBrand, requireName: false, vi: isVi);
            if (brandErrors.Count > 0)
            {
                errorStatus = "InvalidBrand";
                errorCode = "invalidBrand";
                errorMessage = brandErrors[0];
                errors = brandErrors;
                return false;
            }
        }

        return true;
    }

    internal static (string WebsiteConnection, bool? BrandSaved, string? BrandSaveError) PersistFirstHostSetupMetadata(
        IServiceProvider services,
        string settingsPath,
        string saveDir,
        string loginName,
        Guid? hostAdminUserId,
        string? rawHostName,
        string? rawHostContact,
        string? rawHeardFrom,
        string gameAddress,
        int? gameAddressRefreshSeconds,
        bool hasBrand,
        string brandName,
        string brandDesc,
        string brandAccent,
        bool isVi,
        string? websiteKey,
        Microsoft.Extensions.Logging.ILogger? logger)
    {
        var settings = HNMO.Interfaces.HostSettingsStore.LoadOrCreateStrict(settingsPath);
        settings.HostDisclaimerAcceptedAtUtc = DateTimeOffset.UtcNow;
        settings.HostLoginName = loginName;
        if (string.IsNullOrWhiteSpace(settings.HostAdminUserId) && hostAdminUserId is { } pinnedId && pinnedId != Guid.Empty)
        {
            settings.HostAdminUserId = pinnedId.ToString();
        }

        settings.HostDisclaimerVersion = HNMO.Interfaces.HostAgreement.Version;
        if (gameAddress.Length > 0)
        {
            settings.GameAddress = gameAddress;
        }

        if (gameAddressRefreshSeconds is { } validRefresh)
        {
            settings.GameAddressRefreshSeconds = validRefresh;
        }

        HNMO.Interfaces.HostSettingsStore.Save(settingsPath, settings);

        bool? brandSaved = null;
        string? brandSaveError = null;
        if (hasBrand)
        {
            try
            {
                settings.Brand ??= new HNMO.Interfaces.HostBrandSettings();
                if (!string.IsNullOrWhiteSpace(brandName))
                {
                    settings.Brand.Name = brandName;
                }

                if (!string.IsNullOrWhiteSpace(brandDesc))
                {
                    settings.Brand.ShortDescription = brandDesc;
                }

                if (!string.IsNullOrWhiteSpace(brandAccent))
                {
                    settings.Brand.AccentColor = brandAccent;
                }

                settings.Brand.MigratedFromSeasonSix = true;
                HNMO.Interfaces.HostSettingsStore.Save(settingsPath, settings);
                brandSaved = true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
            {
                brandSaved = false;
                brandSaveError = isVi
                    ? "Không thể lưu cài đặt thương hiệu do lỗi đọc/ghi tệp."
                    : "Could not save brand settings due to a file I/O error.";
            }
        }

        var hostName = !string.IsNullOrWhiteSpace(rawHostName) ? rawHostName.Trim() : brandName.Trim();
        var hostContact = rawHostContact?.Trim() ?? string.Empty;
        var heardFrom = HNMO.GameLogic.DeveloperHub.NormalizeHeardFrom(rawHeardFrom);
        if (hostName.Length > 0 || hostContact.Length > 0 || heardFrom is not null)
        {
            HNMO.GameLogic.DeveloperHub.ChangeState(s =>
            {
                if (hostName.Length > 0)
                {
                    s.HostName = hostName;
                }

                if (hostContact.Length > 0)
                {
                    s.HostContact = hostContact;
                }

                if (heardFrom is not null)
                {
                    s.HeardFrom = heardFrom;
                }
            });
        }

        var keyPath = HostAccountReadyMarker.ResolveWebsiteKeyPath(services, saveDir);
        var websiteConnection = HostAccountReadyMarker.WriteWebsiteKeyIfMissing(keyPath, websiteKey, logger);
        HostAccountReadyMarker.EnsureWrittenIfMissing(saveDir, logger);
        return (websiteConnection, brandSaved, brandSaveError);
    }

    private static string? ResolveHostWindowStateFile(HttpContext context)
    {
        var config = context.RequestServices.GetService(typeof(Microsoft.Extensions.Configuration.IConfiguration)) as Microsoft.Extensions.Configuration.IConfiguration;
        var path = config?["AdminPanel:HostWindowStateFile"];
        return string.IsNullOrWhiteSpace(path) ? null : path;
    }

    private static async Task<(int Saved, string? Error)> SaveAllPlayersAsync(HttpContext context)
    {
        var saved = 0;
        string? saveError = null;
        if (context.RequestServices.GetService(typeof(IDictionary<int, HNMO.Interfaces.IGameServer>)) is IDictionary<int, HNMO.Interfaces.IGameServer> servers)
        {
            foreach (var server in servers.Values)
            {
                try
                {
                    saved += await server.SaveAllPlayersAsync().ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    saveError ??= ex.Message;
                }
            }
        }

        return (saved, saveError);
    }

    private static string? ResolveActivityLogFile(HttpContext context)
    {
        var config = context.RequestServices.GetService(typeof(Microsoft.Extensions.Configuration.IConfiguration)) as Microsoft.Extensions.Configuration.IConfiguration;
        var path = config?["AdminPanel:ActivityLogFile"];
        return string.IsNullOrWhiteSpace(path) ? null : path;
    }

    private static Microsoft.Extensions.Logging.ILogger? LoggerOf(HttpContext context)
        => (context.RequestServices.GetService(typeof(Microsoft.Extensions.Logging.ILoggerFactory)) as Microsoft.Extensions.Logging.ILoggerFactory)?.CreateLogger(nameof(HostSetupEndpoints));

    private static IResult ToResult(HostAccountStatus status, string? websiteKey = null, string? signInToken = null, bool isVi = false)
    {
        var code = status switch
        {
            HostAccountStatus.Done => StatusCodes.Status200OK,
            HostAccountStatus.NotAllowed => StatusCodes.Status409Conflict,
            HostAccountStatus.DatabaseNotReady => StatusCodes.Status503ServiceUnavailable,
            HostAccountStatus.RateLimited => StatusCodes.Status429TooManyRequests,
            HostAccountStatus.Failed or HostAccountStatus.AgreementNotSaved => StatusCodes.Status500InternalServerError,
            _ => StatusCodes.Status400BadRequest,
        };
        if (websiteKey is not null || signInToken is not null)
        {
            return Results.Json(new { status = status.ToString(), websiteKey, signInToken }, statusCode: code);
        }

        if (status == HostAccountStatus.AgreementNotSaved)
        {
            return Results.Json(new { status = status.ToString(), message = HostAgreementService.NotSavedMessage(isVi) }, statusCode: code);
        }

        return Results.Json(new { status = status.ToString() }, statusCode: code);
    }

    /// <summary>The body of the account creation.</summary>
    /// <param name="Name">The login name.</param>
    /// <param name="Email">The private e-mail address.</param>
    /// <param name="Password">The password.</param>
    /// <param name="Confirmation">The password again.</param>
    /// <param name="DisclaimerAccepted">Whether the host read and accepted the host agreement.</param>
    /// <param name="DisclaimerVersion">The version of the agreement that was shown; only the current one is taken.</param>
    /// <param name="HostName">Optional host name saved for developer hub reports.</param>
    /// <param name="HostContact">Optional host contact saved for developer hub reports.</param>
    /// <param name="HeardFrom">Optional allow-listed source tag saved for the first-setup report.</param>
    /// <param name="GameAddress">Optional public host address (<c>public</c>, DNS name, or IPv4) for gateway hosting.</param>
    /// <param name="GameAddressRefreshSeconds">Optional lookup refresh interval in seconds (0 or 30..86400).</param>
    /// <param name="Language">The language the agreement was shown in (<c>en</c> or <c>vi</c>).</param>
    public sealed record FirstAccountRequest(
        string? Name,
        string? Email,
        string? Password,
        string? Confirmation,
        bool DisclaimerAccepted = false,
        string? DisclaimerVersion = null,
        string? HostName = null,
        string? HostContact = null,
        string? HeardFrom = null,
        string? GameAddress = null,
        int? GameAddressRefreshSeconds = null,
        string? Language = null);

    /// <summary>The browser first-run account creation request body.</summary>
    /// <param name="Name">The login name.</param>
    /// <param name="Email">The private e-mail address.</param>
    /// <param name="Password">The password.</param>
    /// <param name="Confirmation">The password again.</param>
    /// <param name="DisclaimerAccepted">Whether the host read and accepted the host agreement.</param>
    /// <param name="DisclaimerVersion">The version of the agreement that was shown; only the current one is taken.</param>
    /// <param name="HostName">Optional host name saved for developer hub reports.</param>
    /// <param name="HostContact">Optional host contact saved for developer hub reports.</param>
    /// <param name="HeardFrom">Optional allow-listed source tag saved for the first-setup report.</param>
    /// <param name="GameAddress">Optional public host address (<c>public</c>, DNS name, or IPv4) for gateway hosting.</param>
    /// <param name="GameAddressRefreshSeconds">Optional lookup refresh interval in seconds (0 or 30..86400).</param>
    /// <param name="BrandName">Optional initial server brand name.</param>
    /// <param name="BrandDescription">Optional initial server brand short description.</param>
    /// <param name="BrandAccent">Optional initial server brand accent hex color.</param>
    /// <param name="Language">The language the agreement was shown in (<c>en</c> or <c>vi</c>).</param>
    /// <param name="Opened">Whether the host opened the text of the agreement before the tick.</param>
    /// <param name="ServerName">Mandatory custom server name chosen by the host.</param>
    public sealed record BrowserFirstAccountRequest(
        string? Name,
        string? Email,
        string? Password,
        string? Confirmation,
        bool DisclaimerAccepted = false,
        string? DisclaimerVersion = null,
        string? HostName = null,
        string? HostContact = null,
        string? HeardFrom = null,
        string? GameAddress = null,
        int? GameAddressRefreshSeconds = null,
        string? BrandName = null,
        string? BrandDescription = null,
        string? BrandAccent = null,
        string? Language = null,
        bool Opened = false,
        string? ServerName = null);

    /// <summary>The body of the password reset.</summary>
    /// <param name="Name">The login name; empty for the only Administrator.</param>
    /// <param name="Password">The new password.</param>
    /// <param name="Confirmation">The password again.</param>
    public sealed record ResetPasswordRequest(string? Name, string? Password, string? Confirmation);

    /// <summary>The launcher's host update step: a countdown notice, saving the players, a log line.</summary>
    /// <param name="MinutesLeft">The minutes before the restart (0 = now); none: no notice.</param>
    /// <param name="SavePlayers">Whether to save every player.</param>
    /// <param name="Log">A line for the activity log.</param>
    public sealed record UpdateNoticeRequest(int? MinutesLeft, bool SavePlayers, string? Log);

    /// <summary>Host window message request.</summary>
    /// <param name="PlayerName">Optional target character name; null for global notice.</param>
    /// <param name="Message">Message body.</param>
    public sealed record HostWindowMessageRequest(string? PlayerName, string? Message);

    /// <summary>Host window kick request.</summary>
    /// <param name="PlayerName">Target character name.</param>
    public sealed record HostWindowKickRequest(string? PlayerName);

    /// <summary>Host window boolean toggle request.</summary>
    /// <param name="Enabled">Desired toggle state.</param>
    public sealed record HostWindowToggleRequest(bool Enabled);

    internal static Func<string?>? SettingsPathOverrideForTests { get; set; }

    internal static async Task<AdminUser?> ResolvePinnedHostAdminAsync(
        IAdminUserRepository users,
        System.Threading.CancellationToken cancellationToken,
        string? settingsPathOverride = null)
    {
        var settingsPath = settingsPathOverride
            ?? SettingsPathOverrideForTests?.Invoke()
            ?? HNMO.Interfaces.HostSettingsStore.ResolveDefaultPath(AppContext.BaseDirectory);
        var settings = HNMO.Interfaces.HostSettingsStore.TryLoad(settingsPath);
        if (settings is null || !Guid.TryParse(settings.HostAdminUserId, out var hostAdminId) || hostAdminId == Guid.Empty)
        {
            return null;
        }

        var user = await users.GetByIdAsync(hostAdminId, cancellationToken).ConfigureAwait(false);
        return user is { IsDisabled: false } ? user : null;
    }

    private static readonly Regex LeadingUtcOffsetRegex = new(@"^\(UTC(?:[+-]\d{2}:\d{2})?\)", RegexOptions.Compiled);

    /// <summary>
    /// Formats <paramref name="timeZone"/> with the UTC offset active at <paramref name="utcNow"/> (reflecting DST).
    /// </summary>
    /// <param name="timeZone">The timezone.</param>
    /// <param name="utcNow">The UTC instant whose offset should be shown.</param>
    /// <returns>The timezone display label with its active UTC offset.</returns>
    internal static string FormatCurrentTimeZoneLabel(TimeZoneInfo timeZone, DateTimeOffset utcNow)
    {
        ArgumentNullException.ThrowIfNull(timeZone);
        var offset = timeZone.GetUtcOffset(utcNow);
        var sign = offset < TimeSpan.Zero ? "-" : "+";
        var abs = offset.Duration();
        var offsetToken = $"(UTC{sign}{abs.Hours:00}:{abs.Minutes:00})";
        var display = timeZone.DisplayName ?? string.Empty;
        if (LeadingUtcOffsetRegex.IsMatch(display))
        {
            return LeadingUtcOffsetRegex.Replace(display, offsetToken, 1);
        }

        return string.IsNullOrWhiteSpace(display) ? offsetToken : $"{offsetToken} {display}";
    }
}
