// <copyright file="HubBrainReputationSyncHostedService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using HNMO.GameLogic;
using HNMO.GameLogic.HubBrain;
using HNMO.Security.Core;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

/// <summary>
/// Loads the local signed Reputation Feed at startup and refreshes it periodically from the Hub when enabled.
/// Fail-closed: unreachable, invalid, or expired feeds never block logins.
/// </summary>
public sealed class HubBrainReputationSyncHostedService : BackgroundService
{
    private static readonly TimeSpan RefreshInterval = TimeSpan.FromMinutes(15);

    private readonly ReputationFeedGuard _guard;
    private readonly string _saveDir;
    private readonly Uri _hubBaseUrl;
    private readonly ILogger<HubBrainReputationSyncHostedService> _logger;

    /// <summary>Initializes a new instance of the <see cref="HubBrainReputationSyncHostedService"/> class.</summary>
    /// <param name="guard">The shared <see cref="ReputationFeedGuard"/>.</param>
    /// <param name="saveDir">Host save directory.</param>
    /// <param name="logger">Logger.</param>
    /// <param name="hubBaseUrl">Optional Hub base URI override.</param>
    public HubBrainReputationSyncHostedService(
        ReputationFeedGuard guard,
        string saveDir,
        ILogger<HubBrainReputationSyncHostedService> logger,
        Uri? hubBaseUrl = null)
    {
        this._guard = guard ?? throw new ArgumentNullException(nameof(guard));
        this._saveDir = saveDir ?? throw new ArgumentNullException(nameof(saveDir));
        this._logger = logger ?? throw new ArgumentNullException(nameof(logger));
        this._hubBaseUrl = hubBaseUrl ?? DeveloperHub.BaseUri;
    }

    /// <summary>Performs one startup load + Hub sync pass.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task.</returns>
    public async Task RunOnceAsync(CancellationToken cancellationToken)
    {
        var policy = DeveloperHub.EvaluateFeaturePolicy();
        var switchEnabled = policy.IsVerified
            && policy.Status == FeaturePolicyStatus.Valid
            && policy.EnabledFeatures.Contains("hub-brain:anticheat-reputation-feed", StringComparer.OrdinalIgnoreCase);

        var hostId = HostMachineIdentity.MachineId;
        var context = ReputationFeedGuard.BuildContext(hostId, switchEnabled);

        this._guard.ReloadFromSaveDir(this._saveDir, context);
        if (!switchEnabled)
        {
            return;
        }

        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        var result = await this._guard.SyncFromHubAsync(http, this._hubBaseUrl, this._saveDir, context, cancellationToken).ConfigureAwait(false);
        if (!result.IsValid)
        {
            this._logger.LogDebug("Reputation feed sync did not activate ({ErrorCode}): {Message}", result.ErrorCode, result.MessageEn);
        }
    }

    /// <inheritdoc/>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await this.RunOnceAsync(stoppingToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            this._logger.LogDebug(ex, "Initial reputation feed sync skipped.");
        }

        using var timer = new PeriodicTimer(RefreshInterval);
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
        {
            try
            {
                await this.RunOnceAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                this._logger.LogDebug(ex, "Periodic reputation feed sync skipped.");
            }
        }
    }
}
