// <copyright file="ItemRegistrationNpcTalkPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Items.ItemRegistration;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns;

/// <summary>Opens the window of an NPC who registers items.</summary>
[Guid("F0C60C89-6F12-40DB-A24F-418E6DE04300")]
[PlugIn]
public class ItemRegistrationNpcTalkPlugIn : IPlayerTalkToNpcPlugIn
{
    /// <inheritdoc />
    public async ValueTask PlayerTalksToNpcAsync(Player player, NonPlayerCharacter npc, NpcTalkEventArgs eventArgs)
    {
        if (!eventArgs.HasBeenHandled && ItemRegistrationAction.Find(player, npc.Definition.Number) is var (strategy, _))
        {
            (eventArgs.HasBeenHandled, eventArgs.LeavesDialogOpen) = (true, true);
            await strategy.OpenDialogAsync(player).ConfigureAwait(false);
        }
    }
}
