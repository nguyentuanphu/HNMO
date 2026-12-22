// <copyright file="IManageableServer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System.ComponentModel;
using Microsoft.Extensions.Hosting;

/// <summary>A server which can be started, stopped and observed.</summary>
public interface IManageableServer : INotifyPropertyChanged, IHostedService
{
    /// <summary>Gets the identifier, which is unique among all servers.</summary>
    int Id { get; }

    /// <summary>Gets the identifier of the configuration.</summary>
    Guid ConfigurationId { get; }

    /// <summary>Gets the description.</summary>
    string Description { get; }

    /// <summary>Gets the kind of the server.</summary>
    ServerType Type { get; }

    /// <summary>Gets the state.</summary>
    ServerState ServerState { get; }

    /// <summary>Gets the maximum number of connections.</summary>
    int MaximumConnections { get; }

    /// <summary>Gets the current number of connections.</summary>
    int CurrentConnections { get; }

    /// <summary>Starts the server.</summary>
    /// <returns>The task.</returns>
    ValueTask StartAsync();

    /// <summary>Stops the server.</summary>
    /// <returns>The task.</returns>
    ValueTask ShutdownAsync();
}
