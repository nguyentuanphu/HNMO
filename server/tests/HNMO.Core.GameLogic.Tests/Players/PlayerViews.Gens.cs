// <copyright file="PlayerViews.Gens.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Players;

using HNMO.DataModel.Entities;
using HNMO.GameLogic.Views.Gens;

/// <content>What the client is told about the gens.</content>
internal sealed partial class PlayerViews : IGensViewPlugIn, IAssignPlayersToGensPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowJoinResultAsync(GensJoinResult result, GensType gens) => this.Write($"join {gens}: {result}");

    /// <inheritdoc />
    public ValueTask ShowLeaveResultAsync(GensLeaveResult result) => this.Write($"leave: {result}");

    /// <inheritdoc />
    public ValueTask ShowRewardResultAsync(GensRewardResult result) => this.Write($"reward: {result}");

    /// <inheritdoc />
    public ValueTask ShowGensInfoAsync()
        => this.Write($"gens {(this.Player!.GensMember is { } member ? $"{member.Gens} {member.Contribution} {member.Rank} {member.RankingPosition}" : "none")}");

    /// <inheritdoc />
    public ValueTask AssignPlayersToGensAsync(ICollection<Player> players)
        => this.Write($"assign {string.Join(", ", players.Select(x => $"{x.Name} {x.GensMember?.Gens}"))}");
}
