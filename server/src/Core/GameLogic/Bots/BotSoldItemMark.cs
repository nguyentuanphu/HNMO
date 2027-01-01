// <copyright file="BotSoldItemMark.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots;

/// <summary>Durable serial marker preventing bot-sold items from being dismantled for jewels.</summary>
/// <param name="Serial">The item serial.</param>
/// <param name="SoldAtUtc">UTC timestamp when the item was bought from a bot store.</param>
public sealed record BotSoldItemMark(Guid Serial, DateTime SoldAtUtc);
