// <copyright file="GetResetsChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Resets;

/// <summary>Shows the number of resets of a character to a game master.</summary>
[Guid("26ACF6A9-346A-49DF-8583-EA610F6E3AEA")]
[PlugIn]
[Display(Name = nameof(PlugInResources.GetResetsChatCommandPlugIn_Name), Description = nameof(PlugInResources.GetResetsChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(TargetChatCommandArgs))]
public class GetResetsChatCommandPlugIn : TargetChatCommandPlugInBase<TargetChatCommandArgs>, IDisabledByDefault
{
    private const string Command = "/getresets";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    protected override ValueTask HandleTargetAsync(Player player, Player target, Character character, ItemAwareAttributeSystem attributes, TargetChatCommandArgs arguments)
    {
        if (ResetOptionsPlugIn.Find(player.GameContext)?.Configuration is null
            && ResetFeaturePlugIn.Find(player.GameContext)?.Configuration is null)
        {
            player.ShowMessage(() => PlayerMessage.ResetSystemInactive);
            return default;
        }

        Show(player, () => PlayerMessage.ResetsInfo, character.Name, (int)attributes[Stats.Resets]);
        return default;
    }
}
