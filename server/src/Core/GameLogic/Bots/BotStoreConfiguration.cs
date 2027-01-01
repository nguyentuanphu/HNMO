// <copyright file="BotStoreConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots;

/// <summary>Host settings for bots' personal stores (off by default).</summary>
public sealed class BotStoreConfiguration
{
    /// <summary>Maximum open bot stores allowed within <see cref="NearbyStoreRange"/>.</summary>
    public const int DefaultMaxNearbyStores = 3;

    /// <summary>Tile range used to count nearby open bot stores.</summary>
    public const int DefaultNearbyStoreRange = 15;

    /// <summary>Clearance radius around gates, NPCs, and other players required to open a bot store.</summary>
    public const int DefaultClearanceRadius = 3;

    /// <summary>Daily special-ware cap per account.</summary>
    public const int SpecialDailyAccountCap = 1;

    /// <summary>Daily special-ware cap per season.</summary>
    public const int SpecialDailySeasonCap = 3;

    /// <summary>Maximum bot-sold marks examined per cleanup pass.</summary>
    public const int BotSoldCleanupBatchSize = 100;

    /// <summary>Minimum age and interval for bot-sold mark cleanup.</summary>
    public static readonly TimeSpan BotSoldCleanupInterval = TimeSpan.FromMinutes(10);

    /// <summary>Gets or sets a value indicating whether bots may open personal stores (off by default).</summary>
    public bool Enabled { get; set; }

    /// <summary>Gets or sets the IANA or Windows time zone ID for daily quotas (empty uses <see cref="TimeZoneInfo.Local"/>).</summary>
    public string TimeZoneId { get; set; } = string.Empty;

    /// <summary>Gets or sets the normal daily purchase cap per account.</summary>
    public int NormalDailyAccountCap { get; set; } = 5;

    /// <summary>Gets or sets the host minimum price for a single Jewel of Bless.</summary>
    public int MinBlessPrice { get; set; } = 1;

    /// <summary>Gets or sets the host minimum price for a single Jewel of Soul.</summary>
    public int MinSoulPrice { get; set; } = 1;

    /// <summary>Gets or sets the host minimum price for a single Jewel of Chaos.</summary>
    public int MinChaosPrice { get; set; } = 1;

    /// <summary>Gets or sets the bot's retained travel reserve; surplus zen leaves the economy.</summary>
    public long TravelReserveZen { get; set; }

    /// <summary>Gets or sets the persistent state file name for quotas and bot-sold marks.</summary>
    public string? FileName { get; set; } = "../save/bot-store.json";

    /// <summary>Gets or sets the bilingual English/Vietnamese shop-name pool.</summary>
    public List<string> ShopNames { get; set; } =
    [
        "Traveler Goods",
        "Hành Trang Phiêu Lưu",
        "Field Finds",
        "Đồ Nhặt Trên Đường",
        "Spare Gear",
        "Trang Bị Dư Dùng",
        "Camp Supplies",
        "Quầy Đồ Lữ Hành",
    ];
}
