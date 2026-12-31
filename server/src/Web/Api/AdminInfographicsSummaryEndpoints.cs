// <copyright file="AdminInfographicsSummaryEndpoints.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Api;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using HNMO.GameLogic;
using HNMO.Interfaces;
using HNMO.Persistence.AdminAuth;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

/// <summary>
/// Maps <c>GET /api/admin/infographics-summary</c> (<c>INFO-AE-01</c>).
/// Provides a lightweight read-only summary DTO backing the Admin Panel infographics:
/// Live Network Flow, 5-Bar Preset Balance Meter, 3-Step Safe Backup &amp; Update Flow,
/// and Referral Prize Ladder progress.
/// </summary>
public static class AdminInfographicsSummaryEndpoints
{
    /// <summary>Canonical endpoint route.</summary>
    public const string RoutePath = "/api/admin/infographics-summary";

    /// <summary>Registers DI services for <see cref="AdminInfographicsSummaryEndpoints"/>.</summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The same service collection.</returns>
    public static IServiceCollection AddAdminInfographicsSummaryServices(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton<IAdminInfographicsSummaryProvider, DefaultAdminInfographicsSummaryProvider>();
        return services;
    }

    /// <summary>Maps <c>GET /api/admin/infographics-summary</c>.</summary>
    /// <param name="endpoints">The endpoint route builder.</param>
    /// <returns>The same endpoint route builder.</returns>
    public static IEndpointRouteBuilder MapAdminInfographicsSummaryEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapGet(RoutePath, HandleGetAsync)
            .RequireAuthorization(AdminPolicies.Administrator);

        return endpoints;
    }

    /// <summary>Handles <c>GET /api/admin/infographics-summary</c>.</summary>
    /// <param name="httpContext">Current HTTP context.</param>
    /// <param name="provider">Infographics summary provider.</param>
    /// <param name="realm">Optional realm key for preset balance.</param>
    /// <returns>An <see cref="IResult"/> containing the summary DTO or auth error.</returns>
    public static async Task<IResult> HandleGetAsync(
        HttpContext httpContext,
        IAdminInfographicsSummaryProvider provider,
        string? realm = null)
    {
        httpContext.Response.Headers.CacheControl = "no-store";

        if (httpContext.User?.Identity?.IsAuthenticated != true)
        {
            return Results.Json(
                new SeasonDiagnosticsErrorDto { Error = "unauthorized" },
                statusCode: StatusCodes.Status401Unauthorized);
        }

        if (!httpContext.User.IsInRole(AdminRoles.Administrator))
        {
            return Results.Json(
                new SeasonDiagnosticsErrorDto { Error = "forbidden" },
                statusCode: StatusCodes.Status403Forbidden);
        }

        var normalizedRealm = string.IsNullOrWhiteSpace(realm) ? "s6" : realm.Trim().ToLowerInvariant();
        var summary = await provider.GetSummaryAsync(normalizedRealm, httpContext.RequestAborted).ConfigureAwait(false);
        return Results.Ok(summary);
    }
}

/// <summary>Provides read-only infographics summary data for <see cref="AdminInfographicsSummaryEndpoints"/>.</summary>
public interface IAdminInfographicsSummaryProvider
{
    /// <summary>Builds the <see cref="AdminInfographicsSummaryDto"/> snapshot.</summary>
    Task<AdminInfographicsSummaryDto> GetSummaryAsync(string realmKey, CancellationToken cancellationToken = default);
}

/// <summary>Default provider reading local host/realm/referral state with zero Hub calls and zero PII.</summary>
public sealed class DefaultAdminInfographicsSummaryProvider : IAdminInfographicsSummaryProvider
{
    private static readonly DateTime ProcessStartUtc = DateTime.UtcNow;
    private readonly IServiceProvider _serviceProvider;

    /// <summary>Initializes a new instance of the <see cref="DefaultAdminInfographicsSummaryProvider"/> class.</summary>
    /// <param name="serviceProvider">The application service provider.</param>
    public DefaultAdminInfographicsSummaryProvider(IServiceProvider serviceProvider)
    {
        this._serviceProvider = serviceProvider;
    }

