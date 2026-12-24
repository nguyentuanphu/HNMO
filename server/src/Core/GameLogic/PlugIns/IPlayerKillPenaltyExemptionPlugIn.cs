// <copyright file="IPlayerKillPenaltyExemptionPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;

/// <summary>Is asked whether a player may kill another one without a penalty.</summary>
[Guid("5E2B8C41-7D93-4A06-B1F8-3C6A9E0D4B72")]
[PlugInPoint("Player kill penalty exemption", "Is asked whether a player may kill another one without a penalty, for example because of the map.")]
public interface IPlayerKillPenaltyExemptionPlugIn
{
    /// <summary>Is asked at each hit. It must be quick, and must not wait for a lock.</summary>
    /// <param name="args">Both players and the answer.</param>
    /// <remarks>Unconfirmed: the name.</remarks>
    void CheckExemption(PlayerKillPenaltyExemptionArgs args);
}
