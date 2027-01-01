// <copyright file="DevQaBotStudioEndpoints.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Api;

using System.IO;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using HNMO.GameLogic;
using HNMO.GameLogic.DevQa;
using HNMO.Interfaces;
using HNMO.Persistence.AdminAuth;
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

        endpoints.MapGet("/api/admin/devqa/lease", HandleLeaseAsync)
            .RequireAuthorization(AdminPolicies.Administrator);

        endpoints.MapPost("/api/admin/devqa/stop-all", HandleStopAllAsync)
            .RequireAuthorization(AdminPolicies.Administrator);

        return endpoints;
    }

    /// <summary>Handles <c>GET /api/admin/devqa/status</c>.</summary>
    /// <remarks>The lease names one developer: it counts for the admin user whose linked Google account is that developer's.</remarks>
    public static async Task<IResult> HandleStatusAsync(
        HttpContext httpContext,
        DevQaBotStudioHostService hostService)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        ArgumentNullException.ThrowIfNull(hostService);

        httpContext.Response.Headers.CacheControl = "no-store";
        var status = hostService.GetStatus(
            await GetDeveloperHashAsync(httpContext).ConfigureAwait(false),
            GetOriginHash(httpContext));
        if (!status.FeatureAllowed)
        {
            return Results.Json(status, statusCode: StatusCodes.Status403Forbidden);
        }

        return Results.Json(status, statusCode: StatusCodes.Status200OK);
    }

    /// <summary>Handles <c>GET /api/admin/devqa/lease</c> (Row 134): hands out the signed <c>HNMO-DEV-QA-LEASE-V1</c> envelope only on Hub-signed developer machines.</summary>
    public static async Task<IResult> HandleLeaseAsync(
        HttpContext httpContext,
        DevQaBotStudioHostService hostService)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        ArgumentNullException.ThrowIfNull(hostService);

        httpContext.Response.Headers.CacheControl = "no-store";
        var (ok, rawEnvelopeJson, errorCode) = hostService.TryGetSignedLeaseEnvelope(
            await GetDeveloperHashAsync(httpContext).ConfigureAwait(false),
            GetOriginHash(httpContext));
        if (!ok || string.IsNullOrWhiteSpace(rawEnvelopeJson))
        {
            return Results.Json(
                new DevQaLeaseErrorResponseDto { ErrorCode = errorCode },
                statusCode: StatusCodes.Status403Forbidden);
        }

        return Results.Text(rawEnvelopeJson, "application/json", Encoding.UTF8, StatusCodes.Status200OK);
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

    private static async Task<string> GetDeveloperHashAsync(HttpContext httpContext)
    {
        if (httpContext.RequestServices.GetService<IAdminUserExternalLoginRepository>() is not { } logins
            || !Guid.TryParse(httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
        {
            return string.Empty;
        }

        // Only the address Google confirmed counts, not one from an open invitation or the profile's own e-mail field.
        var login = await logins.GetByUserIdAsync(userId, ExternalLoginProviders.Google, httpContext.RequestAborted).ConfigureAwait(false);
        return login is { InvitePending: false, ProviderSubject.Length: > 0, VerifiedEmail: { Length: > 0 } email }
            ? HashLikeTheHub(email)
            : string.Empty;
    }

    private static string GetOriginHash(HttpContext httpContext)
        => httpContext.Request.Host.HasValue && AdminRequestOrigin.IsEffectiveHttps(httpContext)
            && Uri.TryCreate($"https://{httpContext.Request.Host.Value}", UriKind.Absolute, out var origin)
            ? HashLikeTheHub(origin.GetLeftPart(UriPartial.Authority))
            : string.Empty;

    private static string HashLikeTheHub(string value)
        => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value.Trim().ToLowerInvariant())));

    private static string ResolveDefaultSaveDirectory()
    {
        var settingsPath = HostSettingsStore.ResolveDefaultPath(AppContext.BaseDirectory);
        return Path.GetDirectoryName(Path.GetFullPath(settingsPath)) ?? Path.Combine(AppContext.BaseDirectory, "save");
    }
}

