// <copyright file="HubContestStandingPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.HubContests;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using HNMO.GameLogic;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.Properties;
using HNMO.Interfaces;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging;

/// <summary>
/// Configuration for <see cref="HubContestStandingPlugIn"/> (default OFF).
/// </summary>
public sealed class HubContestStandingConfiguration
{
    /// <summary>Gets or sets a value indicating whether aggregate contest standings are posted to the Hub.</summary>
    public bool Enabled { get; set; }

    /// <summary>Gets or sets the server code reported to the Hub (e.g. <c>hnmo-s6</c>).</summary>
    public string ServerCode { get; set; } = string.Empty;

    /// <summary>Gets or sets the host machine ID (16-hex) attested to the Hub.</summary>
    public string MachineId { get; set; } = string.Empty;

    /// <summary>Gets or sets the optional Hub base URL override.</summary>
    public string HubBaseUrl { get; set; } = string.Empty;

    /// <summary>Gets or sets the optional host account token for Hub auth.</summary>
    public string AccountToken { get; set; } = string.Empty;
}

/// <summary>
/// Sends aggregate-only contest/event completion counts (zero player names) to the Hub
/// (<c>POST /api/contests/submit</c>) when a mini-game ends. Disabled by default.
/// </summary>
[PlugIn]
[Display(
    Name = nameof(PlugInResources.HubContestStandingPlugIn_Name),
    Description = nameof(PlugInResources.HubContestStandingPlugIn_Description),
    ResourceType = typeof(PlugInResources))]
[Guid("9E4C2F18-6A31-4D87-B590-1C7E4A2F0108")]
public sealed class HubContestStandingPlugIn : IMiniGameEndedPlugIn, IDisabledByDefault, ISupportCustomConfiguration<HubContestStandingConfiguration>
{
    private readonly Func<HttpClient>? _httpFactory;

    /// <summary>Initializes a new instance of the <see cref="HubContestStandingPlugIn"/> class.</summary>
    public HubContestStandingPlugIn()
        : this(null)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="HubContestStandingPlugIn"/> class for tests.</summary>
    /// <param name="httpFactory">Optional HTTP client factory.</param>
    internal HubContestStandingPlugIn(Func<HttpClient>? httpFactory)
    {
        this._httpFactory = httpFactory;
    }

    /// <inheritdoc />
    public HubContestStandingConfiguration? Configuration { get; set; }

    /// <inheritdoc />
    public async ValueTask MiniGameEndedAsync(MiniGameContext miniGame, Player? winner, IReadOnlyCollection<Player> finishers)
    {
        ArgumentNullException.ThrowIfNull(miniGame);
        var cfg = this.Configuration;
        if (cfg is not { Enabled: true })
        {
            return;
        }

        await this.SendStandingAsync(
            miniGame.Definition.Type.ToString().ToLowerInvariant(),
            finishers?.Count ?? 0,
            HnmoSeasonInstance.Current,
            cfg,
            (winner ?? finishers?.FirstOrDefault())?.GameContext.LoggerFactory.CreateLogger<HubContestStandingPlugIn>()).ConfigureAwait(false);
    }

    /// <summary>Sends an aggregate contest standing directly (called by <see cref="MiniGameEndedAsync"/> and tests).</summary>
    /// <param name="contestSlug">Normalized contest identifier.</param>
    /// <param name="finisherCount">Aggregate count of finishers (no player names).</param>
    /// <param name="season">Active season key.</param>
    /// <param name="cfg">Plug-in configuration.</param>
    /// <param name="logger">Optional logger.</param>
    /// <returns>The Hub call result.</returns>
    internal async Task<DeveloperHub.HubSyncCallResult> SendStandingAsync(
        string contestSlug,
        int finisherCount,
        string season,
        HubContestStandingConfiguration cfg,
        ILogger? logger = null)
    {
        if (!cfg.Enabled)
        {
            return new DeveloperHub.HubSyncCallResult(false, 0, null, "disabled");
        }

        try
        {
            var client = this._httpFactory?.Invoke();
            return await DeveloperHub.SubmitContestStandingAsync(
                contestId: $"event-{contestSlug}",
                serverCode: string.IsNullOrWhiteSpace(cfg.ServerCode) ? $"hnmo-{season}" : cfg.ServerCode,
                serverName: string.Empty,
                season: season,
                score: Math.Max(0, finisherCount),
                label: "Finishers",
                hubBaseUrl: string.IsNullOrWhiteSpace(cfg.HubBaseUrl) ? null : cfg.HubBaseUrl,
                client: client,
                accountToken: string.IsNullOrWhiteSpace(cfg.AccountToken) ? null : cfg.AccountToken,
                enabled: true,
                machine: cfg.MachineId,
                labelVi: "Lượt hoàn thành").ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            logger?.LogWarning(ex, "HubContestStandingPlugIn: failed to post aggregate standing for {Contest}.", contestSlug);
            return new DeveloperHub.HubSyncCallResult(false, 0, null, ex.Message);
        }
    }
}
