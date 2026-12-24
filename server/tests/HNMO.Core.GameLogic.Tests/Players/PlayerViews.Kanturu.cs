// <copyright file="PlayerViews.Kanturu.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Players;

using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.Views.MiniGames;
using HNMO.GameLogic.Views.NPC;

/// <summary>What the player sees of the Kanturu event.</summary>
internal sealed partial class PlayerViews : IKanturuEventViewPlugIn, IShowMessageOfObjectPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowStateInfoAsync(KanturuState state, byte detailState, bool canEnter, int userCount, TimeSpan remainTime)
        => this.Write($"kanturu info {(int)state}/{detailState} {canEnter} {userCount} {remainTime.TotalSeconds}");

    /// <inheritdoc />
    ValueTask IKanturuEventViewPlugIn.ShowEnterResultAsync(bool success) => this.Write($"kanturu enter {success}");

    /// <inheritdoc />
    public ValueTask ShowStateChangeAsync(KanturuState state, byte detailState) => this.Write($"kanturu {(int)state}/{detailState}");

    /// <inheritdoc />
    ValueTask IKanturuEventViewPlugIn.ShowBattleResultAsync(bool victory) => this.Write($"kanturu won {victory}");

    /// <inheritdoc />
    public ValueTask ShowTimeLimitAsync(TimeSpan timeLimit) => this.Write($"kanturu time {timeLimit.TotalSeconds}");

    /// <inheritdoc />
    public ValueTask ShowMonsterUserCountAsync(int monsterCount, int userCount) => this.Write($"kanturu left {monsterCount}/{userCount}");

    /// <inheritdoc />
    public ValueTask ShowMayaWideAreaAttackAsync(bool isStorm) => this.Write($"kanturu {(isStorm ? "storm" : "stones")}");

    /// <inheritdoc />
    public ValueTask ShowMessageOfObjectAsync(string message, IIdentifiable sender) => this.Write($"says {message}");
}
