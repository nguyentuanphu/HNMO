// <copyright file="TestStart.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Actions.MiniGames;

using System.Runtime.InteropServices;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.PlugIns.PeriodicTasks;

/// <summary>A timetable whose time a test sets.</summary>
[Guid("0B0C6D52-6E0E-4E0E-9C6B-3B9E3B1F7A10")]
internal sealed class TestStart(MiniGameType type, TestGames games) : IPeriodicMiniGameStartPlugIn
{
    public MiniGameType Key => type;

    public TimeSpan? Time { get; set; }

    public ValueTask<TimeSpan?> GetDurationUntilNextStartAsync(IGameContext gameContext, MiniGameDefinition miniGameDefinition) => new(this.Time);

    public ValueTask<MiniGameContext?> GetMiniGameContextAsync(IGameContext gameContext, MiniGameDefinition miniGameDefinition)
        => new(games.TryGetRunningMiniGame(miniGameDefinition, null));

    public ValueTask ExecuteTaskAsync(GameContext gameContext) => throw new NotSupportedException();

    public void ForceStart() => throw new NotSupportedException();

    public DateTime? GetNextStartUtc(DateTime utcNow, TimeZoneInfo serverTimeZone) => throw new NotSupportedException();

    public bool IsEventActive(IGameContext gameContext) => throw new NotSupportedException();

    public bool IsEnabledOn(IGameContext gameContext) => throw new NotSupportedException();

    public ValueTask DisposeRunningGamesAsync(IGameContext gameContext) => throw new NotSupportedException();
}
