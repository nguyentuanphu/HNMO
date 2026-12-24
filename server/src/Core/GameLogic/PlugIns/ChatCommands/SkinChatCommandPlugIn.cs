// <copyright file="SkinChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;

/// <summary>Lets a game master look like a monster.</summary>
/// <remarks>Unconfirmed: the number isn't checked, and 0 gives the own look back.</remarks>
[Guid("4735CC2C-9E5D-457A-92CB-9D765F74FDFB")]
[PlugIn]
[ChatCommandHelp(Command, typeof(SkinChatCommandArgs))]
public class SkinChatCommandPlugIn : ChatCommandPlugInBase<SkinChatCommandArgs>
{
    private const string Command = "/skin";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.GameMaster;

    /// <inheritdoc />
    protected override ValueTask DoHandleCommandAsync(Player player, SkinChatCommandArgs arguments) => player.SetSkinAsync(Math.Max((short)0, arguments.SkinNumber));
}
