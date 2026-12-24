// <copyright file="StartKanturuEventChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.Properties;

/// <summary>Starts the Kanturu event.</summary>
/// <remarks>An open tower of refinement closes before the event.</remarks>
[Guid("D20A5A0E-993D-48BA-882B-9E7D54B31529")]
[PlugIn]
[Display(Name = nameof(PlugInResources.StartKanturuEventChatCommandPlugIn_Name), Description = nameof(PlugInResources.StartKanturuEventChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(EmptyChatCommandArgs))]
public class StartKanturuEventChatCommandPlugIn : ChatCommandPlugInBase<EmptyChatCommandArgs>
{
    private const string Command = "/startkanturu";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.GameMaster;

    /// <inheritdoc />
    protected override ValueTask DoHandleCommandAsync(Player player, EmptyChatCommandArgs arguments)
    {
        GameMasterEvents.Start(player, MiniGameType.Kanturu);
        return default;
    }
}
