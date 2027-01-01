// <copyright file="ActivityEventKind.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.ActivityLog;

/// <summary>Event categories recorded by <see cref="ActivityLogService"/>.</summary>
public enum ActivityEventKind
{
    /// <summary>Direct player-to-player trade.</summary>
    Trade,

    /// <summary>Item dropped onto the map floor.</summary>
    FloorDrop,

    /// <summary>Item picked up from the map floor (including partial stack merges).</summary>
    FloorPickup,

    /// <summary>Chaos Machine or other crafting/mix attempt.</summary>
    CraftingMix,

    /// <summary>Purchase from an NPC merchant.</summary>
    MerchantBuy,

    /// <summary>Sale to an NPC merchant.</summary>
    MerchantSell,

    /// <summary>Sale through a personal store.</summary>
    PersonalStoreSale,

    /// <summary>Item market listing, purchase, cancel, or claim event.</summary>
    MarketEvent,

    /// <summary>Administrative action or notice.</summary>
    AdminNotice,

    /// <summary>Anti-cheat strike notice.</summary>
    AntiCheatStrike,

    /// <summary>Monster, event, or box loot reward.</summary>
    Loot,

    /// <summary>Item upgrade (level, socket, skill, or option change).</summary>
    ItemUpgrade,

    /// <summary>Item consumption or destruction.</summary>
    ItemConsumption,

    /// <summary>Explicit item or currency grant/reward.</summary>
    Grant,

    /// <summary>Player defeat in field, duel, arena, castle siege, mini-game, or guild war.</summary>
    PlayerDefeat,

    /// <summary>Vault Zen deposit or withdrawal.</summary>
    VaultZenTransfer,

    /// <summary>Mount-shard change.</summary>
    MountShardChange,

    /// <summary>Persistence save failure.</summary>
    SaveFailure,
}
