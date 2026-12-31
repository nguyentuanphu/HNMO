// <copyright file="DevQaBotStudioEndpoints.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Api;

using System.IO;
using System.Text.Json.Serialization;
using HNMO.GameLogic;
using HNMO.GameLogic.DevQa;
using HNMO.Interfaces;
using HNMO.Security.Core;
using HNMO.Web.AdminPanel.Auth;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

/// <summary>
/// Registers and maps lease-gated Dev/QA Bot Studio (<c>DQB</c>) host endpoints under <c>/api/admin/devqa/*</c>.
/// Strictly fail-closed when <c>dev-qa:bot-studio</c> is OFF or the signed <c>HNMO-DEV-QA-LEASE-V1\n</c> lease is invalid.
/// </summary>
public static class DevQaBotStudioEndpoints
{
    /// <summary>Default lease envelope file name under <c>save/</c>.</summary>
    public const string DefaultLeaseFileName = "devqa-lease.json";

    /// <summary>Default monotonic clock high-water file name under <c>save/</c>.</summary>
    public const string DefaultClockHighWaterFileName = "devqa-lease.clock";

    /// <summary>Registers <see cref="DevQaSwarmGuard"/> and <see cref="DevQaBotStudioHostService"/> in DI.</summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The same service collection.</returns>
    public static IServiceCollection AddDevQaBotStudioServices(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton(_ => new DevQaSwarmGuard(isIsolatedTestMode: false));
        services.TryAddSingleton(sp => new DevQaBotStudioHostService(
            sp.GetRequiredService<DevQaSwarmGuard>(),
            () => HubFeatureGate.Default.IsFeatureAllowed(DevQaLeaseVerifier.RequiredFeatureSwitch),
            ResolveDefaultSaveDirectory()));
        return services;
    }

    /// <summary>Maps authorized host endpoints for Dev/QA Bot Studio.</summary>
    /// <param name="endpoints">The endpoint route builder.</param>
    /// <returns>The same endpoint route builder.</returns>
    public static IEndpointRouteBuilder MapDevQaBotStudioEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapGet("/api/admin/devqa/status", HandleStatusAsync)
            .RequireAuthorization(AdminPolicies.Administrator);

        endpoints.MapPost("/api/admin/devqa/stop-all", HandleStopAllAsync)
            .RequireAuthorization(AdminPolicies.Administrator);

        return endpoints;
    }

    /// <summary>Handles <c>GET /api/admin/devqa/status</c>.</summary>
    public static Task<IResult> HandleStatusAsync(
        HttpContext httpContext,
        DevQaBotStudioHostService hostService)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        ArgumentNullException.ThrowIfNull(hostService);

        httpContext.Response.Headers.CacheControl = "no-store";
        var status = hostService.GetStatus();
        if (!status.FeatureAllowed)
        {
            return Task.FromResult(Results.Json(status, statusCode: StatusCodes.Status403Forbidden));
        }

        return Task.FromResult(Results.Json(status, statusCode: StatusCodes.Status200OK));
    }

    /// <summary>Handles <c>POST /api/admin/devqa/stop-all</c>.</summary>
    public static Task<IResult> HandleStopAllAsync(
        HttpContext httpContext,
        DevQaBotStudioHostService hostService)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        ArgumentNullException.ThrowIfNull(hostService);

        httpContext.Response.Headers.CacheControl = "no-store";
        var stopped = hostService.StopAll("admin_stop_all");
        return Task.FromResult(Results.Json(
            new DevQaStopAllResponseDto { StoppedCount = stopped },
            statusCode: StatusCodes.Status200OK));
    }

    private static string ResolveDefaultSaveDirectory()
    {
        var settingsPath = HostSettingsStore.ResolveDefaultPath(AppContext.BaseDirectory);
        return Path.GetDirectoryName(Path.GetFullPath(settingsPath)) ?? Path.Combine(AppContext.BaseDirectory, "save");
    }
}

/// <summary>Host service coordinating <see cref="DevQaLeaseVerifier"/> and <see cref="DevQaSwarmGuard"/>.</summary>
public sealed class DevQaBotStudioHostService
{
    private readonly DevQaSwarmGuard _swarmGuard;
    private readonly Func<bool> _isFeatureEnabled;
    private readonly string _leaseFilePath;
    private readonly string _clockHighWaterPath;
    private readonly Func<DateTimeOffset> _utcNow;

