// <copyright file="AddStatChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlayerActions.Character;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.Properties;

/// <summary>Adds free points to a stat.</summary>
/// <remarks>It adds all of the points, or none if there are too few of them or if the stat would be too high.</remarks>
[Guid("042EC5C6-27C8-4E00-A48B-C5458EDEA0BC")]
[PlugIn]
[Display(Name = nameof(PlugInResources.AddStatChatCommandPlugIn_Name), Description = nameof(PlugInResources.AddStatChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(AddStatChatCommandArgs))]
public class AddStatChatCommandPlugIn : ChatCommandPlugInBase<AddStatChatCommandArgs>
{
    private const string Command = "/add";
    private static readonly IncreaseStatsAction Action = new();

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.Normal;

    /// <summary>Adds free points to a stat, or tells the player why that isn't possible.</summary>
    /// <param name="player">The player.</param>
    /// <param name="name">The short name of the stat.</param>
    /// <param name="amount">The points.</param>
    /// <returns>The task.</returns>
    internal static ValueTask AddAsync(Player player, string name, ushort amount)
    {
        if (player.SelectedCharacter is not { } character || player.Attributes is not { } attributes)
        {
            return default;
        }

        if (StatNames.Find(player, name, out var error) is not { Attribute: { } stat, IncreasableByPlayer: true } definition)
        {
            Show(player, error, name);
        }
        else if (player.CurrentMiniGame is not null && amount > 1)
        {
            player.ShowMessage(() => PlayerMessage.AddingMultiplePointsWhileMiniGameNotAllowed);
        }
        else if (amount > character.LevelUpPoints)
        {
            player.ShowMessage(() => PlayerMessage.NotEnoughLevelUpPointsAvailable);
        }
        else if (attributes[stat] + amount > StatNames.GetMaximum(definition))
        {
            Show(player, () => PlayerMessage.MaximumAttributeValueReachedFormat, StatNames.GetMaximum(definition), stat.Designation);
        }
        else if (amount > 0)
        {
            return Action.IncreaseStatsAsync(player, stat, amount);
        }

        return default;
    }

    /// <inheritdoc />
    protected override ValueTask DoHandleCommandAsync(Player player, AddStatChatCommandArgs arguments) => AddAsync(player, arguments.Stat, arguments.Amount);
}
