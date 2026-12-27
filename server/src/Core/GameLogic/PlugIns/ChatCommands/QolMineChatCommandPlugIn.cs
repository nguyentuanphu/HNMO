// <copyright file="QolMineChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.Properties;

/// <summary>Handles <c>/qolmine</c> alias for mining ores and jewels.</summary>
[Guid("9f3c4d5e-6a7b-4c8d-0e9f-1a2b3c4d5e6f")]
[PlugIn]
[Display(Name = nameof(PlugInResources.QolMineChatCommandPlugIn_Name), Description = nameof(PlugInResources.QolMineChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(EmptyChatCommandArgs))]
public class QolMineChatCommandPlugIn : ChatCommandPlugInBase<EmptyChatCommandArgs>
{
    private const string Command = "/qolmine";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.Normal;

    /// <inheritdoc />
    protected override async ValueTask DoHandleCommandAsync(Player player, EmptyChatCommandArgs arguments)
    {
        if (QolPlugIn.Find(player.GameContext) is not { } plugIn)
        {
            player.ShowMessage(() => player.GetText("Mining is currently disabled.", "Tính năng đào khoáng đang tắt."));
            return;
        }

        var (_, message) = await plugIn.TryMineAsync(player).ConfigureAwait(false);
        player.ShowMessage(() => message);
    }
}
