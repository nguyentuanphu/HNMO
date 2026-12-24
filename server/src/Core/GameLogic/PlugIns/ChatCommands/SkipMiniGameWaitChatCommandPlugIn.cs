// <copyright file="SkipMiniGameWaitChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.Properties;

/// <summary>Ends the waiting in the mini game of a game master.</summary>
[Guid("97C963ED-7CDC-4D46-90BF-26F6E45B83FF")]
[PlugIn]
[Display(Name = nameof(PlugInResources.SkipMiniGameWaitChatCommandPlugIn_Name), Description = nameof(PlugInResources.SkipMiniGameWaitChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(EmptyChatCommandArgs))]
public class SkipMiniGameWaitChatCommandPlugIn : ChatCommandPlugInBase<EmptyChatCommandArgs>
{
    private const string Command = "/skipwait";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.GameMaster;

    /// <inheritdoc />
    protected override ValueTask DoHandleCommandAsync(Player player, EmptyChatCommandArgs arguments)
    {
        if (player.CurrentMiniGame is not { } game)
        {
            player.ShowMessage(() => PlayerMessage.SkipWaitNotInMiniGame);
        }
        else if (game is not HostedMiniGame hosted || !hosted.SkipCurrentWait())
        {
            player.ShowMessage(() => PlayerMessage.SkipWaitNothingToSkip);
        }
        else
        {
            player.ShowMessage(() => PlayerMessage.SkipWaitRequested);
            foreach (var other in game.Players.Where(x => x != player))
            {
                Show(other, () => PlayerMessage.SkipWaitAnnouncedFormat, player.Name);
            }
        }

        return default;
    }
}
