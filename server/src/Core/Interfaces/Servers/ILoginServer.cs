// <copyright file="ILoginServer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>Makes sure that each account is used only once at a time.</summary>
public interface ILoginServer
{
    /// <summary>Reserves an account for something other than a game server.</summary>
    /// <param name="accountName">The login name.</param>
    /// <param name="reservationId">The identifier of the reservation. It has to be greater than 255, because smaller values are game servers.</param>
    /// <returns><c>true</c>, if the account was free.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The identifier is 255 or smaller.</exception>
    ValueTask<bool> TryReserveAccountAsync(string accountName, int reservationId);

    /// <summary>Gives a reserved account free.</summary>
    /// <param name="accountName">The login name.</param>
    /// <param name="reservationId">The identifier of the reservation.</param>
    /// <returns>The task.</returns>
    ValueTask ReleaseAccountReservationAsync(string accountName, int reservationId);

    /// <summary>Logs an account in.</summary>
    /// <param name="accountName">The login name.</param>
    /// <param name="serverId">The identifier of the game server.</param>
    /// <returns><c>true</c>, if the account was free.</returns>
    Task<bool> TryLoginAsync(string accountName, byte serverId);

    /// <summary>Logs an account off.</summary>
    /// <param name="accountName">The login name.</param>
    /// <param name="serverId">The identifier of the game server.</param>
    /// <returns>The task.</returns>
    ValueTask LogOffAsync(string accountName, byte serverId);

    /// <summary>Gets the accounts which are logged in.</summary>
    /// <returns>The login names with their game servers.</returns>
    ValueTask<Dictionary<string, byte>> GetSnapshotAsync();
}
