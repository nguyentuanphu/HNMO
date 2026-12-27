// <copyright file="ChaosCastleSurvivalChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.Properties;

/// <summary>Handles <c>/ccs</c> for Chaos Castle Survival status or entry.</summary>
[Guid("1b7e4d10-3c92-48a5-8e41-52a6f90d1103")]
[PlugIn]
[Display(Name = nameof(PlugInResources.ChaosCastleSurvivalChatCommandPlugIn_Name), Description = nameof(PlugInResources.ChaosCastleSurvivalChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(EmptyChatCommandArgs))]
public class ChaosCastleSurvivalChatCommandPlugIn : ChatCommandPlugInBase<EmptyChatCommandArgs>
{
    private const string Command = "/ccs";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.Normal;

    /// <inheritdoc />
    protected override async ValueTask DoHandleCommandAsync(Player player, EmptyChatCommandArgs arguments)
    {
        var msg = await player.GameContext.EventRules.HandleEventCommandAsync(player, "ccs").ConfigureAwait(false);
        player.ShowMessage(() => msg);
    }
}
