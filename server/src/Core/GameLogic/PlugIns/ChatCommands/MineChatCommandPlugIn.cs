// <copyright file="MineChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.Properties;

/// <summary>Handles <c>/mine</c> to mine ores and jewels on configured maps.</summary>
[Guid("6c8e3a29-9b41-4e22-a315-7d2e4f5a9c22")]
[PlugIn]
[Display(Name = nameof(PlugInResources.MineChatCommandPlugIn_Name), Description = nameof(PlugInResources.MineChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(EmptyChatCommandArgs))]
public class MineChatCommandPlugIn : ChatCommandPlugInBase<EmptyChatCommandArgs>
{
    private const string Command = "/mine";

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
