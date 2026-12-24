// <copyright file="HelpCommand.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.Properties;

/// <summary>Tells how a command is written.</summary>
/// <remarks>A command which the character may not use doesn't exist for it.</remarks>
[Guid("EFE9399A-9A14-4B94-BBC1-20718584C4C2")]
[PlugIn]
[Display(Name = nameof(PlugInResources.HelpCommand_Name), Description = nameof(PlugInResources.HelpCommand_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(HelpChatCommandArgs))]
public class HelpCommand : ChatCommandPlugInBase<HelpChatCommandArgs>
{
    private const string Command = "/help";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.Normal;

    /// <inheritdoc />
    protected override ValueTask DoHandleCommandAsync(Player player, HelpChatCommandArgs arguments)
    {
        var name = arguments.CommandName ?? string.Empty;
        if (player.GetAvailableChatCommands().FirstOrDefault(x => x.Key.TrimStart('/').Equals(name.TrimStart('/'), StringComparison.OrdinalIgnoreCase)) is { } command)
        {
            player.ShowMessage(command.GetUsage);
        }
        else
        {
            Show(player, () => PlayerMessage.CommandDoesNotExist, name);
        }

        return default;
    }
}
