// <copyright file="PlugInLoader.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup;

using System.Threading;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameServer;
using HNMO.Persistence;
using HNMO.Persistence.Initialization;
using Microsoft.Extensions.Logging;

/// <summary>Finds the plug-ins, and gives them their stored settings.</summary>
/// <param name="plugInManager">The plug-ins.</param>
/// <param name="dataSource">Has the stored configuration.</param>
public sealed class PlugInLoader(PlugInManager plugInManager, IDataSource<GameConfiguration> dataSource)
{
    /// <summary>Makes the manager with all plug-ins of the program. They have no settings yet, because the database may be empty.</summary>
    /// <param name="services">The services which plug-ins can use.</param>
    /// <param name="dataSource">Has the objects to which settings refer.</param>
    /// <param name="loggerFactory">The logger factory.</param>
    /// <param name="extensions">Adds the plug-ins of other assemblies.</param>
    /// <returns>The manager.</returns>
    public static PlugInManager CreateManager(IServiceProvider services, IDataSource<GameConfiguration> dataSource, ILoggerFactory loggerFactory, HostExtensions extensions)
    {
        var result = new PlugInManager(null, loggerFactory, services, new ByDataSourceReferenceHandler(dataSource));

        // An assembly which wasn't used yet isn't loaded, so its plug-ins wouldn't be found.
        foreach (var assembly in new[] { typeof(GameContext).Assembly, typeof(GameServer).Assembly, typeof(DataInitializationBase).Assembly }.Distinct())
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
        await dataSource.ForceDiscardChangesAsync(cancellationToken).ConfigureAwait(false);
        var configuration = await dataSource.GetOwnerAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        plugInManager.ReadConfigurations(configuration.PlugInConfigurations);
    }
}
