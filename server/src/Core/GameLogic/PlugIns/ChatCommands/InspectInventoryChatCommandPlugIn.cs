// <copyright file="InspectInventoryChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Items;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.Properties;

/// <summary>Shows a game master the money and the items of a player.</summary>
/// <remarks>Unconfirmed: the texts. The slots are those of the storage: 0 to 11 are worn.</remarks>
[Guid("8B31D2D0-50E7-4A24-8F84-9F57B20D5E11")]
[PlugIn]
[Display(Name = nameof(PlugInResources.InspectInventoryChatCommandPlugIn_Name), Description = nameof(PlugInResources.InspectInventoryChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(InspectInventoryChatCommandArgs))]
public class InspectInventoryChatCommandPlugIn : ChatCommandPlugInBase<InspectInventoryChatCommandArgs>
{
    private const string Command = "/inspectinv";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.GameMaster;

    /// <inheritdoc />
    protected override async ValueTask DoHandleCommandAsync(Player player, InspectInventoryChatCommandArgs arguments)
    {
        if (await FindTargetAsync(player, arguments.CharacterName).ConfigureAwait(false) is not { Inventory: { } inventory } target)
        {
            return;
        }

        var items = inventory.Items.OrderBy(x => x.ItemSlot).ToLookup(x => x.ItemSlot < StorageLayout.Inventory.SingleSlotCount);
        Show(player, () => player.GetText("{0} has {1} Zen, {2} equipped items and {3} items in the bag.", "{0} có {1} Zen, {2} vật phẩm đang mặc và {3} vật phẩm trong túi."), target.Name, target.Money, items[true].Count(), items[false].Count());
        foreach (var item in items[true].Concat(items[false]))
        {
            player.ShowMessage(item.ToString);
        }
    }
}
