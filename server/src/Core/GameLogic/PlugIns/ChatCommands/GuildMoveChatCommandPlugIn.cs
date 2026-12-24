// <copyright file="GuildMoveChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.Properties;

/// <summary>Moves all members of a guild to a place.</summary>
[Guid("9163C3EA-6722-4E55-A109-20C163C05266")]
[PlugIn]
[Display(Name = nameof(PlugInResources.GuildMoveChatCommandPlugIn_Name), Description = nameof(PlugInResources.GuildMoveChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(GuildMoveChatCommandArgs))]
public class GuildMoveChatCommandPlugIn : ChatCommandPlugInBase<GuildMoveChatCommandArgs>
{
    private const string Command = "/guildmove";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.GameMaster;

    /// <inheritdoc />
    protected override async ValueTask DoHandleCommandAsync(Player player, GuildMoveChatCommandArgs arguments)
    {
        if (GameMasterMove.FindMap(player, arguments.Map) is not { } map)
        {
            return;
        }

        foreach (var member in await GuildMembers.FindAsync(player, arguments.GuildName).ConfigureAwait(false))
        {
            GameMasterMove.Start(player, this.Key, member, GameMasterMove.GetGate(map, arguments.X, arguments.Y));
        }
    }
}
