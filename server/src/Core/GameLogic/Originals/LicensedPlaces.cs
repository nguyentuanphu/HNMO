// <copyright file="LicensedPlaces.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.GameLogic.Limits;
using HNMO.GameLogic.Offline;

/// <summary>A stand-in for the part of HNMO which counts licensed players: there is no limit.</summary>
public sealed class LicensedPlaces : ILicensedPlaces
{
    /// <summary>Gets the only instance.</summary>
    public static LicensedPlaces Instance { get; } = new();

    /// <inheritdoc />
    public void TransferToOffline(Player player, OfflinePlayer offlinePlayer)
    {
        // Nothing is counted.
    }

    /// <inheritdoc />
    public void Release(Player player)
    {
        // Nothing is counted.
    }
}
