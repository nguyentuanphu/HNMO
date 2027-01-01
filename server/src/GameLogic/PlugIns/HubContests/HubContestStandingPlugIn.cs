// <copyright file="HubContestStandingPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.HubContests;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using HNMO.GameLogic;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.Properties;
using HNMO.Interfaces;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging;

/// <summary>
/// Configuration for <see cref="HubContestStandingPlugIn"/> (default OFF).
/// Uses the linked Hub's <see cref="DeveloperHub.MachineId"/>, <c>HostAccountToken</c>, and Hub URL automatically.
/// </summary>
public sealed class HubContestStandingConfiguration
{
    /// <summary>Gets or sets a value indicating whether aggregate contest standings are posted to the Hub.</summary>
    public bool Enabled { get; set; }

    /// <summary>Gets or sets an optional server code label override (e.g. <c>hnmo-s6-s1</c>). Blank derives one per server instance.</summary>
    public string ServerCode { get; set; } = string.Empty;
}

/// <summary>
/// Snapshot of what <see cref="HubContestStandingPlugIn"/> last sent (for admin/status display).
/// </summary>
/// <param name="ContestId">Contest ID last evaluated.</param>
/// <param name="ServerCode">Server code included in the submission.</param>
/// <param name="FinisherCount">Aggregate finisher count (zero player names).</param>
/// <param name="TimestampUtc">UTC timestamp of the last send attempt.</param>
/// <param name="Outcome">Short status string (<c>sent</c>, <c>no-open-contest</c>, <c>disabled</c>, or error reason).</param>
public sealed record HubContestStandingStatus(
    string ContestId,
    string ServerCode,
    int FinisherCount,
    DateTimeOffset TimestampUtc,
    string Outcome);

/// <summary>
/// Sends aggregate-only contest/event completion counts (zero player names) to the Hub
/// (<c>POST /api/contests/submit</c>) in the background with a short timeout when a mini-game ends
/// and the Hub has an open contest for that event. Disabled by default.
/// </summary>
[PlugIn]
[Display(
    Name = nameof(PlugInResources.HubContestStandingPlugIn_Name),
    Description = nameof(PlugInResources.HubContestStandingPlugIn_Description),
    ResourceType = typeof(PlugInResources))]
[Guid("9E4C2F18-6A31-4D87-B590-1C7E4A2F0108")]
public sealed class HubContestStandingPlugIn : IMiniGameEndedPlugIn, IDisabledByDefault, ISupportCustomConfiguration<HubContestStandingConfiguration>
{
    /// <summary>Default maximum time allowed for Hub contest check + submission.</summary>
    internal static readonly TimeSpan DefaultSendTimeout = TimeSpan.FromSeconds(5);

    private static readonly object StatusLock = new();
    private static HubContestStandingStatus? _lastStatus;

    private readonly Func<HttpClient>? _httpFactory;
    private readonly TimeSpan _sendTimeout;

    /// <summary>Initializes a new instance of the <see cref="HubContestStandingPlugIn"/> class.</summary>
    public HubContestStandingPlugIn()
        : this(null, null)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="HubContestStandingPlugIn"/> class for tests.</summary>
    /// <param name="httpFactory">Optional HTTP client factory.</param>
    /// <param name="sendTimeout">Optional send timeout override.</param>
    internal HubContestStandingPlugIn(Func<HttpClient>? httpFactory, TimeSpan? sendTimeout = null)
    {
        this._httpFactory = httpFactory;
        this._sendTimeout = sendTimeout ?? DefaultSendTimeout;
    }

    /// <summary>Gets the most recent send attempt status (for admin/status display).</summary>
    public static HubContestStandingStatus? LastStatus
    {
        get
        {
            lock (StatusLock)
            {
                return _lastStatus;
            }
        }
    }

    /// <inheritdoc />
    public HubContestStandingConfiguration? Configuration { get; set; }

    /// <inheritdoc />
    public ValueTask MiniGameEndedAsync(MiniGameContext miniGame, Player? winner, IReadOnlyCollection<Player> finishers)
    {
        ArgumentNullException.ThrowIfNull(miniGame);
        var cfg = this.Configuration;
        if (cfg is not { Enabled: true })
        {
            return ValueTask.CompletedTask;
        }

        var contestSlug = miniGame.Definition.Type.ToString().ToLowerInvariant();
        var finisherCount = finishers?.Count ?? 0;
        var season = HnmoSeasonInstance.Current;
        var gameContext = (winner ?? finishers?.FirstOrDefault())?.GameContext;
        var serverCode = ResolveServerCode(cfg, season, gameContext);
        var logger = gameContext?.LoggerFactory.CreateLogger<HubContestStandingPlugIn>();

        // Never block the end of an event waiting on the Hub: send in the background with a strict timeout.
        _ = Task.Run(
            () => this.SendStandingAsync(contestSlug, finisherCount, season, serverCode, cfg, logger),
            CancellationToken.None);

        return ValueTask.CompletedTask;
    }