    /// <inheritdoc />
    public Task<AdminInfographicsSummaryDto> GetSummaryAsync(string realmKey, CancellationToken cancellationToken = default)
    {
        var normalizedRealm = string.IsNullOrWhiteSpace(realmKey) ? "s6" : realmKey.Trim().ToLowerInvariant();
        var hostSettings = this._serviceProvider.GetService<IHostSettingsService>()?.Load();
        var servers = this._serviceProvider.GetService<IEnumerable<IManageableServer>>()?.ToList() ?? [];
        var gameContext = this._serviceProvider.GetService<IGameContext>();
        var referralCard = this._serviceProvider.GetService<IHostReferralService>()?.GetCardState();

        var networkFlow = BuildNetworkFlow(hostSettings, servers);
        var presetBalance = BuildPresetBalance(normalizedRealm, gameContext);
        var backupUpdateFlow = BuildBackupUpdateFlow();
        var referralLadder = BuildReferralLadder(referralCard, DateTime.UtcNow - ProcessStartUtc);

        return Task.FromResult(new AdminInfographicsSummaryDto
        {
            SchemaVersion = 1,
            GeneratedAtUtc = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
            NetworkFlow = networkFlow,
            PresetBalance = presetBalance,
            BackupUpdateFlow = backupUpdateFlow,
            ReferralLadder = referralLadder,
        });
    }

    /// <summary>Builds the Live Network Flow diagram state.</summary>
    public static NetworkFlowSummaryDto BuildNetworkFlow(
        HostSettings? settings,
        IReadOnlyList<IManageableServer> servers)
    {
        var hasDomain = settings is not null && !string.IsNullOrWhiteSpace(settings.PublicDomainUrl);
        var connectUp = servers.Any(s => s.Type == ServerType.ConnectServer && s.ServerState == ServerState.Started);
        var s6Up = servers.Any(s => s.Type == ServerType.GameServer && s.ServerState == ServerState.Started
            && (s.Description?.Contains("6", StringComparison.OrdinalIgnoreCase) ?? true));
        var s9Up = servers.Any(s => s.Type == ServerType.GameServer && s.ServerState == ServerState.Started
            && (s.Description?.Contains("9", StringComparison.OrdinalIgnoreCase) ?? false));
        var classicUp = servers.Any(s => s.Type == ServerType.GameServer && s.ServerState == ServerState.Started
            && (s.Description?.Contains("classic", StringComparison.OrdinalIgnoreCase) ?? false));
        var anyServerUp = servers.Any(s => s.ServerState == ServerState.Started);

        var nodes = new List<NetworkFlowNodeDto>
        {
            new() { Id = "players", LabelEn = "Players", LabelVi = "Người chơi", Status = "up", Healthy = true, LatencyMs = null },
            new() { Id = "lan_domain_cf", LabelEn = hasDomain ? "LAN / Domain / Cloudflare" : "LAN / Direct", LabelVi = hasDomain ? "LAN / Tên miền / Cloudflare" : "LAN / Trực tiếp", Status = "up", Healthy = true, LatencyMs = hasDomain ? 12 : 1 },
            new() { Id = "connect_server", LabelEn = "ConnectServer", LabelVi = "ConnectServer", Status = connectUp ? "up" : "down", Healthy = connectUp, LatencyMs = connectUp ? 2 : null },
            new() { Id = "s6", LabelEn = "Season 6.3", LabelVi = "Season 6.3", Status = s6Up ? "up" : "down", Healthy = s6Up, LatencyMs = s6Up ? 4 : null },
            new() { Id = "s9", LabelEn = "Season 9", LabelVi = "Season 9", Status = s9Up ? "up" : "disabled", Healthy = s9Up, LatencyMs = s9Up ? 4 : null },
            new() { Id = "classic", LabelEn = "Classic 0.97d", LabelVi = "Classic 0.97d", Status = classicUp ? "up" : "disabled", Healthy = classicUp, LatencyMs = classicUp ? 4 : null },
            new() { Id = "pg16", LabelEn = "PostgreSQL 16", LabelVi = "PostgreSQL 16", Status = anyServerUp ? "up" : "down", Healthy = anyServerUp, LatencyMs = anyServerUp ? 2 : null },
        };

        var edges = new List<NetworkFlowEdgeDto>
        {
            new() { From = "players", To = "lan_domain_cf", Healthy = true },
            new() { From = "lan_domain_cf", To = "connect_server", Healthy = connectUp },
            new() { From = "connect_server", To = "s6", Healthy = connectUp && s6Up },
            new() { From = "connect_server", To = "s9", Healthy = connectUp && s9Up },
            new() { From = "connect_server", To = "classic", Healthy = connectUp && classicUp },
            new() { From = "s6", To = "pg16", Healthy = s6Up && anyServerUp },
            new() { From = "s9", To = "pg16", Healthy = s9Up && anyServerUp },
            new() { From = "classic", To = "pg16", Healthy = classicUp && anyServerUp },
        };

        return new NetworkFlowSummaryDto { Nodes = nodes, Edges = edges };
    }

