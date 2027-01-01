// <copyright file="HubBrainReputationSyncHostedService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using HNMO.GameLogic;
using HNMO.GameLogic.CustomModules;
using HNMO.GameLogic.HubBrain;
using HNMO.Interfaces;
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

    private static readonly (string RealmKey, string SeasonCode)[] Realms =
    [
        (HnmoSeasonInstance.SeasonSix, HnmoSeasonInstance.SeasonSix),
        (HnmoSeasonInstance.SeasonNine, HnmoSeasonInstance.SeasonNine),
        (HnmoSeasonInstance.Arena, HnmoSeasonInstance.Arena),
        (HnmoSeasonInstance.Classic, HnmoSeasonInstance.Classic),
    ];

    private static readonly string[] CustomModuleSwitchKeys =
    [
        "custom:titles-and-crest-glow",
        "custom:shader-tint-reskin",
        "custom:monster-invasion-builder",
        "custom:map-weather-festival",
        "custom:rank-badge-and-rings",
    ];

    private readonly ReputationFeedGuard _guard;
    private readonly CustomModulesPackStore _customModulesStore;
    private readonly string _saveDir;
    private readonly Uri _hubBaseUrl;
    private readonly ILogger<HubBrainReputationSyncHostedService> _logger;

    /// <summary>Initializes a new instance of the <see cref="HubBrainReputationSyncHostedService"/> class.</summary>
    /// <param name="guard">The shared <see cref="ReputationFeedGuard"/>.</param>
    /// <param name="saveDir">Host save directory.</param>
    /// <param name="logger">Logger.</param>
    /// <param name="hubBaseUrl">Optional Hub base URI override.</param>
    /// <param name="customModulesStore">Optional <see cref="CustomModulesPackStore"/>.</param>
    public HubBrainReputationSyncHostedService(
        ReputationFeedGuard guard,
        string saveDir,
        ILogger<HubBrainReputationSyncHostedService> logger,
        Uri? hubBaseUrl = null,
        CustomModulesPackStore? customModulesStore = null)
    {
        this._guard = guard ?? throw new ArgumentNullException(nameof(guard));
        this._customModulesStore = customModulesStore ?? CustomModulesPackStore.SharedDefault;
        this._saveDir = saveDir ?? throw new ArgumentNullException(nameof(saveDir));
        this._logger = logger ?? throw new ArgumentNullException(nameof(logger));
        this._hubBaseUrl = hubBaseUrl ?? new Uri(DeveloperHubAddress.Url, UriKind.Absolute);
    }

    /// <summary>Resolves per-module custom feature switches without leaking one module's state into subsequent ones.</summary>
    /// <param name="policyValid">Whether the host feature policy is verified and valid.</param>
    /// <param name="enabledFeatures">Enabled feature keys from the verified policy.</param>
    /// <param name="anyCustomSwitch">True if the general switch or any individual module switch is enabled.</param>
    /// <returns>Map of module switch key to enabled flag.</returns>
    public static Dictionary<string, bool> ResolveCustomModuleSwitches(bool policyValid, IReadOnlyCollection<string> enabledFeatures, out bool anyCustomSwitch)
    {
        var customSwitches = new Dictionary<string, bool>(StringComparer.Ordinal);
        var generalCustomSwitch = policyValid && enabledFeatures.Contains("hub-brain:custom-modules", StringComparer.OrdinalIgnoreCase);
        anyCustomSwitch = generalCustomSwitch;
        foreach (var key in CustomModuleSwitchKeys)
        {
            var on = policyValid && (generalCustomSwitch || enabledFeatures.Contains(key, StringComparer.OrdinalIgnoreCase));
            customSwitches[key] = on;
            anyCustomSwitch |= on;
        }

        return customSwitches;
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
        var accountToken = DeveloperHub.ReadState().HostAccountToken;
        var context = ReputationFeedGuard.BuildContext(hostId, switchEnabled);

        this._guard.ReloadFromSaveDir(this._saveDir, context);
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        if (switchEnabled)
        {
            var result = await this._guard.SyncFromHubAsync(http, this._hubBaseUrl, this._saveDir, context, cancellationToken, accountToken).ConfigureAwait(false);
            if (!result.IsValid)
            {
                this._logger.LogDebug("Reputation feed sync did not activate ({ErrorCode}): {Message}", result.ErrorCode, result.MessageEn);
            }
        }

        var policyValid = policy.IsVerified && policy.Status == FeaturePolicyStatus.Valid;
        var customSwitches = ResolveCustomModuleSwitches(policyValid, policy.EnabledFeatures, out var anyCustomSwitch);

        foreach (var (realmKey, seasonCode) in Realms)
        {
            var customCtx = CustomModulesPackStore.BuildContext(hostId, realmKey, seasonCode, anyCustomSwitch, moduleSwitches: customSwitches);
            this._customModulesStore.ReloadFromSaveDir(this._saveDir, customCtx);
            if (anyCustomSwitch)
            {
                await this._customModulesStore.SyncFromHubAsync(http, this._hubBaseUrl, this._saveDir, customCtx, cancellationToken, accountToken).ConfigureAwait(false);
            }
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
