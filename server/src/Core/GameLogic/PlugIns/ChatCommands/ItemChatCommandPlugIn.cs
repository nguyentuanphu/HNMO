// <copyright file="ItemChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.Properties;

/// <summary>Lets an item appear next to a game master.</summary>
/// <remarks>Unconfirmed: that only the game master can take the item at first. Missing: what the reason is for, the daily limit and bound items of game masters without all rights.</remarks>
[Guid("ABFE2440-E765-4F17-A588-BD9AE3799887")]
[PlugIn]
[ChatCommandHelp(Command, typeof(ItemChatCommandArgs))]
public class ItemChatCommandPlugIn : ChatCommandPlugInBase<ItemChatCommandArgs>
{
    private const string Command = "/item";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.GameMaster;

    /// <inheritdoc />
    protected override async ValueTask DoHandleCommandAsync(Player player, ItemChatCommandArgs arguments)
    {
        if (player.CurrentMap is not { } map || GameMasterItems.Create(player, arguments) is not { } item)
        {
            return;
        }

        var context = player.GameContext;
        var drop = new DroppedItem(item, map.Terrain.GetRandomCoordinate(player.Position, 1), map, context.Configuration.ItemDropDuration, [player], context.Clock);
        if (await map.TryAddDropAsync(drop).ConfigureAwait(false))
        {
            var description = item.ToString();
            Show(player, () => PlayerMessage.ItemCreatedResult, this.Key, description[(description.IndexOf(':', StringComparison.Ordinal) + 2)..]);
        }
    }
}
