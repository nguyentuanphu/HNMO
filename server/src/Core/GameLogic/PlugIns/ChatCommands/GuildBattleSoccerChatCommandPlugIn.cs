// <copyright file="GuildBattleSoccerChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlayerActions.Guild;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.Properties;

/// <summary>Challenges a guild to a match of battle soccer.</summary>
[Guid("A456F032-CE7D-4EA5-8EB2-96C2B04C70D1")]
[PlugIn]
[Display(Name = nameof(PlugInResources.GuildBattleSoccerChatCommandPlugIn_Name), Description = nameof(PlugInResources.GuildBattleSoccerChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(GuildWarChatCommandArgs))]
public class GuildBattleSoccerChatCommandPlugIn : ChatCommandPlugInBase<GuildWarChatCommandArgs>
{
    private const string Command = "/battlesoccer";
    private static readonly GuildWarRequestAction Action = new();

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.Normal;

    /// <inheritdoc />
    protected override ValueTask DoHandleCommandAsync(Player player, GuildWarChatCommandArgs arguments)
        => Action.RequestBattleSoccerAsync(player, arguments.GuildName);
}
