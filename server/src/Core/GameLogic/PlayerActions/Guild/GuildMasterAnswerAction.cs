// <copyright file="GuildMasterAnswerAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Guild;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views.Guild;

/// <summary>Handles what a player answers to the NPC for guilds.</summary>
public class GuildMasterAnswerAction
{
    /// <summary>Handles the answer.</summary>
    /// <param name="player">The player.</param>
    /// <param name="answer">The answer.</param>
    /// <returns>The task.</returns>
    /// <remarks>Unconfirmed: the NPC names the level when the player wants to found a guild, not when it's spoken to.</remarks>
    public async ValueTask ProcessAnswerAsync(Player player, Answer answer)
    {
        if (answer == Answer.ShowDialog)
        {
            var minimum = GuildLimitsPlugIn.GetMinimumCreateLevel(player.GameContext);
            if (CanCreateGuild(player) && player.Attributes?[Stats.Level] < minimum)
            {
                player.ShowMessage(() => string.Format(PlayerMessage.Culture, PlayerMessage.GuildCreationNeedsLevel, minimum));
            }
            else if (CanCreateGuild(player))
            {
                player.Show<IShowGuildCreationDialogPlugIn>(x => x.ShowGuildCreationDialogAsync());
            }
        }
        else if (player.OpenedNpc?.Definition.NpcWindow == NpcWindow.GuildMaster)
        {
            await player.RunPersistenceExclusiveAsync(() => CloseNpcDialogAction.CloseAsync(player)).ConfigureAwait(false);
        }
        else
        {
            // There is nothing to close.
        }
    }

    /// <summary>Determines whether a player is where a guild can be founded.</summary>
    /// <param name="player">The player.</param>
    /// <returns><c>true</c> if so.</returns>
    /// <remarks>
    /// Unconfirmed: the specification only names the state <see cref="PlayerState.EnteredWorld"/>. But during the dialog with the NPC,
    /// which asks for all this, the state is <see cref="PlayerState.NpcDialogOpened"/>.
    /// </remarks>
    internal static bool CanCreateGuild(Player player)
        => player.IsAlive
            && (player.PlayerState.CurrentState == PlayerState.EnteredWorld
                || (player.PlayerState.CurrentState == PlayerState.NpcDialogOpened && player.OpenedNpc?.Definition.NpcWindow == NpcWindow.GuildMaster));
}
