// <copyright file="BotSoldItemRegistryState.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots;

/// <summary>Persistent registry of bot-sold item serials with a starvation-free cleanup cursor.</summary>
public sealed class BotSoldItemRegistryState
{
    /// <summary>Gets or sets the durable marks keyed by serial.</summary>
    public Dictionary<Guid, DateTime> Marks { get; set; } = [];

    /// <summary>Gets or sets the cleanup cursor timestamp/serial advancing past surviving marks.</summary>
    public DateTime? CursorSoldAtUtc { get; set; }

    /// <summary>Gets or sets the cleanup cursor serial tie-breaker.</summary>
    public Guid? CursorSerial { get; set; }
}
