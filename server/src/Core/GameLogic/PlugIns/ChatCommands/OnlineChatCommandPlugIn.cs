// <copyright file="OnlineChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.Properties;

/// <summary>Tells a game master how many are in the game.</summary>
/// <remarks>Only those of this server count. Unconfirmed: game masters aren't players.</remarks>
[Guid("6693ABA3-7B35-4800-815B-096F3420E998")]
[PlugIn]
[Display(Name = nameof(PlugInResources.OnlineChatCommandPlugIn_Name), Description = nameof(PlugInResources.OnlineChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(EmptyChatCommandArgs))]
public class OnlineChatCommandPlugIn : ChatCommandPlugInBase<EmptyChatCommandArgs>
{
    private const string Command = "/online";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.GameMaster;

    /// <inheritdoc />
    protected override async ValueTask DoHandleCommandAsync(Player player, EmptyChatCommandArgs arguments)
    {
        var players = (await player.GameContext.GetPlayersAsync().ConfigureAwait(false)).Select(x => x.SelectedCharacter).OfType<Character>().ToList();
        var gameMasters = players.Count(x => x.CharacterStatus >= CharacterStatus.GameMaster);
        Show(player, () => PlayerMessage.OnlineCountInfo, this.Key, gameMasters, players.Count - gameMasters);
    }
}
