// <copyright file="BotMiniGameHandler.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.PlayerActions.MiniGames;
using HNMO.GameLogic.PlugIns.PeriodicTasks;

/// <summary>
/// Controls whether server-side bots may enter scheduled mini game events (Blood Castle, Devil Square)
/// based on the host's per-season <see cref="BotConfiguration.EventTimetableEnabled"/> switch.
/// Disabled by default so bots stay outside in regular world maps unless the host opts in.
/// </summary>
internal static class BotMiniGameHandler
{
    private static readonly EnterMiniGameAction EnterAction = new();

    /// <summary>
    /// Returns an empty list because bots do not follow party leaders into mini game events.
    /// </summary>
    /// <param name="player">The player about to enter a mini game.</param>
    /// <returns>An empty list.</returns>
    internal static IReadOnlyList<OfflinePlayer> SnapshotPartyBots(Player player)
    {
        return [];
    }

    /// <summary>
    /// No-op because bots do not follow party leaders into mini game events.
    /// </summary>
    /// <param name="leader">The party leader who entered the mini game.</param>
    /// <param name="bots">The snapshot taken before the entry.</param>
    /// <param name="definition">The definition of the entered mini game.</param>
    /// <param name="miniGame">The mini game instance the leader entered.</param>
    internal static void BringPartyBotsAlong(Player leader, IReadOnlyList<OfflinePlayer> bots, MiniGameDefinition definition, MiniGameContext miniGame)
    {
    }

    /// <summary>
    /// Returns the number of active bots currently logged into <paramref name="gameContext"/>.
    /// </summary>
    internal static int CountActiveBotsOnRealm(IGameContext gameContext) => Math.Max(0, gameContext.BotLoggedInPlayerCount);

    /// <summary>
    /// Determines whether a bot may enter a mini game event at <paramref name="utcNow"/> with explicit occupancy figures,
    /// reading per-season host settings from <see cref="BotFeaturePlugIn.Configuration"/> (defaults to disabled)
    /// and converting <paramref name="utcNow"/> to <see cref="IGameContext.ServerTimeZone"/>.
    /// </summary>
    internal static bool IsEligible(
        Player bot,
        MiniGameDefinition definition,
        DateTimeOffset utcNow,
        int currentPlayersInEvent,
        int currentBotsInEvent,
        int totalActiveBotsOnRealm,
        out string reason)
    {
        var settings = BotEventTimetableSettings.Disabled;
        if (bot.GameContext.FeaturePlugIns.GetPlugIn<BotFeaturePlugIn>()?.Configuration is { } botConfig)
        {
            var realmMaxPlayers = bot.GameContext is IGameServerContext serverContext && serverContext.ServerConfiguration.MaximumPlayers > 0
                ? serverContext.ServerConfiguration.MaximumPlayers
                : 100;
            var isHostLinked = HostFeatureSource.Current()?.IsLinked ?? DeveloperHub.IsHostLinkedToHub().IsLinked;
            settings = new BotEventTimetableSettings(
                Enabled: botConfig.EventTimetableEnabled,
                PresetId: botConfig.EventTimetablePreset,
                ReservedSlotsForRealPlayers: Math.Clamp(botConfig.ReservedEventSlotsForRealPlayers, 1, 20),
                RealmMaxPlayers: realmMaxPlayers,
                IsHostLinked: isHostLinked);
        }

        var eventKey = BotEventTimetablePolicy.ToEventKey(definition.Type);
        return BotEventTimetablePolicy.CanBotEnterEvent(
            settings,
            eventKey,
            utcNow,
            currentPlayersInEvent,
            currentBotsInEvent,
            definition.MaximumPlayerCount,
            totalActiveBotsOnRealm,
            out reason,
            bot.GameContext.ServerTimeZone);
    }

    /// <summary>
    /// Attempts to enter an open scheduled Blood Castle or Devil Square event matching the bot's level
    /// through <see cref="EnterMiniGameAction"/> when <see cref="BotConfiguration.EventTimetableEnabled"/> is on.
    /// Returns <see langword="true"/> if the bot entered an event.
    /// </summary>
    internal static async ValueTask<bool> TryEnterScheduledEventAsync(Player bot, DateTimeOffset utcNow)
    {
        if (bot.CurrentMiniGame is not null
            || bot.SelectedCharacter?.CharacterClass is null
            || bot.GameContext.FeaturePlugIns.GetPlugIn<BotFeaturePlugIn>()?.Configuration is not { EventTimetableEnabled: true })
        {
            return false;
        }

        var level = (int)(bot.Attributes?[Stats.Level] ?? 0);
        var isSpecial = bot.SelectedCharacter.IsSpecialCharacter();
        var totalBots = CountActiveBotsOnRealm(bot.GameContext);

        foreach (var definition in bot.GameContext.Configuration.MiniGameDefinitions)
        {
            if (BotEventTimetablePolicy.ToEventKey(definition.Type) is null
                || !definition.IsAvailable()
                || (definition.RequiresMasterClass && !bot.SelectedCharacter.CharacterClass.IsMasterClass))
            {
                continue;
            }

            var minLevel = isSpecial ? definition.MinimumSpecialCharacterLevel : definition.MinimumCharacterLevel;
            var maxLevel = isSpecial ? definition.MaximumSpecialCharacterLevel : definition.MaximumCharacterLevel;
            if (level < minLevel || level > maxLevel)
            {
                continue;
            }

            var runningGame = bot.GameContext.MiniGames.TryGetRunningMiniGame(definition, null);
            if (runningGame is null && definition.MapCreationPolicy == MiniGameMapCreationPolicy.Shared)
            {
                var strategy = bot.GameContext.PlugInManager.GetStrategy<MiniGameType, IPeriodicMiniGameStartPlugIn>(definition.Type);
                if (strategy is not null
                    && await strategy.GetDurationUntilNextStartAsync(bot.GameContext, definition).ConfigureAwait(false) != TimeSpan.Zero)
                {
                    continue;
                }
            }

            int humans = 0;
            int botsInEvent = 0;
            runningGame?.GetOccupancy(out humans, out botsInEvent);

            if (!IsEligible(bot, definition, utcNow, humans, botsInEvent, totalBots, out _))
            {
                continue;
            }

            if (EnterMiniGameAction.IsBusy(bot, definition.Type))
            {
                return false;
            }

            await EnterAction.TryEnterMiniGameAsync(bot, definition.Type, definition.GameLevel, 0xFF).ConfigureAwait(false);
            if (bot.CurrentMiniGame is not null)
            {
                return true;
            }
        }

        return false;
    }
}