/// <summary>Host service coordinating <see cref="DevQaLeaseVerifier"/> and <see cref="DevQaSwarmGuard"/>.</summary>
public sealed class DevQaBotStudioHostService
{
    /// <summary>Maximum allowed validity span for a short-lived developer QA lease.</summary>
    public static readonly TimeSpan MaxLeaseValidity = TimeSpan.FromHours(24);

    private readonly DevQaSwarmGuard _swarmGuard;
    private readonly Func<bool> _isFeatureEnabled;
    private readonly Func<bool> _isDeveloperMachine;
    private readonly string _leaseFilePath;
    private readonly string _clockHighWaterPath;
    private readonly Func<DateTimeOffset> _utcNow;

    // Whom the lease was accepted for: another admin's look at the page must not stop this developer's bots.
    private volatile Viewer? _accepted;

    /// <summary>Initializes a new instance of the <see cref="DevQaBotStudioHostService"/> class.</summary>
    /// <param name="swarmGuard">The swarm guard.</param>
    /// <param name="isFeatureEnabled">Hub switch evaluator for <c>dev-qa:bot-studio</c>.</param>
    /// <param name="saveDirectory">Directory containing <c>devqa-lease.json</c>.</param>
    /// <param name="utcNow">Optional UTC clock.</param>
    /// <param name="isDeveloperMachine">Optional Hub-signed developer machine evaluator; defaults to <see cref="DeveloperHub.IsDeveloperMachineExempt"/>.</param>
    public DevQaBotStudioHostService(
        DevQaSwarmGuard swarmGuard,
        Func<bool> isFeatureEnabled,
        string saveDirectory,
        Func<DateTimeOffset>? utcNow = null,
        Func<bool>? isDeveloperMachine = null)
    {
        this._swarmGuard = swarmGuard ?? throw new ArgumentNullException(nameof(swarmGuard));
        this._isFeatureEnabled = isFeatureEnabled ?? throw new ArgumentNullException(nameof(isFeatureEnabled));
        this._isDeveloperMachine = isDeveloperMachine ?? new Func<bool>(() => DeveloperHub.IsDeveloperMachineExempt());
        this._leaseFilePath = Path.Combine(saveDirectory, DevQaBotStudioEndpoints.DefaultLeaseFileName);
        this._clockHighWaterPath = Path.Combine(saveDirectory, DevQaBotStudioEndpoints.DefaultClockHighWaterFileName);
        this._utcNow = utcNow ?? (() => DateTimeOffset.UtcNow);
    }

    /// <summary>Gets the keys which sign the leases.</summary>
    internal IReadOnlyList<byte[]> TrustedKeys { get; init; } = SecurityKeys.Documents;

    /// <summary>Evaluates current lease and swarm status (fail-closed).</summary>
    /// <param name="developerHash">SHA-256 of the signed-in admin's confirmed Google address; empty when there is none.</param>
    /// <param name="originHash">SHA-256 of the https origin the panel was opened at; empty when there is none.</param>
    /// <returns>The status DTO.</returns>
    public DevQaStatusResponseDto GetStatus(string developerHash = "", string originHash = "")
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
        foreach (var key in this.TrustedKeys)
        {
            // The hub names the key by its fingerprint, not by its place in this list.
            if (Ed25519Verifier.TryParsePemPublicKey(key, rawKey, out var keyId) && keyId is not null)
            {
                keysByKid[keyId] = key;
            }
        }

        DevQaLeaseValidationResult Verify(Viewer viewer) => DevQaLeaseVerifier.VerifyFromDisk(
            this._leaseFilePath,
            new DevQaLeaseVerificationContext
            {
                ExpectedDevGoogleIdHash = viewer.Developer,
                TargetOriginHash = viewer.Origin,
                NowUtc = nowUtc,
                TargetHostId = DeveloperHub.MachineId,
                FeatureSwitchEnabled = featureAllowed,
                AllowEqualRevisionOnReload = true,
                TrustedKeysByKid = keysByKid,
            },
            this._clockHighWaterPath);

        var viewer = new Viewer(developerHash, originHash);
        var result = Verify(viewer);
        if (result.IsValid)
        {
            this._accepted = viewer;
        }

