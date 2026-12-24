// <copyright file="ResetStatsChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Resets;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.Properties;

/// <summary>Lets a player spend the points of its character anew.</summary>
[Guid("A1B2C3D4-E5F6-7890-ABCD-EF1234567891")]
[PlugIn]
[Display(Name = nameof(PlugInResources.ResetStatsChatCommandPlugIn_Name), Description = nameof(PlugInResources.ResetStatsChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(EmptyChatCommandArgs))]
public class ResetStatsChatCommandPlugIn : ChatCommandPlugInBase<EmptyChatCommandArgs>
{
    private const string Command = "/resetstats";

    private static readonly ResetStatsAction Action = new();

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.Normal;

    /// <inheritdoc />
    protected override ValueTask DoHandleCommandAsync(Player player, EmptyChatCommandArgs arguments)
    {
        if (StatResetFeaturePlugIn.Find(player.GameContext) is { Configuration.ChatCommandEnabled: false })
        {
            player.ShowMessage(() => PlayerMessage.StatResetChatCommandDisabled);
            return default;
        }

        return Action.ResetStatsAsync(player);
    }
}
