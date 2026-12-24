// <copyright file="StartEventChatCommandPlugIn.cs" company="HNMO">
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

/// <summary>Starts an event by its short name.</summary>
[Guid("9E10C7A1-4F6D-4B58-902A-31E84A810F02")]
[PlugIn]
[Display(Name = nameof(PlugInResources.StartEventChatCommandPlugIn_Name), Description = nameof(PlugInResources.StartEventChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(StartEventChatCommandArgs))]
public class StartEventChatCommandPlugIn : ChatCommandPlugInBase<StartEventChatCommandArgs>
{
    private const string Command = "/startevent";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.GameMaster;

    /// <inheritdoc />
    protected override ValueTask DoHandleCommandAsync(Player player, StartEventChatCommandArgs arguments)
    {
        var type = arguments.Event switch
        {
            "bc" => MiniGameType.BloodCastle,
            "cc" => MiniGameType.ChaosCastle,
            "ds" => MiniGameType.DevilSquare,
            "it" => MiniGameType.IllusionTemple,
            _ => MiniGameType.Kanturu,
        };
        GameMasterEvents.Start(player, type);
        return default;
    }
}
