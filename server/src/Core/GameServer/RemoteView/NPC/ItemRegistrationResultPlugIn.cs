// <copyright file="ItemRegistrationResultPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.NPC;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Items.ItemRegistration;
using HNMO.GameLogic.PlugIns.ItemRegistration;
using HNMO.GameLogic.Views.NPC;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows how many items an NPC has got, and how many the player still has.</summary>
/// <param name="player">The player.</param>
/// <remarks>
/// Unconfirmed: the result is 0 for the opened dialog, 1 without an item and 2 for a registered one. The count is the one since the last
/// reward, and every piece of a stack counts as an item which is left.
/// </remarks>
[PlugIn]
[Display(Name = nameof(PlugInResources.ItemRegistrationResultPlugIn_Name), Description = nameof(PlugInResources.ItemRegistrationResultPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("4A1B2C3D-4E5F-6A7B-8C9D-0E1F2A3B4C5D")]
public class ItemRegistrationResultPlugIn(RemotePlayer player) : IItemRegistrationResultPlugIn
{
    /// <inheritdoc />
    public ValueTask RegistrationResultAsync(short npcNumber, ItemRegistrationOperation operation)
        => player.Connection.SendEventChipRegistrationResultAsync((byte)operation, (uint)this.GetRegisteredCount(npcNumber), this.GetRemainingCount(npcNumber).ToShort());

    private float GetRegisteredCount(short npcNumber)
    {
        var strategy = player.GameContext.PlugInManager.GetStrategy<short, IItemRegistrationStrategy>(npcNumber) as BaseItemRegistrationStrategy;
        return player.SelectedCharacter?.Attributes.FirstOrDefault(x => x.Definition is not null && x.Definition == strategy?.TargetStat)?.Value ?? 0;
    }

    private int GetRemainingCount(short npcNumber)
    {
        var rules = new FeaturePlugInContainer(player.GameContext.PlugInManager).GetPlugIn<ItemRegistrationFeaturePlugIn>()?.Configuration?.Rules;
        return rules?.FirstOrDefault(x => x.NpcNumber == npcNumber) is { } rule && player.Inventory is { } inventory
            ? inventory.Items.Where(x => x.Definition is { } kind && kind.Group == rule.AcceptedItemGroup && kind.Number == rule.AcceptedItemNumber).Sum(x => x.IsStackable() ? x.Durability() : 1)
            : 0;
    }
}
