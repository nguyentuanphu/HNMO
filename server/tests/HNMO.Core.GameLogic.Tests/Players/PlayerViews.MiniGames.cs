// <copyright file="PlayerViews.MiniGames.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Players;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions.MiniGames;
using HNMO.GameLogic.Views.MiniGames;

/// <content>What the client is told about mini games.</content>
internal sealed partial class PlayerViews : IShowMiniGameEnterResultPlugIn, IShowMiniGameOpeningStatePlugIn, IUpdateMiniGameStateViewPlugIn, IMiniGameScoreTableViewPlugin, IBloodCastleStateViewPlugin, IBloodCastleScoreTableViewPlugin, IChaosCastleStateViewPlugin, IChaosCastleScoreTableViewPlugin, GameLogic.Views.Character.IShowDialogPlugIn, IChangeTerrainAttributesViewPlugin, IIllusionTempleStateViewPlugin, IIllusionTempleScoreTableViewPlugIn, IIllusionTempleEventStateViewPlugIn, IIllusionTempleHolyItemRelicsViewPlugIn, IIllusionTempleSkillPointUpdateViewPlugin, IIllusionTempleSkillUsageResultViewPlugin, IIllusionTempleSkillEndedViewPlugin, IDoppelgangerEventViewPlugIn, IImperialGuardianViewPlugIn, HNMO.GameLogic.Views.World.INewNpcsInScopePlugIn
{
    /// <summary>Gets the numbers of the kinds of NPCs and monsters which the client knows. They aren't in the log.</summary>
    public System.Collections.Concurrent.ConcurrentQueue<short> KnownKinds { get; } = [];

    /// <summary>Gets the numbers of the kinds of NPCs and monsters whose attacks the client was shown. They aren't in the log.</summary>
    public System.Collections.Concurrent.ConcurrentQueue<short> AttackingKinds { get; } = [];

    /// <inheritdoc />
    public ValueTask NewNpcsInScopeAsync(IEnumerable<NonPlayerCharacter> newObjects, bool isSpawned = true)
    {
        foreach (var npc in newObjects)
        {
            this.KnownKinds.Enqueue(npc.Definition.Number);
        }

        return default;
    }

    /// <inheritdoc />
    public ValueTask ShowResultAsync(MiniGameType miniGameType, EnterResult enterResult) => this.Write($"{miniGameType} {enterResult}");

    /// <inheritdoc />
    public ValueTask ShowOpeningStateAsync(MiniGameType miniGameType, TimeSpan? timeUntilOpening, int playerCount)
        => this.Write($"{miniGameType} opens in {timeUntilOpening?.TotalMinutes.ToString() ?? "?"}, {playerCount} players");

    /// <inheritdoc />
    public ValueTask UpdateStateAsync(MiniGameType type, MiniGameState state) => this.Write($"{type} {state}");

    /// <inheritdoc />
    public ValueTask ChangeAttributesAsync(TerrainAttributeType attribute, bool setAttribute, IReadOnlyCollection<(byte StartX, byte StartY, byte EndX, byte EndY)> areas)
        => this.Write($"{(setAttribute ? "+" : "-")}{attribute} {string.Join(' ', areas)}");

    /// <inheritdoc />
    public ValueTask ShowScoreTableAsync(byte playerRank, IReadOnlyCollection<(string Player, int Score, int BonusExp, int BonusMoney)> scores)
        => this.Write($"rank {playerRank}: {string.Join(", ", scores.Select(x => $"{x.Player} {x.Score} {x.BonusExp} {x.BonusMoney}"))}");

    /// <inheritdoc />
    public ValueTask UpdateStateAsync(BloodCastleStatus status, TimeSpan remainingTime, int maxMonster, int curMonster, IIdentifiable? questItemOwner, Item? questItem)
        => this.Write($"castle {status} {remainingTime.TotalSeconds} {curMonster}/{maxMonster} {(questItemOwner as Player)?.Name}{questItem?.Level}");

    /// <inheritdoc />
    public ValueTask ShowScoreTableAsync(bool success, string playerName, int totalScore, int bonusExp, int bonusMoney)
        => this.Write($"castle result {success} {playerName} {totalScore} {bonusExp} {bonusMoney}");

    /// <inheritdoc />
    public ValueTask UpdateStateAsync(ChaosCastleStatus status, TimeSpan remainingTime, int maxMonster, int curMonster)
        => this.Write($"chaos {status} {remainingTime.TotalSeconds} {curMonster}/{maxMonster}");

    /// <inheritdoc />
    ValueTask IChaosCastleScoreTableViewPlugin.ShowScoreTableAsync(bool success, string playerName, int monsterKillCount, int playerKillCount, int bonusExp)
        => this.Write($"chaos result {success} {playerName} {monsterKillCount} {playerKillCount} {bonusExp}");