        var isOnlyTheViewer = result.Status is DevQaLeaseStatus.DeveloperIdentityMismatch or DevQaLeaseStatus.TargetMismatch;
        this._swarmGuard.ApplyVerificationResult(isOnlyTheViewer && this._accepted is { } accepted ? Verify(accepted) : result, nowUtc);

        return new DevQaStatusResponseDto
        {
            FeatureAllowed = true,
            LeaseValid = result.IsValid,
            ErrorCode = result.ErrorCode,
            ActiveVisibleBots = this._swarmGuard.ActiveVisibleBotCount,
            ActiveSwarmBots = this._swarmGuard.ActiveSwarmBotCount,
        };
    }

    /// <summary>
    /// Returns the raw signed <c>HNMO-DEV-QA-LEASE-V1</c> envelope when this computer is Hub-signed as a developer machine,
    /// <c>dev-qa:bot-studio</c> is enabled, and the short-lived lease verifies for <paramref name="developerHash"/> and <paramref name="originHash"/>.
    /// </summary>
    public (bool Ok, string? RawEnvelopeJson, string ErrorCode) TryGetSignedLeaseEnvelope(string developerHash = "", string originHash = "")
    {
        if (!this._isDeveloperMachine())
        {
            return (false, null, "developer_machine_required");
        }

        var nowUtc = this._utcNow();
        var featureAllowed = this._isFeatureEnabled();
        if (!featureAllowed)
        {
            return (false, null, "feature_disabled");
        }

        var keysByKid = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        Span<byte> rawKey = stackalloc byte[Ed25519Verifier.PublicKeySize];
        foreach (var key in this.TrustedKeys)
        {
            if (Ed25519Verifier.TryParsePemPublicKey(key, rawKey, out var keyId) && keyId is not null)
            {
                keysByKid[keyId] = key;
            }
        }

        var result = DevQaLeaseVerifier.VerifyFromDisk(
            this._leaseFilePath,
            new DevQaLeaseVerificationContext
            {
                ExpectedDevGoogleIdHash = developerHash,
                TargetOriginHash = originHash,
                NowUtc = nowUtc,
                TargetHostId = DeveloperHub.MachineId,
                FeatureSwitchEnabled = featureAllowed,
                AllowEqualRevisionOnReload = true,
                TrustedKeysByKid = keysByKid,
            },
            this._clockHighWaterPath);

        if (!result.IsValid || result.Payload is null)
        {
            return (false, null, result.ErrorCode ?? "lease_invalid");
        }

        if (result.Payload.ExpiresAtUtc - result.Payload.IssuedAtUtc > MaxLeaseValidity)
        {
            return (false, null, "lease_validity_too_long");
        }

        var rawEnvelope = File.Exists(this._leaseFilePath) ? File.ReadAllText(this._leaseFilePath) : null;
        return string.IsNullOrWhiteSpace(rawEnvelope)
            ? (false, null, "lease_missing")
            : (true, rawEnvelope, string.Empty);
    }

    /// <summary>Immediately despawns all active Dev/QA bot sessions.</summary>
    /// <param name="reason">Reason code.</param>
    /// <returns>Number of despawned bot sessions.</returns>
    public int StopAll(string reason)
        => this._swarmGuard.RevokeAndDespawnAll(reason).Count;

    private sealed record Viewer(string Developer, string Origin);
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

/// <summary>Obfuscar-safe error DTO for <c>GET /api/admin/devqa/lease</c>.</summary>
public sealed class DevQaLeaseErrorResponseDto
{
    /// <summary>Gets or sets the machine-readable error code.</summary>
    [JsonPropertyName("errorCode")]
    public string ErrorCode { get; set; } = string.Empty;
}

/// <summary>Obfuscar-safe response DTO for <c>POST /api/admin/devqa/stop-all</c>.</summary>
public sealed class DevQaStopAllResponseDto
{
    /// <summary>Gets or sets the count of stopped bot sessions.</summary>
    [JsonPropertyName("stoppedCount")]
    public int StoppedCount { get; set; }
}
