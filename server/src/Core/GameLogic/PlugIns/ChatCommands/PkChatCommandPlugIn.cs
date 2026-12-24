// <copyright file="PkChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.Properties;

/// <summary>Lets a game master make somebody a hero or an outlaw.</summary>
/// <remarks>Unconfirmed: the number of murders can't be 0, also not for a hero, who gets the usual hour.</remarks>
[Guid("30B7EFF0-33EE-4136-BEB0-BE503B748DC6")]
[PlugIn]
[ChatCommandHelp(Command, typeof(PkChatCommandArgs))]
public class PkChatCommandPlugIn : ChatCommandPlugInBase<PkChatCommandArgs>
{
    private const string Command = "/pk";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.GameMaster;

    /// <inheritdoc />
    protected override async ValueTask DoHandleCommandAsync(Player player, PkChatCommandArgs arguments)
    {
        const int lowest = HeroState.Hero - HeroState.Normal;
        const int highest = HeroState.PlayerKiller2ndStage - HeroState.Normal;
        if (arguments.Level is < lowest or > highest)
        {
            Show(player, () => PlayerMessage.PlayerKillLevelRangeError, lowest, highest);
            return;
        }

        if (arguments.Count <= 0)
        {
            player.ShowMessage(() => PlayerMessage.PlayerKillCountMustBePositive);
            return;
        }

        if (await FindTargetAsync(player, arguments.CharacterName).ConfigureAwait(false) is not { } target)
        {
            return;
        }

        var state = HeroState.Normal + arguments.Level;
        var seconds = state > HeroState.Normal ? player.GameContext.OutlawRules.GetPointsOfCommand(state) : state < HeroState.Normal ? HeroFading.StateSeconds : 0;
        target.ChangeHeroStatus(_ => new(state, seconds, arguments.Count));
        Show(player, () => PlayerMessage.PlayerKillStateChangeResult, this.Key, target.Name, state, arguments.Count, (int)Math.Round(seconds / 60.0));
    }
}
