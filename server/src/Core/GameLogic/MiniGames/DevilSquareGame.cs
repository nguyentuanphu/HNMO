// <copyright file="DevilSquareGame.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MiniGames;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Views.MiniGames;

/// <summary>A devil square: waves of monsters, and the best players get the rewards.</summary>
/// <param name="definition">What it is.</param>
/// <param name="gameContext">The running game.</param>
public class DevilSquareGame(MiniGameDefinition definition, GameContext gameContext) : ScoredMiniGame(definition, gameContext)
{
    /// <inheritdoc />
    protected override void OnMonsterKilled(Player player, AttackableNpcBase monster) => this.AddPoints(player, this.Definition.GameLevel);

    /// <inheritdoc />
    protected override void ShowScores(IReadOnlyList<MiniGameScore> scores)
    {
        var table = scores.Select(x => (x.Player.Name, x.Score, x.ShownExperience, x.Money)).ToList();
        foreach (var score in scores)
        {
            score.Player.Show<IMiniGameScoreTableViewPlugin>(x => x.ShowScoreTableAsync((byte)Math.Min(score.Rank, byte.MaxValue), table));
        }
    }
}
