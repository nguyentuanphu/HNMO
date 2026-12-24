// <copyright file="TeleportChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.Properties;

/// <summary>Puts a game master to another place of its map.</summary>
/// <remarks>Unconfirmed: it can also be a place where nobody can walk.</remarks>
[Guid("ABFE2440-E765-4F17-A588-BD9AE3799886")]
[PlugIn]
[Display(Name = nameof(PlugInResources.TeleportChatCommandPlugIn_Name), Description = nameof(PlugInResources.TeleportChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(CoordinatesCommandArgs))]
public class TeleportChatCommandPlugIn : ChatCommandPlugInBase<CoordinatesCommandArgs>
{
    private const string Command = "/teleport";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.GameMaster;

    /// <inheritdoc />
    protected override ValueTask DoHandleCommandAsync(Player player, CoordinatesCommandArgs arguments) => player.TeleportAsync(new(arguments.X, arguments.Y));
}
