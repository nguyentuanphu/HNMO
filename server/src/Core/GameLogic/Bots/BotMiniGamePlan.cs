// <copyright file="BotMiniGamePlan.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots;

using HNMO.Pathfinding;

/// <summary>What a bot does next in a mini game.</summary>
/// <param name="Place">Where it goes to; <c>null</c> to stay where it hunts.</param>
/// <param name="Target">What it attacks before all monsters, if there is something.</param>
/// <param name="Goal">What is at the place. If there is no way, it's left out for a while.</param>
/// <param name="Partner">The NPC to whom it wants to talk, if any.</param>
public sealed record BotMiniGamePlan(Point? Place = null, IAttackable? Target = null, ILocateable? Goal = null, NPC.NonPlayerCharacter? Partner = null);
