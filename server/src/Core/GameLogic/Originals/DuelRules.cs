// <copyright file="DuelRules.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.GameLogic.Limits;

/// <summary>
/// Stands in for the parts of HNMO which know who plays offline, who wants no questions and who fights in the arena. Missing: the events,
/// which don't belong to these parts, but don't tell yet who is in them.
/// </summary>
public sealed class DuelRules : IDuelRules
{
    /// <summary>Gets the instance.</summary>
    public static DuelRules Instance { get; } = new();

    /// <inheritdoc />
    public bool IsUnattended(Player player) => false;

    /// <inheritdoc />
    public bool IsInMiniGame(Player player) => false;

    /// <inheritdoc />
    public string? GetRequestRefusal(Player player, Player target) => null;

    /// <inheritdoc />
    public string? GetBattleRefusal(Player player, Player target) => null;
}
