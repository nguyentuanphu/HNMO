// <copyright file="SharedSettingsFollower.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup;

using System.Text.Json.Nodes;
using System.Threading;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Vip;
using HNMO.Interfaces;
using HNMO.PlugIns;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

/// <summary>
/// With a Shared Host, the settings of the whole server (<see cref="SharedPlugInSettingsCatalog"/>) are saved there, into the
/// shared database. The program of each season takes them over from it, at the start and while it runs, so that the game
/// uses the same VIP levels, gift code rules and so on as the website. The season's own rows aren't changed.
/// </summary>
/// <param name="plugInManager">The plug-ins of this program.</param>
/// <param name="logger">The logger.</param>
internal sealed class SharedSettingsFollower(PlugInManager plugInManager, ILogger<SharedSettingsFollower> logger) : BackgroundService
{
    private static readonly TimeSpan Every = TimeSpan.FromSeconds(15);

    private readonly Dictionary<Guid, DateTime> _unusable = [];

    private IReadOnlyList<SharedPlugInSettingRecord> _rows = [];

    private DateTime? _lastChange;

    private bool _hasFailed;

    /// <summary>Gives the settings which were saved on the Shared Host and are new here to the plug-ins.</summary>
    /// <param name="store">The shared settings.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The number of plug-ins with new settings.</returns>
    internal async Task<int> FollowAsync(ISharedPlugInSettingsStore store, CancellationToken cancellationToken)
    {
        // One small question; the settings themselves are only read after a change.
        var lastChange = await store.GetLastChangeAsync(cancellationToken).ConfigureAwait(false);
        if (lastChange != this._lastChange)
        {
            this._rows = await store.GetAllAsync(cancellationToken).ConfigureAwait(false);
            this._lastChange = lastChange;
        }

        // They are compared each time: when the season's own rows were read again, they come back here.
        var changed = 0;
        foreach (var row in this._rows)
        {
            if (!row.IsSavedByHost
                || !SharedPlugInSettingsCatalog.IsShared(row.TypeId)
                || (this._unusable.TryGetValue(row.TypeId, out var unusable) && unusable == row.UpdatedUtc)
                || plugInManager.KnownPlugInTypes.FirstOrDefault(type => type.GUID == row.TypeId) is not { } plugInType)
            {
                continue;
            }

            try
            {
                var configuration = this.CreateConfiguration(row, plugInType);
                var current = plugInManager.GetConfiguration(row.TypeId);
                if (ClassicRules.Active && row.TypeId == typeof(VipPlugIn).GUID && current?.CustomConfiguration is { Length: > 0 } localJson)
                {
                    configuration.CustomConfiguration = PreserveLocalClassicOptInIfSharedUnmigrated(configuration.CustomConfiguration, localJson);
                }

                if (current is not null
                    && current.IsActive == configuration.IsActive
                    && current.CustomConfiguration == configuration.CustomConfiguration)
                {
                    continue;
                }

                plugInManager.ReplaceConfiguration(configuration);
                changed++;
                logger.LogInformation("The settings of {PlugIn} were taken from the Shared Host.", plugInType.Name);
            }
            catch (Exception ex)
            {
                // The settings of one plug-in must not keep the others away.
                this._unusable[row.TypeId] = row.UpdatedUtc;
                logger.LogError(ex, "The settings of {PlugIn} on the Shared Host can't be used.", plugInType.Name);
            }
        }

        return changed;
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (Program.HostMode == HnmoHostMode.Shared)
        {
            // It has no game, and its website reads the shared settings directly.
            return;
        }

        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                // Without a Shared Host there are no shared settings: each season has its own.
                if (SharedPlugInSettingsRegistry.Current is { } store)
                {
                    await this.TryFollowAsync(store, stoppingToken).ConfigureAwait(false);
                }

                await Task.Delay(Every, stoppingToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // The program stops.
        }
    }

    private async Task TryFollowAsync(ISharedPlugInSettingsStore store, CancellationToken cancellationToken)
    {
        try
        {
            await this.FollowAsync(store, cancellationToken).ConfigureAwait(false);
            this._hasFailed = false;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (!this._hasFailed)
            {
                logger.LogWarning(ex, "The settings of the Shared Host can't be read; trying again every {Seconds} seconds.", Every.TotalSeconds);
            }

            this._hasFailed = true;
        }
    }

    private PlugInConfiguration CreateConfiguration(SharedPlugInSettingRecord row, Type plugInType)
    {
        var configuration = new PlugInConfiguration { TypeId = row.TypeId, IsActive = row.IsActive, CustomConfiguration = row.CustomConfiguration };
        if (string.IsNullOrWhiteSpace(row.CustomConfiguration)
            && typeof(ISupportDefaultCustomConfiguration).IsAssignableFrom(plugInType)
            && plugInManager.CustomConfigReferenceHandler is { } referenceHandler)
        {
            // The Shared Host and the website use the default settings then as well.
            MissingPlugInSettings.SetDefault(plugInType, configuration, null, referenceHandler);
        }

        return configuration;
    }

    internal static string? PreserveLocalClassicOptInIfSharedUnmigrated(string? sharedJson, string localJson)
    {
        if (string.IsNullOrWhiteSpace(sharedJson) || string.IsNullOrWhiteSpace(localJson))
        {
            return sharedJson;
        }

        if (JsonNode.Parse(sharedJson) is not JsonObject sharedObj
            || JsonNode.Parse(localJson) is not JsonObject localObj)
        {
            return sharedJson;
        }

        var sharedMigrated = sharedObj.FirstOrDefault(p => string.Equals(p.Key, "ClassicOptInMigrated", StringComparison.OrdinalIgnoreCase)).Value?.GetValue<bool>() is true;
        if (sharedMigrated)
        {
            return sharedJson;
        }

        foreach (var propName in new[] { "ClassicOptIn", "ClassicOptInMigrated" })
        {
            var localEntry = localObj.FirstOrDefault(p => string.Equals(p.Key, propName, StringComparison.OrdinalIgnoreCase));
            if (localEntry.Key is null)
            {
                continue;
            }

            var existingKey = sharedObj.FirstOrDefault(p => string.Equals(p.Key, propName, StringComparison.OrdinalIgnoreCase)).Key ?? propName;
            sharedObj[existingKey] = localEntry.Value?.DeepClone();
        }

        return sharedObj.ToJsonString();
    }
}