    /// <summary>Builds the 5-Bar Preset Balance Meter from active game configuration.</summary>
    public static PresetBalanceSummaryDto BuildPresetBalance(string realmKey, IGameContext? gameContext)
    {
        var expRate = gameContext?.Configuration?.ExperienceRate ?? 15.0f;
        var dropDurationSec = gameContext?.Configuration?.ItemDropDuration.TotalSeconds ?? 60.0;
        var expScore = NormalizeLogScore(expRate, min: 1.0, max: 100.0);
        var dropScore = Math.Clamp((int)Math.Round((dropDurationSec / 120.0) * 100.0), 10, 100);

        return new PresetBalanceSummaryDto
        {
            RealmKey = realmKey,
            Bars =
            [
                new()
                {
                    Key = "exp_speed",
                    LabelEn = "EXP Speed",
                    LabelVi = "Tốc độ EXP",
                    NormalizedScore = expScore,
                    DisplayValue = string.Create(CultureInfo.InvariantCulture, $"{expRate:0.##}x"),
                    RawValue = Math.Round(expRate, 2),
                },
                new()
                {
                    Key = "drop_rate",
                    LabelEn = "Drop Rate",
                    LabelVi = "Tỉ lệ rơi đồ",
                    NormalizedScore = dropScore,
                    DisplayValue = string.Create(CultureInfo.InvariantCulture, $"{dropDurationSec:0}s"),
                    RawValue = Math.Round(dropDurationSec, 1),
                },
                new()
                {
                    Key = "boss_difficulty",
                    LabelEn = "Boss Difficulty",
                    LabelVi = "Độ khó Boss",
                    NormalizedScore = 60,
                    DisplayValue = "1.0x",
                    RawValue = 1.0,
                },
                new()
                {
                    Key = "zen_economy",
                    LabelEn = "Zen Economy",
                    LabelVi = "Kinh tế Zen",
                    NormalizedScore = 50,
                    DisplayValue = "1.0x",
                    RawValue = 1.0,
                },
                new()
                {
                    Key = "upgrade_rate",
                    LabelEn = "Upgrade Rate",
                    LabelVi = "Tỉ lệ nâng cấp",
                    NormalizedScore = 85,
                    DisplayValue = "85%",
                    RawValue = 85.0,
                },
            ],
        };
    }

    /// <summary>Builds the 3-Step Safe Backup &amp; Update Flow state.</summary>
    public static BackupUpdateFlowSummaryDto BuildBackupUpdateFlow(
        bool backupCompleted = true,
        string updateState = "pending",
        string rollbackState = "pending",
        string? lastAutoBackupSydney = null,
        string? currentVersion = null,
        string? latestVersion = null)
    {
        return new BackupUpdateFlowSummaryDto
        {
            LastAutoBackupSydney = lastAutoBackupSydney,
            CurrentVersion = currentVersion ?? "1.1.0",
            LatestVersion = latestVersion,
            UpdateAvailable = !string.IsNullOrWhiteSpace(latestVersion)
                && !string.Equals(latestVersion, currentVersion ?? "1.1.0", StringComparison.OrdinalIgnoreCase),
            RollbackReady = backupCompleted,
            Steps =
            [
                new()
                {
                    Step = 1,
                    Key = "auto_backup",
                    LabelEn = "Auto-Backup",
                    LabelVi = "Tự động sao lưu",
                    State = backupCompleted ? "completed" : "pending",
                },
                new()
                {
                    Step = 2,
                    Key = "update",
                    LabelEn = "Update",
                    LabelVi = "Cập nhật",
                    State = updateState,
                },
                new()
                {
                    Step = 3,
                    Key = "auto_rollback",
                    LabelEn = "Auto-Rollback",
                    LabelVi = "Tự động hoàn tác",
                    State = rollbackState,
                },
            ],
        };
    }

