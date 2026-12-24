// <copyright file="KanturuGatewayAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.MiniGames;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views.MiniGames;
using HNMO.GameLogic.Views.NPC;

/// <summary>What a player can do at the gateway to the Kanturu event.</summary>
public class KanturuGatewayAction
{
    private const byte GameLevel = 1;
    private const byte NoTicket = 0xFF;

    /// <summary>The square of 5.5 tiles.</summary>
    private const double SquaredTalkRange = 30.25;

    /// <summary>Tells a player at the gateway how the event stands.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The task.</returns>
    public async ValueTask ShowInfoAsync(Player player)
    {
        if (await EnsureInTalkRangeAsync(player).ConfigureAwait(false))
        {
            await AnswerAsync(player).ConfigureAwait(false);
        }
    }

    /// <summary>Lets a player at the gateway enter the event or the open tower.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The task.</returns>
    /// <remarks>If it works, the player only gets the new map.</remarks>
    public async ValueTask TryEnterAsync(Player player)
    {
        if (player.SelectedCharacter?.CharacterClass is null || !await EnsureInTalkRangeAsync(player).ConfigureAwait(false))
        {
            return;
        }

        var definition = FindDefinition(player.GameContext);
        if (definition is not null && KanturuStartPlugIn.Find(player.GameContext) is { } start)
        {
            await start.GetMiniGameContextAsync(player.GameContext, definition).ConfigureAwait(false);
        }

        var (result, isFromGame) = (EnterResult.Failed, false);
        await player.RunPersistenceExclusiveAsync(async () => (result, isFromGame) = await EnterMiniGameAction.EnterAsync(player, MiniGameType.Kanturu, GameLevel, NoTicket).ConfigureAwait(false)).ConfigureAwait(false);
        if (result != EnterResult.Success)
        {
            // Without a text, the game is full, or it was closed just now.
            if (!isFromGame || result is not (EnterResult.Full or EnterResult.NotOpen))
            {
                ShowReason(player, definition, result);
            }

            player.Show<IKanturuEventViewPlugIn>(x => x.ShowEnterResultAsync(false));
        }
    }

    /// <summary>Checks whether a player is near enough.</summary>
    /// <param name="player">The player.</param>
    /// <param name="npc">The gateway.</param>
    /// <returns><c>true</c> up to 5.5 tiles in a straight line.</returns>
    internal static bool IsInTalkRange(Player player, NonPlayerCharacter npc)
        => player.CurrentMap == npc.CurrentMap && player.Position.EuclideanDistanceSquaredTo(npc.Position) <= SquaredTalkRange;

    /// <summary>Shows how the event stands. Without the event there is no answer.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The task.</returns>
    internal static async ValueTask AnswerAsync(Player player)
    {
        var context = player.GameContext;
        if (KanturuStartPlugIn.Find(context) is not { } start || FindDefinition(context) is not { } definition)
        {
            return;
        }

        var game = await start.GetMiniGameContextAsync(context, definition).ConfigureAwait(false) as KanturuGame;
        var now = context.Clock.UtcNow;
        var info = game?.GetInfo()
            ?? (start.GetTowerEnd(now) is { } end
                ? new(KanturuState.Tower, 1, true, 0, end - now)
                : new(KanturuState.Standby, 1, false, 0, await start.GetDurationUntilNextStartAsync(context, definition).ConfigureAwait(false) ?? TimeSpan.Zero));
        player.Show<IKanturuEventViewPlugIn>(x => x.ShowStateInfoAsync(info.State, info.Detail, info.CanEnter, info.PlayerCount, info.Time));
    }

    private static MiniGameDefinition? FindDefinition(IGameContext context)
        => context.Configuration.MiniGameDefinitions.FirstOrDefault(x => x.Type == MiniGameType.Kanturu && x.GameLevel == GameLevel && x.IsAvailable(context));

    /// <summary>Checks whether the player still talks to the gateway. If the player has gone too far, the dialog is closed without an answer.</summary>
    private static async ValueTask<bool> EnsureInTalkRangeAsync(Player player)
    {
        var isThere = false;
        await player.RunPersistenceExclusiveAsync(async () =>
        {
            if (player.OpenedNpc is not { } npc || !KanturuGatewayPlugIn.IsGateway(npc))
            {
                return;
            }

            isThere = IsInTalkRange(player, npc);
            if (!isThere)
            {
                await CloseNpcDialogAction.CloseAsync(player).ConfigureAwait(false);
            }
        }).ConfigureAwait(false);
        return isThere;
    }

    /// <summary>Shows why a player can't enter. The gateway says it, except if the map refuses the player.</summary>
    private static void ShowReason(Player player, MiniGameDefinition? definition, EnterResult result)
    {
        if (definition is not null && result == EnterResult.Failed && !player.IsInGuildWar && IsMapRefused(player, definition, out var missing))
        {
            player.ShowMessage(() => missing);
            return;
        }

        var reason = player.GetText(() => GetReason(player, definition, result));
        if (player.OpenedNpc is { } npc)
        {
            player.Show<IShowMessageOfObjectPlugIn>(x => x.ShowMessageOfObjectAsync(reason, npc));
        }
        else
        {
            player.ShowMessage(() => reason);
        }
    }

    private static string GetReason(Player player, MiniGameDefinition? definition, EnterResult result)
    {
        if (definition is null)
        {
            return PlayerMessage.MiniGameEnterFailed;
        }

        var (minimum, maximum) = definition.GetLevelRange(player);
        return result switch
        {
            EnterResult.NotOpen => string.Format(PlayerMessage.Culture, PlayerMessage.MiniGameNotOpenFormat, definition.Name),
            EnterResult.CharacterLevelTooLow => string.Format(PlayerMessage.Culture, PlayerMessage.MiniGameCharacterLevelTooLowFormat, minimum),
            EnterResult.CharacterLevelTooHigh => string.Format(PlayerMessage.Culture, PlayerMessage.MiniGameCharacterLevelTooHighFormat, maximum),
            EnterResult.NotEnoughMoney => string.Format(PlayerMessage.Culture, PlayerMessage.MiniGameEntranceFeeRequiredFormat, definition.EntranceFee),
            EnterResult.PlayerKillerCantEnter => PlayerMessage.MiniGamePlayerKillersCantEnter,
            EnterResult.Failed when player.IsInGuildWar => PlayerMessage.MiniGameNotDuringGuildWar,
            _ => PlayerMessage.MiniGameEnterFailed,
        };
    }

    private static bool IsMapRefused(Player player, MiniGameDefinition definition, out string reason)
    {
        reason = string.Empty;
        return player.GameContext.MiniGames.TryGetRunningMiniGame(definition, player)?.SkipMapEntryRequirements is not true
            && definition.Entrance?.Map?.TryGetRequirementError(player, out reason!) is true;
    }
}
