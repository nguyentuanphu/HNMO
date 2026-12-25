// <copyright file="IOfflineSessionHost.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer;

/// <summary>A server on which players can play while they are offline.</summary>
public interface IOfflineSessionHost
{
    /// <summary>Ends the offline game of an account, because its player logs in on another server.</summary>
    /// <param name="loginName">The name of the account.</param>
    /// <returns>Whether there was one.</returns>
    ValueTask<bool> StopOfflineSessionAsync(string loginName);
}
