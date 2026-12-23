// <copyright file="TestDuelRules.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Duels;

using HNMO.GameLogic.Limits;

/// <summary>Rules for duels which a test can change.</summary>
internal sealed class TestDuelRules : IDuelRules
{
    /// <summary>Gets the players who play offline.</summary>
    public HashSet<Player> Unattended { get; } = [];

    /// <summary>Gets the players who are in an event.</summary>
    public HashSet<Player> InMiniGame { get; } = [];

    /// <summary>Gets the players who want no questions.</summary>
    public HashSet<Player> Closed { get; } = [];

    /// <summary>Gets the players who have a battle.</summary>
    public HashSet<Player> InBattle { get; } = [];

    /// <inheritdoc />
    public bool IsUnattended(Player player) => this.Unattended.Contains(player);

    /// <inheritdoc />
    public bool IsInMiniGame(Player player) => this.InMiniGame.Contains(player);

    /// <inheritdoc />
    public string? GetRequestRefusal(Player player, Player target) => this.Closed.Contains(target) ? $"{target.Name} wants no questions of {player.Name}." : null;

    /// <inheritdoc />
    public string? GetBattleRefusal(Player player, Player target) => this.InBattle.Contains(player) || this.InBattle.Contains(target) ? "Somebody is in a battle." : null;
}