    /// <summary>Resolves a unique per-server code so multiple servers in the same season never overwrite each other.</summary>
    internal static string ResolveServerCode(HubContestStandingConfiguration cfg, string season, IGameContext? gameContext)
    {
        if (!string.IsNullOrWhiteSpace(cfg.ServerCode))
        {
            return cfg.ServerCode.Trim().ToLowerInvariant();
        }

        var normalizedSeason = string.IsNullOrWhiteSpace(season) ? "s6" : season.Trim().ToLowerInvariant();
        if (gameContext is IGameServerContext serverContext)
        {
            return $"hnmo-{normalizedSeason}-s{serverContext.Id}";
        }

        return $"hnmo-{normalizedSeason}";
    }

    /// <summary>Checks whether the Hub JSON payload lists an open/active contest matching <paramref name="contestId"/>.</summary>
    internal static bool HasOpenContest(System.Text.Json.Nodes.JsonNode? payload, string contestId)
    {
        if (payload is null || string.IsNullOrWhiteSpace(contestId))
        {
            return false;
        }

        try
        {
            using var doc = JsonDocument.Parse(payload.ToJsonString());
            return HasOpenContestElement(doc.RootElement, contestId);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool HasOpenContestElement(JsonElement root, string contestId)
    {
        JsonElement list;
        if (root.ValueKind == JsonValueKind.Array)
        {
            list = root;
        }
        else if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("contests", out var prop) && prop.ValueKind == JsonValueKind.Array)
        {
            list = prop;
        }
        else
        {
            return false;
        }

        foreach (var item in list.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            string? id = null;
            if (item.TryGetProperty("contestId", out var cid) && cid.ValueKind == JsonValueKind.String)
            {
                id = cid.GetString();
            }
            else if (item.TryGetProperty("id", out var rawId) && rawId.ValueKind == JsonValueKind.String)
            {
                id = rawId.GetString();
            }

            if (!string.Equals(id?.Trim(), contestId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            // If status/active fields are present, require open/active.
            if (item.TryGetProperty("status", out var st) && st.ValueKind == JsonValueKind.String)
            {
                var statusText = st.GetString();
                if (!string.Equals(statusText, "open", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(statusText, "active", StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
            }
            else if (item.TryGetProperty("active", out var act) && act.ValueKind is JsonValueKind.True or JsonValueKind.False)
            {
                if (!act.GetBoolean())
                {
                    return false;
                }
            }

            return true;
        }

        return false;
    }

    /// <summary>Sends an aggregate contest standing directly (called in background by <see cref="MiniGameEndedAsync"/> and by tests).</summary>
    internal async Task<DeveloperHub.HubSyncCallResult> SendStandingAsync(
        string contestSlug,
        int finisherCount,
        string season,
        string serverCode,
        HubContestStandingConfiguration cfg,
        ILogger? logger = null,
        CancellationToken cancellationToken = default)
    {
        var contestId = $"event-{contestSlug.Trim().ToLowerInvariant()}";
        var count = Math.Max(0, finisherCount);
        if (!cfg.Enabled)
        {
            RecordStatus(contestId, serverCode, count, "disabled");
            return new DeveloperHub.HubSyncCallResult(false, 0, null, "disabled");
        }

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(this._sendTimeout);

        try
        {
            var client = this._httpFactory?.Invoke();
            var contestsResult = await DeveloperHub.FetchContestsAsync(
                hubBaseUrl: null,
                client: client,
                cancellationToken: timeoutCts.Token).ConfigureAwait(false);

            if (!contestsResult.Ok || !HasOpenContest(contestsResult.Payload, contestId))
            {
                RecordStatus(contestId, serverCode, count, "no-open-contest");
                return new DeveloperHub.HubSyncCallResult(false, contestsResult.StatusCode, contestsResult.Payload, "no-open-contest");
            }

            // Use DeveloperHub.MachineId, HostAccountToken (from Hub state), and configured Hub URL automatically.
            var submitResult = await DeveloperHub.SubmitContestStandingAsync(
                contestId: contestId,
                serverCode: serverCode,
                serverName: string.Empty,
                season: season,
                score: count,
                label: "Finishers",
                hubBaseUrl: null,
                client: client,
                cancellationToken: timeoutCts.Token,
                accountToken: null,
                enabled: true,
                machine: DeveloperHub.MachineId,
                labelVi: "Lượt hoàn thành").ConfigureAwait(false);

            RecordStatus(contestId, serverCode, count, submitResult.Ok ? "sent" : $"http-{submitResult.StatusCode}");
            return submitResult;
        }
        catch (OperationCanceledException)
        {
            RecordStatus(contestId, serverCode, count, "timeout");
            logger?.LogWarning("HubContestStandingPlugIn: timed out posting aggregate standing for {Contest}.", contestSlug);
            return new DeveloperHub.HubSyncCallResult(false, 0, null, "timeout");
        }
        catch (Exception ex)
        {
            RecordStatus(contestId, serverCode, count, ex.GetType().Name);
            logger?.LogWarning(ex, "HubContestStandingPlugIn: failed to post aggregate standing for {Contest}.", contestSlug);
            return new DeveloperHub.HubSyncCallResult(false, 0, null, ex.Message);
        }
    }

    private static void RecordStatus(string contestId, string serverCode, int finisherCount, string outcome)
    {
        lock (StatusLock)
        {
            _lastStatus = new HubContestStandingStatus(contestId, serverCode, finisherCount, DateTimeOffset.UtcNow, outcome);
        }
    }
}
