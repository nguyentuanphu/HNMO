// <copyright file="NpcBuyBackContracts.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>Host configuration for NPC Buy-Back (buying back recently sold items).</summary>
public sealed class NpcBuyBackConfig
{
    /// <summary>Gets or sets a value indicating whether NPC Buy-Back is enabled (default <see langword="true"/> for 1.1.0+ hosts; Classic 0.97d requires <see cref="ClassicOptIn"/>).</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether Classic 0.97d opts in (default <see langword="true"/> so all 4 realms support buy-back).</summary>
    public bool ClassicOptIn { get; set; } = true;

    /// <summary>Gets or sets maximum recently sold items retained per character.</summary>
    public int MaxRetainedEntries { get; set; } = 10;

    /// <summary>Gets or sets retention TTL in seconds before sold items expire from buy-back.</summary>
    public int RetentionSeconds { get; set; } = 600;

    /// <summary>Gets or sets multiplier applied to original NPC sale payout to compute buy-back Zen price.</summary>
    public double PriceMultiplier { get; set; } = 1.0;

    /// <summary>Gets a value indicating whether required configuration bounds are valid.</summary>
    public bool IsComplete =>
        this.MaxRetainedEntries > 0
        && this.RetentionSeconds > 0
        && this.PriceMultiplier >= 1.0;

    /// <summary>Returns whether buy-back is active on the current realm.</summary>
    /// <param name="isClassic">Whether the current realm is Classic 0.97d.</param>
    /// <returns><see langword="true"/> when active.</returns>
    public bool IsActiveForRealm(bool isClassic)
        => this.Enabled && this.IsComplete && (!isClassic || this.ClassicOptIn);
}

/// <summary>Status returned by NPC Buy-Back operations.</summary>
public enum NpcBuyBackStatus : byte
{
    /// <summary>Item restored atomically and Zen deducted.</summary>
    Restored = 0,

    /// <summary>Buy-back disabled or incomplete config.</summary>
    Disabled = 1,

    /// <summary>Entry missing, already reclaimed, or expired.</summary>
    NotFoundOrExpired = 2,

    /// <summary>Character does not have enough Zen.</summary>
    InsufficientZen = 3,

    /// <summary>Main inventory has no space.</summary>
    InventoryFull = 4,

    /// <summary>Backing item definition is disabled.</summary>
    ItemDefinitionInactive = 5,

    /// <summary>No NPC merchant store is currently opened.</summary>
    NoOpenMerchant = 6,
}

/// <summary>Player-facing buy-back entry summary.</summary>
public sealed record NpcBuyBackEntryView(
    Guid EntryId,
    short NpcNumber,
    byte ItemGroup,
    short ItemNumber,
    string ItemName,
    byte Level,
    bool HasSkill,
    bool IsExcellent,
    bool IsAncient,
    uint BuyBackZenCost,
    int ExpiresInSeconds);

/// <summary>Result of attempting a buy-back operation.</summary>
public sealed record NpcBuyBackResult(NpcBuyBackStatus Status, Guid? RestoredItemId);
