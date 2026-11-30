// <copyright file="ConfigurationChangeHandler.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.Interfaces;
using HNMO.Network;
using HNMO.PlugIns;
using Microsoft.Extensions.DependencyInjection;

/// <summary>
/// An implementation of <see cref="IConfigurationChangePublisher"/> which directly handles the changes
/// by updating some components and forwarding the events to the <see cref="IConfigurationChangeMediator"/>.
/// </summary>
public class ConfigurationChangeHandler : IConfigurationChangePublisher
{
    private readonly IServiceProvider _serviceProvider;
    private readonly IConfigurationChangeMediatorListener _changeMediator;

    /// <summary>
    /// Initializes a new instance of the <see cref="ConfigurationChangeHandler" /> class.
    /// </summary>
    /// <param name="serviceProvider">The service provider.</param>
    /// <param name="changeMediator">The change mediator.</param>
    public ConfigurationChangeHandler(IServiceProvider serviceProvider, IConfigurationChangeMediatorListener changeMediator)
    {
        this._serviceProvider = serviceProvider;
        this._changeMediator = changeMediator;
    }

    /// <inheritdoc />
    public async Task ConfigurationChangedAsync(Type type, Guid id, object configuration)
    {
        // TODO: subscribe these systems to the change mediator
        if (this._serviceProvider.GetService<PlugInManager>() is { } plugInManager)
        {
            plugInManager.ApplyChangedConfiguration(type, id, configuration);
        }

        if (configuration is ConnectServerDefinition connectServerDefinition)
        {
            await this.OnConnectServerDefinitionChangedAsync(id, connectServerDefinition).ConfigureAwait(false);
        }

        if (configuration is SystemConfiguration systemConfiguration)
        {
            this.OnSystemConfigurationChanged(id, systemConfiguration);
        }

        await this._changeMediator.HandleConfigurationChangedAsync(type, id, configuration).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task ConfigurationAddedAsync(Type type, Guid id, object configuration)
    {
        await this._changeMediator.HandleConfigurationAddedAsync(type, id, configuration).ConfigureAwait(false);

        if (type.IsAssignableTo(typeof(PlugInConfiguration)) && this._serviceProvider.GetService<PlugInManager>() is { } plugInManager)
        {
            // Usually, plugin configs are not added during runtime; when one is (e.g. a plug-in saved for the first time),
            // its configuration and active state must still reach the running plug-in.
            plugInManager.ApplyChangedConfiguration(type, id, configuration);
        }
    }

    /// <inheritdoc />
    public async Task ConfigurationRemovedAsync(Type type, Guid id)
    {
        if (this._serviceProvider.GetService<PlugInManager>() is { } plugInManager)
        {
            plugInManager.ApplyRemovedConfiguration(type, id);
        }

        await this._changeMediator.HandleConfigurationRemovedAsync(type, id).ConfigureAwait(false);
    }

    private void OnSystemConfigurationChanged(Guid id, SystemConfiguration systemConfiguration)
    {
        if (this._serviceProvider.GetService<IIpAddressResolver>() is not ConfigurableIpResolver ipAddressResolver)
        {
            return;
        }

        ipAddressResolver.Configure(systemConfiguration.IpResolver, systemConfiguration.IpResolverParameter);
    }

    private async ValueTask OnConnectServerDefinitionChangedAsync(Guid id, ConnectServerDefinition connectServerDefinition)
    {
        if (this._serviceProvider.GetService<ConnectServerContainer>() is not { } connectServerContainer)
        {
            return;
        }

        foreach (var connectServer in connectServerContainer)
        {
            if (connectServer.ServerState == ServerState.Started)
            {
                await connectServer.ShutdownAsync().ConfigureAwait(false);

                //// todo: is applying new settings required?
                await connectServer.StartAsync().ConfigureAwait(false);
            }
        }
    }
}