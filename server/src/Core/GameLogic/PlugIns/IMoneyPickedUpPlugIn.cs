// <copyright file="IMoneyPickedUpPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;

/// <summary>A plug-in which wants to know when a player has picked up money.</summary>
[Guid("9C4D1E73-2F58-4B0A-A6E9-7D3B5C81F042")]
[PlugInPoint("Money picked up", "Is called after a player has picked up money.")]
public interface IMoneyPickedUpPlugIn
{
    /// <summary>Is called when the money is paid.</summary>
    /// <param name="player">Who has picked it up.</param>
    /// <param name="amount">The amount which was on the ground.</param>
    /// <returns>The task.</returns>
    /// <remarks>Unconfirmed: in a party, it's called once, for the one who has picked it up and with the whole amount.</remarks>
    ValueTask MoneyPickedUpAsync(Player player, uint amount);
}
