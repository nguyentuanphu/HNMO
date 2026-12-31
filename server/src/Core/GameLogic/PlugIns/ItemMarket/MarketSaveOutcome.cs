// <copyright file="MarketSaveOutcome.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ItemMarket;

/// <summary>Outcome of persisting a player or payout mutation.</summary>
public enum MarketSaveOutcome : byte
{
    /// <summary>The mutation was durably committed.</summary>
    Saved = 0,

    /// <summary>The mutation definitively did not commit and may be rolled back safely.</summary>
    DefinitiveFailure = 1,

    /// <summary>The commit outcome is unknown and must remain frozen until proved by durable receipt.</summary>
    Unknown = 2,
}
