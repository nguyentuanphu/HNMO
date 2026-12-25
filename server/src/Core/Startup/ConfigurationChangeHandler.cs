// <copyright file="ConfigurationChangeHandler.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup;

using System.Threading;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.Interfaces;
using Microsoft.Extensions.Logging;

/// <summary>Takes over changed settings while the servers run.</summary>
/// <param name="connectServers">The connect servers.</param>
/// <param name="plugInManager">The plug-ins.</param>
/// <param name="logger">The logger.</param>
/// <param name="listener">Tells the objects of the game servers.</param>
public sealed class ConfigurationChangeHandler(
    IConnectServerInstanceManager connectServers,
    PlugInManager plugInManager,
    ILogger<ConfigurationChangeHandler> logger,
    IConfigurationChangeMediatorListener? listener = null)
    : IConfigurationChangePublisher
{
    /// <inheritdoc />
    public async Task ConfigurationChangedAsync(Type type, Guid id, object configuration)
    {
        if (configuration is ConnectServerDefinition)
        {
            await this.RestartConnectServersAsync().ConfigureAwait(false);
        }

        plugInManager.ApplyChangedConfiguration(type, id, configuration);

        if (listener is not null)
        {
            await listener.ConfigurationChangedAsync(type, id, configuration).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task ConfigurationAddedAsync(Type type, Guid id, object configuration)
    {
        plugInManager.ApplyChangedConfiguration(type, id, configuration);
        if (listener is not null)
        {
            await listener.ConfigurationAddedAsync(type, id, configuration).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task ConfigurationRemovedAsync(Type type, Guid id)
    {
        plugInManager.ApplyRemovedConfiguration(type, id);
        if (listener is not null)
        {
            await listener.ConfigurationRemovedAsync(type, id).ConfigureAwait(false);
        }
    }

    private async Task RestartConnectServersAsync()
    {
        try
        {
            await connectServers.RestartAllAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (RestartInProgressException exception)
        {
            logger.LogWarning(exception, "The connect servers restart already; the last change may need another restart.");
        }
    }
}
