// <copyright file="GameMasterEventActions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Administration;

using System.Globalization;
using System.Runtime.CompilerServices;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.PlayerActions.MiniGames;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.Interfaces;

/// <summary>What an administrator can do with the events of a running game.</summary>
public static class GameMasterEventActions
{
    // One at a time for each running game.
    private static readonly ConditionalWeakTable<IGameContext, SemaphoreSlim> Turns = [];

    /// <summary>Starts the mini games of a type which are for everybody.</summary>
    /// <param name="context">The running game.</param>
    /// <param name="type">The type.</param>
    /// <param name="restart">If set to <c>true</c>, the running games are stopped before. Otherwise nothing starts while there are some.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <param name="expectedEvent">The event as it was seen before. If it isn't like that any more, nothing starts.</param>
    /// <returns>The result.</returns>
    /// <remarks>
    /// The plug-in begins them the next time it looks what there is to do. It waits until everybody has left the running games, so nobody
    /// in them may wait for this. Two starts in the same running game wait for each other.
    /// </remarks>
    public static async ValueTask<GameServerAdminResult> StartAsync(IGameContext context, MiniGameType type, bool restart, CancellationToken cancellationToken, LiveEventInfo? expectedEvent = null)
    {
        ArgumentNullException.ThrowIfNull(context);
        var turn = Turns.GetValue(context, _ => new(1, 1));
        await turn.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await StartInTurnAsync(context, type, restart, expectedEvent).ConfigureAwait(false);
        }
        finally
        {
            turn.Release();
        }
    }

    /// <summary>Gets the plug-in which starts the mini games of a type.</summary>
    /// <param name="context">The running game.</param>
    /// <param name="type">The type.</param>
    /// <returns>The plug-in; <c>null</c> if it's switched off, or if there is no such game for everybody in this realm.</returns>
    internal static IPeriodicMiniGameStartPlugIn? FindStartable(IGameContext context, MiniGameType type)
        => context.PlugInManager.GetStrategy<MiniGameType, IPeriodicMiniGameStartPlugIn>(type) is { } plugIn && IsStartable(context, plugIn) ? plugIn : null;

    /// <summary>Gets the events of a game.</summary>
    /// <param name="context">The running game.</param>
    /// <returns>The events, in the order of their types.</returns>
    internal static IReadOnlyList<LiveEventInfo> GetEvents(IGameContext context)
    {
        var now = context.Clock.UtcNow;
        var zone = (context as GameContext)?.ServerTimeZone ?? TimeZoneInfo.Local;
        return [.. (context.PlugInManager.GetStrategyProvider<MiniGameType, IPeriodicMiniGameStartPlugIn>()?.AvailableStrategies ?? [])
            .OrderBy(x => x.Key)
            .Select(plugIn =>
            {
                var isEnabled = IsStartable(context, plugIn);
                return new LiveEventInfo(
                    plugIn.Key.ToString(),
                    PlugInNames.Get(plugIn.GetType(), CultureInfo.InvariantCulture),
                    isEnabled,
                    plugIn.IsEventActive(context),
                    isEnabled ? plugIn.GetNextStartUtc(now, zone) - now : null,
                    CountPlayers(context, plugIn.Key));
            })];
    }

    private static async ValueTask<GameServerAdminResult> StartInTurnAsync(IGameContext context, MiniGameType type, bool restart, LiveEventInfo? expectedEvent)
    {
        if (FindStartable(context, type) is not { } plugIn)
        {
            return GameMasterActions.Fail("The event can't be started on this server.");
        }

        var isActive = plugIn.IsEventActive(context);
        if (expectedEvent is not null && (expectedEvent.Type != type.ToString() || !expectedEvent.Enabled || expectedEvent.Active != isActive || expectedEvent.Participants != CountPlayers(context, type)))
        {
            return GameMasterActions.Fail("The event has changed meanwhile. Ask for a new preview.");
        }

        if (isActive && !restart)
        {
            return GameMasterActions.Fail("The event is already running.");
        }

        await plugIn.DisposeRunningGamesAsync(context).ConfigureAwait(false);
        plugIn.ForceStart();
        return GameServerAdminResult.Success;
    }

    private static int CountPlayers(IGameContext context, MiniGameType type)
        => context.MiniGames.GetRunningMiniGames(type).Where(x => x.Definition.MapCreationPolicy == MiniGameMapCreationPolicy.Shared).Sum(x => x.PlayerCount);

    private static bool IsStartable(IGameContext context, IPeriodicMiniGameStartPlugIn plugIn)
        => plugIn.IsEnabledOn(context)
            && context.Configuration.MiniGameDefinitions.Any(x => x.Type == plugIn.Key && x.MapCreationPolicy == MiniGameMapCreationPolicy.Shared && x.IsAvailable(context));
}
