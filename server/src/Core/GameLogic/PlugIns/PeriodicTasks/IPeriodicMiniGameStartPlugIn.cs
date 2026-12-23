// <copyright file="IPeriodicMiniGameStartPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.PeriodicTasks;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.MiniGames;

/// <summary>Opens the mini games of one type for everybody by a timetable.</summary>
/// <remarks>
/// Unconfirmed: the parameters and results. Missing until the events are there: whether the event is active or enabled, and the end of its
/// running games.
/// </remarks>
[Guid("D88FFCCF-5C57-49E0-8E05-1C75A95A9AF2")]
[PlugInPoint("Periodic Mini Game Start Plugins", "Opens the mini games of one type for everybody by a timetable.")]
public interface IPeriodicMiniGameStartPlugIn : IStrategyPlugIn<MiniGameType>, IPeriodicTaskPlugIn, IScheduledPlugIn
{
    /// <summary>Gets how long it takes until players can enter.</summary>
    /// <param name="gameContext">The running game.</param>
    /// <param name="miniGameDefinition">The mini game.</param>
    /// <returns>The time; zero if they can enter now, <c>null</c> if it doesn't open any more.</returns>
    ValueTask<TimeSpan?> GetDurationUntilNextStartAsync(IGameContext gameContext, MiniGameDefinition miniGameDefinition);

    /// <summary>Gets the running game.</summary>
    /// <param name="gameContext">The running game server.</param>
    /// <param name="miniGameDefinition">The mini game.</param>
    /// <returns>The game; <c>null</c> if there is none.</returns>
    ValueTask<MiniGameContext?> GetMiniGameContextAsync(IGameContext gameContext, MiniGameDefinition miniGameDefinition);

    /// <summary>Checks whether one of the mini games runs which are open for everybody.</summary>
    /// <param name="gameContext">The running game.</param>
    /// <returns><c>true</c> if one does.</returns>
    bool IsEventActive(IGameContext gameContext);

    /// <summary>Checks whether the mini games open on a server.</summary>
    /// <param name="gameContext">The running game.</param>
    /// <returns><c>false</c> if the settings leave it out.</returns>
    bool IsEnabledOn(IGameContext gameContext);

    /// <summary>Ends all of them at once.</summary>
    /// <param name="gameContext">The running game.</param>
    /// <returns>The task.</returns>
    ValueTask DisposeRunningGamesAsync(IGameContext gameContext);
}