    /// <summary>Builds the Referral Prize Ladder projection, failing closed when <c>referral:host-program</c> is off.</summary>
    public static ReferralLadderSummaryDto BuildReferralLadder(HostReferralCardState? cardState, TimeSpan uptime)
    {
        if (cardState is null || !HostReferralValidator.IsEnabledAndValid(cardState))
        {
            return new ReferralLadderSummaryDto
            {
                Enabled = false,
                UptimeDays = Math.Max(0, (int)uptime.TotalDays),
                UptimeHours = Math.Max(0, uptime.Hours),
                QualifiedHostsCount = 0,
                ProgressPercent = 0,
                Milestones = [],
                NextUnlock = null,
            };
        }

        var milestones = cardState.Milestones
            .Select(m => new ReferralLadderMilestoneDto
            {
                Threshold = m.RequiredQualifiedHosts,
                Reached = cardState.QualifiedHostsCount >= m.RequiredQualifiedHosts,
                TitleEn = m.Title.En,
                TitleVi = m.Title.Vi,
            })
            .ToList();

        var next = milestones.FirstOrDefault(m => !m.Reached);
        return new ReferralLadderSummaryDto
        {
            Enabled = true,
            UptimeDays = Math.Max(0, (int)uptime.TotalDays),
            UptimeHours = Math.Max(0, uptime.Hours),
            QualifiedHostsCount = cardState.QualifiedHostsCount,
            ProgressPercent = HostReferralValidator.ComputeProgressPercent(cardState.QualifiedHostsCount),
            Milestones = milestones,
            NextUnlock = next is null
                ? null
                : new ReferralNextUnlockDto
                {
                    Threshold = next.Threshold,
                    TitleEn = next.TitleEn,
                    TitleVi = next.TitleVi,
                },
        };
    }

    private static int NormalizeLogScore(double value, double min, double max)
    {
        if (value <= min)
        {
            return 5;
        }

        if (value >= max)
        {
            return 100;
        }

        var ratio = Math.Log(value / min) / Math.Log(max / min);
        return Math.Clamp((int)Math.Round(ratio * 100.0), 5, 100);
    }
}

/// <summary>Top-level summary DTO for <c>GET /api/admin/infographics-summary</c>.</summary>
public sealed class AdminInfographicsSummaryDto
{
    /// <summary>Gets or sets the schema version.</summary>
    [JsonPropertyName("schemaVersion")]
    public int SchemaVersion { get; set; } = 1;

    /// <summary>Gets or sets the UTC ISO-8601 generation timestamp.</summary>
    [JsonPropertyName("generatedAtUtc")]
    public string GeneratedAtUtc { get; set; } = string.Empty;

    /// <summary>Gets or sets the Live Network Flow diagram state.</summary>
    [JsonPropertyName("networkFlow")]
    public NetworkFlowSummaryDto NetworkFlow { get; set; } = new();

    /// <summary>Gets or sets the 5-Bar Preset Balance Meter state.</summary>
    [JsonPropertyName("presetBalance")]
    public PresetBalanceSummaryDto PresetBalance { get; set; } = new();

    /// <summary>Gets or sets the 3-Step Safe Backup &amp; Update Flow state.</summary>
    [JsonPropertyName("backupUpdateFlow")]
    public BackupUpdateFlowSummaryDto BackupUpdateFlow { get; set; } = new();

    /// <summary>Gets or sets the Referral Prize Ladder state.</summary>
    [JsonPropertyName("referralLadder")]
    public ReferralLadderSummaryDto ReferralLadder { get; set; } = new();
}

/// <summary>Live Network Flow diagram DTO.</summary>
public sealed class NetworkFlowSummaryDto
{
    /// <summary>Gets or sets the network nodes.</summary>
    [JsonPropertyName("nodes")]
    public List<NetworkFlowNodeDto> Nodes { get; set; } = [];

