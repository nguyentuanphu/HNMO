// <copyright file="PlayerViews.MiniGames.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Players;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.PlayerActions.MiniGames;
using HNMO.GameLogic.Views.MiniGames;

/// <content>What the client is told about mini games.</content>
internal sealed partial class PlayerViews : IShowMiniGameEnterResultPlugIn, IShowMiniGameOpeningStatePlugIn, IUpdateMiniGameStateViewPlugIn, IMiniGameScoreTableViewPlugin, IBloodCastleStateViewPlugin, IBloodCastleScoreTableViewPlugin, IChaosCastleStateViewPlugin, IChaosCastleScoreTableViewPlugin, GameLogic.Views.Character.IShowDialogPlugIn, IChangeTerrainAttributesViewPlugin
{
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
    public ValueTask ShowDialogAsync(byte categoryNumber, byte dialogNumber) => this.Write($"dialog {categoryNumber} {dialogNumber}");
}
