// <copyright file="PlugInLoader.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup;

using System.Threading;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameServer;
using HNMO.Interfaces;
using HNMO.Network.PlugIns;
using HNMO.Persistence;
using HNMO.Persistence.Initialization;
using HNMO.Persistence.Initialization.Updates;
using Microsoft.Extensions.Logging;

/// <summary>Finds the plug-ins, and gives them their stored settings.</summary>
/// <param name="plugInManager">The plug-ins.</param>
/// <param name="dataSource">Has the stored configuration.</param>
/// <param name="logger">The logger.</param>
public sealed class PlugInLoader(PlugInManager plugInManager, IDataSource<GameConfiguration> dataSource, ILogger<PlugInLoader> logger)
{
    /// <summary>Makes the manager with all plug-ins of the program. They have no settings yet, because the database may be empty.</summary>
    /// <param name="services">The services which plug-ins can use.</param>
    /// <param name="dataSource">Has the objects to which settings refer.</param>
    /// <param name="loggerFactory">The logger factory.</param>
    /// <param name="extensions">Adds the plug-ins of other assemblies.</param>
    /// <returns>The manager.</returns>
    public static PlugInManager CreateManager(IServiceProvider services, IDataSource<GameConfiguration> dataSource, ILoggerFactory loggerFactory, HostExtensions extensions)
    {
        JsonConverterRegistry.RegisterConverterIfMissing(() => new LocalizedStringJsonConverter());
        var result = new PlugInManager(null, loggerFactory, services, new ByDataSourceReferenceHandler(dataSource));

        // An assembly which wasn't used yet isn't loaded, so its plug-ins wouldn't be found.
        foreach (var assembly in new[] { typeof(GameContext).Assembly, typeof(GameServer).Assembly, typeof(INetworkEncryptionFactoryPlugIn).Assembly, typeof(DataInitializationBase).Assembly }.Distinct())
        {
            result.DiscoverAndRegisterPlugIns(assembly);
        }

        extensions.AddPlugIns(result);
        return result;
    }

    /// <summary>Reads the stored settings again.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    public async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        JsonConverterRegistry.RegisterConverterIfMissing(() => new LocalizedStringJsonConverter());
        await dataSource.ForceDiscardChangesAsync(cancellationToken).ConfigureAwait(false);
        var configuration = await dataSource.GetOwnerAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        await PlugInSettingsRepair.RepairAsync(configuration, dataSource, plugInManager, logger, cancellationToken).ConfigureAwait(false);
        var known = plugInManager.KnownPlugInTypes.Select(x => x.GUID).ToHashSet();

        // The manager would warn for each unknown one. It has to see those with code of their own, because it tells that such code isn't used.
        var rows = configuration.PlugInConfigurations.ToLookup(x => known.Contains(x.TypeId) || !string.IsNullOrWhiteSpace(x.ExternalAssemblyName) || !string.IsNullOrWhiteSpace(x.CustomPlugInSource));
        this.LogUnknown([.. rows[false]]);
        plugInManager.ReadConfigurations(rows[true].ToList());
    }

    private void LogUnknown(IReadOnlyCollection<PlugInConfiguration> rows)
    {
        if (rows.Count == 0)
        {
            return;
        }

        var others = rows.Where(x => !IncludedUpdates.All.Contains(x.TypeId)).ToList();
        logger.Log(
            others.Count > 0 ? LogLevel.Warning : LogLevel.Information,
            "{Count} stored plug-ins aren't in this program: {Updates} updates which the data has already, {Active} other active ones and {Inactive} other inactive ones.",
            rows.Count,
            rows.Count - others.Count,
            others.Count(x => x.IsActive),
            others.Count(x => !x.IsActive));
        foreach (var row in rows)
        {
            logger.LogDebug("The stored plug-in {TypeId} isn't in this program. Update: {IsUpdate}, active: {IsActive}.", row.TypeId, IncludedUpdates.All.Contains(row.TypeId), row.IsActive);
        }
    }
}
