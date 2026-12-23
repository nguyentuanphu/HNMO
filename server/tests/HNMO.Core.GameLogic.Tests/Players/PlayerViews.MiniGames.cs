// <copyright file="PlayerViews.MiniGames.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Players;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.PlayerActions.MiniGames;
using HNMO.GameLogic.Views.MiniGames;

/// <content>What the client is told about mini games.</content>
internal sealed partial class PlayerViews : IShowMiniGameEnterResultPlugIn, IShowMiniGameOpeningStatePlugIn, IUpdateMiniGameStateViewPlugIn, IMiniGameScoreTableViewPlugin, IChangeTerrainAttributesViewPlugin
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
}