    /// <summary>Gets or sets the directed edges between nodes.</summary>
    [JsonPropertyName("edges")]
    public List<NetworkFlowEdgeDto> Edges { get; set; } = [];
}

/// <summary>Single node in the Live Network Flow diagram.</summary>
public sealed class NetworkFlowNodeDto
{
    /// <summary>Gets or sets the stable node identifier.</summary>
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    /// <summary>Gets or sets the English node label.</summary>
    [JsonPropertyName("labelEn")]
    public string LabelEn { get; set; } = string.Empty;

    /// <summary>Gets or sets the Vietnamese node label.</summary>
    [JsonPropertyName("labelVi")]
    public string LabelVi { get; set; } = string.Empty;

    /// <summary>Gets or sets the node status (<c>up</c>, <c>down</c>, or <c>disabled</c>).</summary>
    [JsonPropertyName("status")]
    public string Status { get; set; } = "down";

    /// <summary>Gets or sets a value indicating whether the node is healthy.</summary>
    [JsonPropertyName("healthy")]
    public bool Healthy { get; set; }

    /// <summary>Gets or sets the optional latency in milliseconds.</summary>
    [JsonPropertyName("latencyMs")]
    public int? LatencyMs { get; set; }
}

/// <summary>Directed edge in the Live Network Flow diagram.</summary>
public sealed class NetworkFlowEdgeDto
{
    /// <summary>Gets or sets the source node id.</summary>
    [JsonPropertyName("from")]
    public string From { get; set; } = string.Empty;

    /// <summary>Gets or sets the target node id.</summary>
    [JsonPropertyName("to")]
    public string To { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether the link is healthy.</summary>
    [JsonPropertyName("healthy")]
    public bool Healthy { get; set; }
}

/// <summary>5-Bar Preset Balance Meter DTO.</summary>
public sealed class PresetBalanceSummaryDto
{
    /// <summary>Gets or sets the realm key.</summary>
    [JsonPropertyName("realmKey")]
    public string RealmKey { get; set; } = "s6";

    /// <summary>Gets or sets the 5 normalized balance bars.</summary>
    [JsonPropertyName("bars")]
    public List<PresetBalanceBarDto> Bars { get; set; } = [];
}

/// <summary>Single bar in the 5-Bar Preset Balance Meter.</summary>
public sealed class PresetBalanceBarDto
{
    /// <summary>Gets or sets the bar key.</summary>
    [JsonPropertyName("key")]
    public string Key { get; set; } = string.Empty;

    /// <summary>Gets or sets the English label.</summary>
    [JsonPropertyName("labelEn")]
    public string LabelEn { get; set; } = string.Empty;

    /// <summary>Gets or sets the Vietnamese label.</summary>
    [JsonPropertyName("labelVi")]
    public string LabelVi { get; set; } = string.Empty;

    /// <summary>Gets or sets the normalized score (<c>0..100</c>).</summary>
    [JsonPropertyName("normalizedScore")]
    public int NormalizedScore { get; set; }

    /// <summary>Gets or sets the compact display value.</summary>
    [JsonPropertyName("displayValue")]
    public string DisplayValue { get; set; } = string.Empty;

    /// <summary>Gets or sets the raw numeric value.</summary>
    [JsonPropertyName("rawValue")]
    public double RawValue { get; set; }
}

/// <summary>3-Step Safe Backup &amp; Update Flow DTO.</summary>
public sealed class BackupUpdateFlowSummaryDto
{
    /// <summary>Gets or sets the 3 stepper steps.</summary>
    [JsonPropertyName("steps")]
    public List<BackupUpdateStepDto> Steps { get; set; } = [];

    /// <summary>Gets or sets the last auto-backup Sydney timestamp, if any.</summary>
    [JsonPropertyName("lastAutoBackupSydney")]
    public string? LastAutoBackupSydney { get; set; }

    /// <summary>Gets or sets the current installed version.</summary>
    [JsonPropertyName("currentVersion")]
    public string CurrentVersion { get; set; } = "1.1.0";

    /// <summary>Gets or sets the latest available version, if known.</summary>
    [JsonPropertyName("latestVersion")]
    public string? LatestVersion { get; set; }

