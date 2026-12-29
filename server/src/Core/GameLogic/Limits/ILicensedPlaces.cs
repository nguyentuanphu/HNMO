// <copyright file="ILicensedPlaces.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Limits;

using HNMO.GameLogic.Offline;

/// <summary>Counts the players for whom the host has a licence. A character which goes on without its player needs a place, too.</summary>
public interface ILicensedPlaces
{
    /// <summary>Attempts to acquire a licensed place for <paramref name="player"/> within an optional total cap.</summary>
    /// <param name="player">The player.</param>
    /// <param name="maxLicensedPlaces">Optional total cap across realms; non-positive or <c>null</c> means unlimited.</param>
    /// <returns><c>true</c> if the place is held; <c>false</c> if the cap is reached.</returns>
    bool TryAcquire(Player player, int? maxLicensedPlaces) => true;

    /// <summary>Hands the place of a player on to the one who takes over its character.</summary>
    /// <param name="player">The player, who has just left.</param>
    /// <param name="offlinePlayer">The one who takes over.</param>
    void TransferToOffline(Player player, OfflinePlayer offlinePlayer);

    /// <summary>Gives a place back, unless somebody else has taken it over for the same account.</summary>
    /// <param name="player">The player who has left.</param>
    void Release(Player player);
}
