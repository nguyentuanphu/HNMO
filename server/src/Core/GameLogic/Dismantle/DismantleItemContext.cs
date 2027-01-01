// <copyright file="DismantleItemContext.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Dismantle;

using HNMO.GameLogic.Seasons;

/// <summary>Evaluated snapshot of an inventory item being checked for dismantling.</summary>
public sealed record DismantleItemContext
{
    /// <summary>Gets the realm kind.</summary>
    public required RealmKind Realm { get; init; }

    /// <summary>Gets the character identifier owning the slot.</summary>
    public required Guid CharacterId { get; init; }

    /// <summary>Gets the inventory slot index.</summary>
    public required byte Slot { get; init; }

    /// <summary>Gets the unique item identity/serial (used for confirmation matching and bot-sold checks).</summary>
    public required Guid ItemSerial { get; init; }

    /// <summary>Gets the item group number.</summary>
    public required short Group { get; init; }

    /// <summary>Gets the item number.</summary>
    public required short Number { get; init; }

    /// <summary>Gets the item upgrade level.</summary>
    public required int Level { get; init; }

    /// <summary>Gets a value indicating whether the item has excellent options.</summary>
    public bool IsExcellent { get; init; }

    /// <summary>Gets a value indicating whether the item has ancient set properties.</summary>
    public bool IsAncient { get; init; }

    /// <summary>Gets a value indicating whether the item has socket properties.</summary>
    public bool HasSockets { get; init; }

    /// <summary>Gets a value indicating whether the item is a wing or cape.</summary>
    public bool IsWingOrCape { get; init; }

    /// <summary>Gets the regular merchant selling price cap in Zen.</summary>
    public int MerchantSellPrice { get; init; }

    /// <summary>Gets a value indicating whether a trade, merchant, crafting, or personal store window is open.</summary>
    public bool AnyBlockingWindowOpen { get; init; }

    /// <summary>Gets a value indicating whether the item expires.</summary>
    public bool IsExpiring { get; init; }

    /// <summary>Gets a value indicating whether the item is a character-bound quest item.</summary>
    public bool IsCharacterBoundQuestItem { get; init; }

    /// <summary>Gets a value indicating whether the item is a host gift item.</summary>
    public bool IsHostGiftItem { get; init; }

    /// <summary>Gets a value indicating whether the item is a fun-mode cloned item.</summary>
    public bool IsFunModeClone { get; init; }

    /// <summary>Gets a value indicating whether the item is bound.</summary>
    public bool IsBound { get; init; }

    /// <summary>Gets a value indicating whether the item has a personal store price.</summary>
    public bool HasPersonalStorePrice { get; init; }

    /// <summary>Gets a value indicating whether the item has an active sale lock.</summary>
    public bool HasActiveSaleLock { get; init; }

    /// <summary>Gets a value indicating whether regular merchants sell this same plain item at the same or higher level.</summary>
    public bool SoldByRegularMerchantAtOrAboveLevel { get; init; }

    /// <summary>Gets the buyer's current Zen.</summary>
    public long CurrentZen { get; init; }

    /// <summary>Gets the maximum Zen the bag can hold.</summary>
    public long MaximumZen { get; init; }
}