    /// <inheritdoc />
    public ValueTask UpdateStateAsync(TimeSpan remainingTime, byte alliedForcesPoints, byte illusionForcesPoints, IllusionTempleTeam ownTeam, IReadOnlyCollection<(ushort PlayerId, byte MapNumber, byte PositionX, byte PositionY)> teamMates, (ushort PlayerId, byte PositionX, byte PositionY)? relicCarrier)
        => this.Write($"temple {remainingTime.TotalSeconds} {alliedForcesPoints}:{illusionForcesPoints} {ownTeam} [{string.Join(' ', teamMates.Select(x => $"{x.PlayerId}@{x.MapNumber}/{x.PositionX}/{x.PositionY}"))}] {relicCarrier}");

    /// <inheritdoc />
    public ValueTask ShowScoreTableAsync(byte alliedForcesPoints, byte illusionForcesPoints, IReadOnlyCollection<(string Name, byte MapNumber, IllusionTempleTeam Team, byte CharacterClass, int AddedExperience)> players)
        => this.Write($"temple result {alliedForcesPoints}:{illusionForcesPoints} {string.Join(", ", players.Select(x => $"{x.Name} {x.MapNumber} {x.Team} {x.CharacterClass} {x.AddedExperience}"))}");

    /// <inheritdoc />
    public ValueTask ChangeEventStateAsync(byte templeNumber, IllusionTempleEventStatus state) => this.Write($"temple event {templeNumber} {state}");

    /// <inheritdoc />
    public ValueTask ShowHolyItemRelicsAsync(ushort playerId, string playerName) => this.Write($"temple relic {playerId} {playerName}");

    /// <inheritdoc />
    public ValueTask UpdateSkillPointsAsync(byte skillPoints) => this.Write($"temple points {skillPoints}");

    /// <inheritdoc />
    public ValueTask ShowSkillUsageResultAsync(bool success, ushort skillNumber, ushort sourceId, ushort targetId) => this.Write($"temple skill {success} {skillNumber} {sourceId}>{targetId}");

    /// <inheritdoc />
    public ValueTask ShowSkillEndedAsync(ushort skillNumber, ushort objectId) => this.Write($"temple skill end {skillNumber} {objectId}");

    /// <inheritdoc />
    public ValueTask ShowDialogAsync(byte categoryNumber, byte dialogNumber) => this.Write($"dialog {categoryNumber} {dialogNumber}");

    /// <inheritdoc />
    public ValueTask ShowStateAsync(DoppelgangerState state) => this.Write($"doppel {state}");

    /// <inheritdoc />
    public ValueTask ShowMonsterPositionAsync(int position) => this.Write($"doppel first {position}");

    /// <inheritdoc />
    public ValueTask ShowIceWalkerAsync(int position) => this.Write($"doppel ice {position}");

    /// <inheritdoc />
    public ValueTask HideIceWalkerAsync() => this.Write("doppel no ice");

    /// <inheritdoc />
    public ValueTask ShowIceWalkerCountdownAsync() => this.Write("doppel countdown");

    /// <inheritdoc />
    public ValueTask ShowPlayInfoAsync(TimeSpan remainingTime, IReadOnlyCollection<(Player Player, int Position)> players)
        => this.Write($"doppel info {remainingTime.TotalSeconds} {string.Join(' ', players.Select(x => $"{x.Player.Name}@{x.Position}").Order())}");

    /// <inheritdoc />
    public ValueTask ShowMonsterGoalAsync(int goalCount, int maximumGoalCount) => this.Write($"doppel goal {goalCount}/{maximumGoalCount}");

    /// <inheritdoc />
    public ValueTask ShowResultAsync(DoppelgangerResult result) => this.Write($"doppel {result}");

    /// <inheritdoc />
    public ValueTask ShowEnterResultAsync(ImperialGuardianEnterResult result, byte day, int zone, ImperialGuardianWeather weather, TimeSpan remainingTime)
        => this.Write($"guardian enter {result} {day} {zone} {weather} {remainingTime.TotalSeconds}");

    /// <inheritdoc />
    public ValueTask ShowTimerAsync(ImperialGuardianTimerType type, TimeSpan remainingTime, int monsterCount) => this.Write($"guardian {type} {remainingTime.TotalSeconds} {monsterCount}");

    /// <inheritdoc />
    public ValueTask ShowResultAsync(ImperialGuardianResult result, int experience) => this.Write($"guardian {result} {experience}");

    /// <inheritdoc />
    public ValueTask ShowMonsterSkillAsync(IAttacker monster, IAttackable target, short skillNumber) => this.Write($"guardian skill {skillNumber} on {this.NameOf(target)}");
}
