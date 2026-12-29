// <copyright file="LuckyNumberState.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.LuckyNumber;

using HNMO.DataModel.Configuration;

/// <summary>Persisted state for <see cref="LuckyNumberPlugIn"/>.</summary>
public sealed class LuckyNumberState
{
    /// <summary>Gets or sets the active round date key (<c>yyyy-MM-dd</c>).</summary>
    public string RoundKey { get; set; } = string.Empty;

    /// <summary>Gets or sets the picks for the current round keyed by account login.</summary>
    public Dictionary<string, List<PickEntry>> PicksByAccount { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Gets or sets owed jewel deliveries keyed by account login.</summary>
    public Dictionary<string, List<OwedJewelEntry>> OwedByAccount { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Gets or sets recent draw results (newest first, up to 10).</summary>
    public List<DrawEntry> RecentDraws { get; set; } = [];

    /// <summary>Gets or sets payouts deferred because the database was unavailable at execution time.</summary>
    public List<PendingPayoutEntry> PendingPayouts { get; set; } = [];

    /// <summary>A deferred coin payout waiting for database availability.</summary>
    public sealed class PendingPayoutEntry
    {
        /// <summary>Gets or sets the recipient account login.</summary>
        public string Login { get; set; } = string.Empty;

        /// <summary>Gets or sets the coin currency.</summary>
        public CashShopCoinType CoinType { get; set; }

        /// <summary>Gets or sets the coin amount.</summary>
        public int Coins { get; set; }

        /// <summary>Gets or sets the idempotency reference.</summary>
        public string Reference { get; set; } = string.Empty;

        /// <summary>Gets or sets the UTC timestamp when the payout was deferred.</summary>
        public DateTime QueuedAtUtc { get; set; }
    }

    /// <summary>A single player number pick.</summary>
    public sealed class PickEntry
    {
        /// <summary>Gets or sets the chosen number.</summary>
        public int Number { get; set; }

        /// <summary>Gets or sets the pick source (<c>"game"</c> or <c>"web"</c>).</summary>
        public string Source { get; set; } = "game";

        /// <summary>Gets or sets the UTC timestamp of the pick.</summary>
        public DateTime AtUtc { get; set; }

        /// <summary>Gets or sets the character name that submitted the pick.</summary>
        public string CharacterName { get; set; } = string.Empty;
    }

    /// <summary>An owed jewel prize queued for inventory delivery.</summary>
    public sealed class OwedJewelEntry
    {
        /// <summary>Gets or sets the unique owed entry ID.</summary>
        public string Id { get; set; } = Guid.NewGuid().ToString("N")[..10];

        /// <summary>Gets or sets the round date key.</summary>
        public string DateKey { get; set; } = string.Empty;

        /// <summary>Gets or sets the winning tier (<c>"exact"</c> or <c>"lastDigit"</c>).</summary>
        public string Tier { get; set; } = string.Empty;

        /// <summary>Gets or sets the item group.</summary>
        public byte Group { get; set; }

        /// <summary>Gets or sets the item number.</summary>
        public short Number { get; set; }

        /// <summary>Gets or sets the item count.</summary>
        public int Count { get; set; }

        /// <summary>Gets or sets the display name of the jewel.</summary>
        public string Name { get; set; } = string.Empty;
    }

    /// <summary>A completed daily draw record.</summary>
    public sealed class DrawEntry
    {
        /// <summary>Gets or sets the round date key.</summary>
        public string DateKey { get; set; } = string.Empty;

        /// <summary>Gets or sets the drawn winning number.</summary>
        public int WinningNumber { get; set; }

        /// <summary>Gets or sets the UTC draw timestamp.</summary>
        public DateTime DrawnAtUtc { get; set; }

        /// <summary>Gets or sets total picks in that round.</summary>
        public int PickCount { get; set; }

        /// <summary>Gets or sets the winners of the draw.</summary>
        public List<WinnerEntry> Winners { get; set; } = [];
    }

    /// <summary>A winner summary inside <see cref="DrawEntry"/>.</summary>
    public sealed class WinnerEntry
    {
        /// <summary>Gets or sets the winner's login or character name.</summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>Gets or sets the picked number.</summary>
        public int Number { get; set; }

        /// <summary>Gets or sets the winning tier (<c>"exact"</c> or <c>"lastDigit"</c>).</summary>
        public string Tier { get; set; } = string.Empty;

        /// <summary>Gets or sets the awarded coins.</summary>
        public int Coins { get; set; }

        /// <summary>Gets or sets the coin currency.</summary>
        public CashShopCoinType CoinType { get; set; }

        /// <summary>Gets or sets the awarded jewel count.</summary>
        public int JewelCount { get; set; }
    }
}
