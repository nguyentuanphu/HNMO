// <copyright file="ILicensedPlaces.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Limits;

using HNMO.GameLogic.Offline;

/// <summary>Counts the players for whom the host has a licence. A character which goes on without its player needs a place, too.</summary>
public interface ILicensedPlaces
{
    /// <summary>Hands the place of a player on to the one who takes over its character.</summary>
    /// <param name="player">The player, who has just left.</param>
    /// <param name="offlinePlayer">The one who takes over.</param>
    void TransferToOffline(Player player, OfflinePlayer offlinePlayer);

    /// <summary>Gives a place back, unless somebody else has taken it over for the same account.</summary>
    /// <param name="player">The player who has left.</param>
    void Release(Player player);
}