    /// <summary>Initializes a new instance of the <see cref="DevQaBotStudioHostService"/> class.</summary>
    /// <param name="swarmGuard">The swarm guard.</param>
    /// <param name="isFeatureEnabled">Hub switch evaluator for <c>dev-qa:bot-studio</c>.</param>
    /// <param name="saveDirectory">Directory containing <c>devqa-lease.json</c>.</param>
    /// <param name="utcNow">Optional UTC clock.</param>
    public DevQaBotStudioHostService(
        DevQaSwarmGuard swarmGuard,
        Func<bool> isFeatureEnabled,
        string saveDirectory,
        Func<DateTimeOffset>? utcNow = null)
    {
        this._swarmGuard = swarmGuard ?? throw new ArgumentNullException(nameof(swarmGuard));
        this._isFeatureEnabled = isFeatureEnabled ?? throw new ArgumentNullException(nameof(isFeatureEnabled));
        this._leaseFilePath = Path.Combine(saveDirectory, DevQaBotStudioEndpoints.DefaultLeaseFileName);
        this._clockHighWaterPath = Path.Combine(saveDirectory, DevQaBotStudioEndpoints.DefaultClockHighWaterFileName);
        this._utcNow = utcNow ?? (() => DateTimeOffset.UtcNow);
    }

    /// <summary>Evaluates current lease and swarm status (fail-closed).</summary>
    /// <returns>The status DTO.</returns>
    public DevQaStatusResponseDto GetStatus()
    {
        var nowUtc = this._utcNow();
        var featureAllowed = this._isFeatureEnabled();
        if (!featureAllowed)
        {
            this._swarmGuard.RevokeAndDespawnAll("hub_feature_disabled");
            return new DevQaStatusResponseDto
            {
                FeatureAllowed = false,
                LeaseValid = false,
                ErrorCode = "feature_disabled",
                ActiveVisibleBots = 0,
                ActiveSwarmBots = 0,
            };
        }

        var keysByKid = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        Span<byte> rawKey = stackalloc byte[Ed25519Verifier.PublicKeySize];
        foreach (var key in SecurityKeys.Documents)
        {
            // The hub names the key by its fingerprint, not by its place in this list.
            if (Ed25519Verifier.TryParsePemPublicKey(key, rawKey, out var keyId) && keyId is not null)
            {
                keysByKid[keyId] = key;
            }
        }

        var context = new DevQaLeaseVerificationContext
        {
            NowUtc = nowUtc,
            TargetHostId = DeveloperHub.MachineId,
            FeatureSwitchEnabled = featureAllowed,
            AllowEqualRevisionOnReload = true,
            TrustedKeysByKid = keysByKid,
        };

        var result = DevQaLeaseVerifier.VerifyFromDisk(this._leaseFilePath, context, this._clockHighWaterPath);
        this._swarmGuard.ApplyVerificationResult(result, nowUtc);

        return new DevQaStatusResponseDto
        {
            FeatureAllowed = true,
            LeaseValid = result.IsValid,
            ErrorCode = result.ErrorCode,
            ActiveVisibleBots = this._swarmGuard.ActiveVisibleBotCount,
            ActiveSwarmBots = this._swarmGuard.ActiveSwarmBotCount,
        };
    }

    /// <summary>Immediately despawns all active Dev/QA bot sessions.</summary>
    /// <param name="reason">Reason code.</param>
    /// <returns>Number of despawned bot sessions.</returns>
    public int StopAll(string reason)
        => this._swarmGuard.RevokeAndDespawnAll(reason).Count;
}

/// <summary>Obfuscar-safe status DTO for <c>GET /api/admin/devqa/status</c>.</summary>
public sealed class DevQaStatusResponseDto
{
    /// <summary>Gets or sets a value indicating whether <c>dev-qa:bot-studio</c> is enabled on Hub.</summary>
    [JsonPropertyName("featureAllowed")]
    public bool FeatureAllowed { get; set; }

    /// <summary>Gets or sets a value indicating whether a signed lease is currently valid.</summary>
    [JsonPropertyName("leaseValid")]
    public bool LeaseValid { get; set; }

    /// <summary>Gets or sets an optional machine-readable error code.</summary>
    [JsonPropertyName("errorCode")]
    public string? ErrorCode { get; set; }

    /// <summary>Gets or sets the active visible bot count.</summary>
    [JsonPropertyName("activeVisibleBots")]
    public int ActiveVisibleBots { get; set; }

    /// <summary>Gets or sets the active headless swarm bot count.</summary>
    [JsonPropertyName("activeSwarmBots")]
    public int ActiveSwarmBots { get; set; }
}

/// <summary>Obfuscar-safe response DTO for <c>POST /api/admin/devqa/stop-all</c>.</summary>
public sealed class DevQaStopAllResponseDto
{
    /// <summary>Gets or sets the count of stopped bot sessions.</summary>
    [JsonPropertyName("stoppedCount")]
    public int StoppedCount { get; set; }
}
