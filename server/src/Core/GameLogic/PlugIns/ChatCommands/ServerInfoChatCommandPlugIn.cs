// <copyright file="ServerInfoChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.Properties;

/// <summary>Handles <c>/srvinfo</c> to print single-line realm rates, balances, and request status.</summary>
[Guid("8e2b3c4d-5f6a-4b7c-9d8e-0f1a2b3c4d5e")]
[PlugIn]
[Display(Name = nameof(PlugInResources.ServerInfoChatCommandPlugIn_Name), Description = nameof(PlugInResources.ServerInfoChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(EmptyChatCommandArgs))]
public class ServerInfoChatCommandPlugIn : ChatCommandPlugInBase<EmptyChatCommandArgs>
{
    private const string Command = "/srvinfo";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.Normal;

    /// <inheritdoc />
    protected override ValueTask DoHandleCommandAsync(Player player, EmptyChatCommandArgs arguments)
    {
        if (QolPlugIn.Find(player.GameContext) is not { } plugIn)
        {
            player.ShowMessage(() => player.GetText("Server info command is disabled.", "Lệnh thông tin máy chủ đang tắt."));
            return default;
        }

        var (_, line) = plugIn.BuildServerInfoLine(player);
        player.ShowMessage(() => line);
        return default;
    }
}
