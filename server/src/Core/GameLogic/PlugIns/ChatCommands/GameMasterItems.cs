// <copyright file="GameMasterItems.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.Globalization;
using HNMO.GameLogic.Administration;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.Properties;
using HNMO.Interfaces;

/// <summary>Makes items for a game master.</summary>
internal static class GameMasterItems
{
    /// <summary>Makes an item. If that isn't possible, the game master is told why.</summary>
    /// <param name="player">The game master.</param>
    /// <param name="wish">What it should be like.</param>
    /// <returns>The item; <c>null</c> if there can't be such an item.</returns>
    public static TemporaryItem? Create(Player player, ItemChatCommandArgs wish)
    {
        var context = player.GameContext;
        var specification = new ItemSpecification(wish.Group, wish.Number, wish.Level, wish.HasSkill, wish.HasLuck, wish.OptionLevel, wish.ExcellentOptions, wish.AncientSet, wish.AncientBonusLevel);
        if (GameMasterItemFactory.FindDefinition(context, specification) is not { } definition)
        {
            Tell(player, () => PlayerMessage.ItemGroupNumberNotExists, wish.Group, wish.Number);
            return null;
        }

        if (wish.Level > definition.MaximumItemLevel)
        {
            Tell(player, () => PlayerMessage.ItemLevelExceeded, definition.MaximumItemLevel);
            return null;
        }

        if (GameMasterItemFactory.GetMistake(definition, specification) is { } mistake)
        {
            Tell(player, () => player.GetText("This item can't have this value for {0}.", "Vật phẩm này không thể có giá trị này cho {0}."), mistake);
            return null;
        }

        return GameMasterItemFactory.CreateNewItem(context, definition, specification);
    }

    private static void Tell(Player player, Func<string> getFormat, params object?[] values)
        => player.ShowMessage(() => string.Format(CultureInfo.InvariantCulture, getFormat(), values));
}
