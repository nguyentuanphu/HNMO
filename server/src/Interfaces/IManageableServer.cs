// <copyright file="IManageableServer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System.ComponentModel;
using Microsoft.Extensions.Hosting;

/// <summary>
/// General interface for a server which provides some information and functions to manage it from outside.
/// </summary>
public interface IManageableServer : INotifyPropertyChanged, IHostedService
{
    /// <summary>
    /// Gets the identifier of the server.
    /// </summary>
    int Id { get; }

    /// <summary>
    /// Gets the identifier of the configuration of the server.
    /// </summary>
    Guid ConfigurationId { get; }

    /// <summary>
    /// Gets the description.
    /// </summary>
    string Description { get; }

    /// <summary>
    /// Gets the type.
    /// </summary>
    ServerType Type { get; }

    /// <summary>
    /// Gets the current state of the server.
    /// </summary>
    ServerState ServerState { get; }

    /// <summary>
    /// Gets a value indicating whether the server isn't started, because something else has its port, and goes on trying until it is stopped.
    /// </summary>
    bool WaitsForPort => false;

    /// <summary>
    /// Gets the maximum number of connections the server can handle.
    /// </summary>
    int MaximumConnections { get; }

    /// <summary>
    /// Gets the current connection count.
    /// </summary>
    int CurrentConnections { get; }

    /// <summary>
    /// Starts the server.
    /// </summary>
    ValueTask StartAsync();

    /// <summary>
    /// Stops the server.
    /// </summary>
    ValueTask ShutdownAsync();
}