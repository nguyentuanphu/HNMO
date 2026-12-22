// <copyright file="IConnectServerInstanceManager.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System.Threading;

/// <summary>Adds, removes and restarts connect servers.</summary>
/// <remarks>Unconfirmed: one spec has only the first two methods, the other one only the last.</remarks>
public interface IConnectServerInstanceManager
{
    /// <summary>Creates the connect server of a definition.</summary>
    /// <param name="connectServerDefinitionId">The identifier of the definition.</param>
    /// <returns>The task.</returns>
    /// <exception cref="InvalidOperationException">The definition doesn't exist.</exception>
    ValueTask InitializeConnectServerAsync(Guid connectServerDefinitionId);

    /// <summary>Stops and removes the connect server of a definition.</summary>
    /// <param name="connectServerDefinitionId">The identifier of the definition.</param>
    /// <returns>The task.</returns>
    /// <exception cref="InvalidOperationException">The connect server doesn't exist.</exception>
    ValueTask RemoveConnectServerAsync(Guid connectServerDefinitionId);

    /// <summary>Restarts all connect servers.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    Task RestartAllAsync(CancellationToken cancellationToken);
}
