// <copyright file="IItemRegistrationStrategy.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Items.ItemRegistration;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.PlugIns.ItemRegistration;

/// <summary>Knows how one NPC registers items. The key is the number of the NPC.</summary>
[Guid("182FC652-3277-4CDB-8BA8-DE70311E67C0")]
[PlugInPoint("Registration of items", "Is called when a player registers an item at an NPC.")]
public interface IItemRegistrationStrategy : IStrategyPlugIn<short>
{
    /// <summary>Opens the window of the NPC.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The task.</returns>
    ValueTask OpenDialogAsync(Player player);

    /// <summary>Registers one item.</summary>
    /// <param name="player">The player, who has the turn of the persistence.</param>
    /// <param name="rule">What is registered, and what the player gets for it.</param>
    /// <returns>The task.</returns>
    ValueTask RegisterAsync(Player player, NpcItemRegistrationRule rule);
}