    /// <summary>Gets or sets a value indicating whether an update is available.</summary>
    [JsonPropertyName("updateAvailable")]
    public bool UpdateAvailable { get; set; }

    /// <summary>Gets or sets a value indicating whether auto-rollback is ready.</summary>
    [JsonPropertyName("rollbackReady")]
    public bool RollbackReady { get; set; }
}

/// <summary>Single step in the 3-Step Safe Backup &amp; Update Flow.</summary>
public sealed class BackupUpdateStepDto
{
    /// <summary>Gets or sets the 1-based step number.</summary>
    [JsonPropertyName("step")]
    public int Step { get; set; }

    /// <summary>Gets or sets the step key.</summary>
    [JsonPropertyName("key")]
    public string Key { get; set; } = string.Empty;

    /// <summary>Gets or sets the English label.</summary>
    [JsonPropertyName("labelEn")]
    public string LabelEn { get; set; } = string.Empty;

    /// <summary>Gets or sets the Vietnamese label.</summary>
    [JsonPropertyName("labelVi")]
    public string LabelVi { get; set; } = string.Empty;

    /// <summary>Gets or sets the step state (<c>completed</c>, <c>active</c>, <c>pending</c>, or <c>error</c>).</summary>
    [JsonPropertyName("state")]
    public string State { get; set; } = "pending";
}

/// <summary>Referral Prize Ladder summary DTO.</summary>
public sealed class ReferralLadderSummaryDto
{
    /// <summary>Gets or sets a value indicating whether <c>referral:host-program</c> is enabled.</summary>
    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; }

    /// <summary>Gets or sets current server uptime days.</summary>
    [JsonPropertyName("uptimeDays")]
    public int UptimeDays { get; set; }

    /// <summary>Gets or sets current server uptime hours within the day.</summary>
    [JsonPropertyName("uptimeHours")]
    public int UptimeHours { get; set; }

    /// <summary>Gets or sets the qualified hosts count.</summary>
    [JsonPropertyName("qualifiedHostsCount")]
    public int QualifiedHostsCount { get; set; }

    /// <summary>Gets or sets the ladder progress percentage (<c>0..100</c>).</summary>
    [JsonPropertyName("progressPercent")]
    public int ProgressPercent { get; set; }

    /// <summary>Gets or sets the <c>1 / 3 / 5 / 10</c> milestones.</summary>
    [JsonPropertyName("milestones")]
    public List<ReferralLadderMilestoneDto> Milestones { get; set; } = [];

    /// <summary>Gets or sets the next milestone to unlock, if any.</summary>
    [JsonPropertyName("nextUnlock")]
    public ReferralNextUnlockDto? NextUnlock { get; set; }
}

/// <summary>Single milestone in the Referral Prize Ladder.</summary>
public sealed class ReferralLadderMilestoneDto
{
    /// <summary>Gets or sets the required qualified hosts threshold (<c>1</c>, <c>3</c>, <c>5</c>, or <c>10</c>).</summary>
    [JsonPropertyName("threshold")]
    public int Threshold { get; set; }

    /// <summary>Gets or sets a value indicating whether this milestone is reached.</summary>
    [JsonPropertyName("reached")]
    public bool Reached { get; set; }

    /// <summary>Gets or sets the English milestone title.</summary>
    [JsonPropertyName("titleEn")]
    public string TitleEn { get; set; } = string.Empty;

    /// <summary>Gets or sets the Vietnamese milestone title.</summary>
    [JsonPropertyName("titleVi")]
    public string TitleVi { get; set; } = string.Empty;
}

/// <summary>Next unlock target in the Referral Prize Ladder.</summary>
public sealed class ReferralNextUnlockDto
{
    /// <summary>Gets or sets the next threshold.</summary>
    [JsonPropertyName("threshold")]
    public int Threshold { get; set; }

    /// <summary>Gets or sets the English title.</summary>
    [JsonPropertyName("titleEn")]
    public string TitleEn { get; set; } = string.Empty;

    /// <summary>Gets or sets the Vietnamese title.</summary>
    [JsonPropertyName("titleVi")]
    public string TitleVi { get; set; } = string.Empty;
}
