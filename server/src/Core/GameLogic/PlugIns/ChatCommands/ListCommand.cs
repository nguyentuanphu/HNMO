// <copyright file="ListCommand.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.Properties;

/// <summary>Tells which commands there are.</summary>
/// <remarks>Each one has its own line, with its values.</remarks>
[Guid("A5B0A3E5-BB2A-4287-821A-CD97714FE209")]
[PlugIn]
[Display(Name = nameof(PlugInResources.ListCommand_Name), Description = nameof(PlugInResources.ListCommand_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(EmptyChatCommandArgs))]
public class ListCommand : ChatCommandPlugInBase<EmptyChatCommandArgs>
{
    private const string Command = "/list";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.Normal;

    /// <inheritdoc />
    protected override ValueTask DoHandleCommandAsync(Player player, EmptyChatCommandArgs arguments)
    {
        foreach (var command in player.GetAvailableChatCommands())
        {
            player.ShowMessage(command.GetUsage);
        }

        return default;
    }
}
