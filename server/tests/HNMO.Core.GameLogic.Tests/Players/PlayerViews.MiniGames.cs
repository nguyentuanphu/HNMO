// <copyright file="PlayerViews.MiniGames.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Players;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlayerActions.MiniGames;
using HNMO.GameLogic.Views.MiniGames;

/// <content>What the client is told about mini games.</content>
internal sealed partial class PlayerViews : IShowMiniGameEnterResultPlugIn, IShowMiniGameOpeningStatePlugIn
{
    /// <inheritdoc />
    public ValueTask ShowResultAsync(MiniGameType miniGameType, EnterResult enterResult) => this.Write($"{miniGameType} {enterResult}");

    /// <inheritdoc />
    public ValueTask ShowOpeningStateAsync(MiniGameType miniGameType, TimeSpan? timeUntilOpening, int playerCount)
        => this.Write($"{miniGameType} opens in {timeUntilOpening?.TotalMinutes.ToString() ?? "?"}, {playerCount} players");
}
