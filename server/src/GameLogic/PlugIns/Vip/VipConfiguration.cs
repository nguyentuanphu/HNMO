// <copyright file="VipConfiguration.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Vip;

using HNMO.DataModel.Configuration;

/// <summary>Opt-in VIP rules. New purchases stay disabled until explicitly enabled by the host.</summary>
public sealed class VipConfiguration
{
    /// <summary>Gets or sets a value indicating whether VIP rules may authorize new activity.</summary>
    public bool Enabled { get; set; }

    /// <summary>Gets or sets a value indicating whether VIP is allowed on Classic 0.97d (default <see langword="false"/>).</summary>
    public bool ClassicOptIn { get; set; } = false;

    /// <summary>Gets or sets a value indicating whether the one-time Classic opt-in migration has already run.</summary>
    [System.ComponentModel.Browsable(false)]
    public bool ClassicOptInMigrated { get; set; }

    /// <summary>Returns whether VIP is active for the given realm mode.</summary>
    /// <param name="isClassic"><see langword="true"/> when running Classic 0.97d.</param>
    /// <returns><see langword="true"/> when enabled and allowed for the realm.</returns>
    public bool IsActiveForRealm(bool isClassic) => this.Enabled && ClassicOptInMigration.IsAllowedForRealm(this, isClassic);

    /// <summary>Describes which real VIP settings have no effect on Classic 0.97d (Cash Shop and Auto Play off by default).</summary>
    /// <returns>Real setting names unavailable or inapplicable on Classic 0.97d.</returns>
    public static IReadOnlyList<string> GetUnavailableBenefitsInClassic() =>
    [
        "VipLevel.DailyCoins",
        "ResetVipOptions.CoinsDiscountPercent",
        "ResetVipOptions.AppliesToRelife",
        "MultiVaultConfiguration.VipExtraVaults",
        "MuHelperConfiguration.VipMinLevel",
    ];

    /// <summary>Gets or sets a value indicating whether active VIP characters receive a mark in local game chat.</summary>
    public bool ShowChatBadge { get; set; } = true;

    /// <summary>Gets or sets the available bilingual levels and prices.</summary>
    public List<VipLevel> Levels { get; set; } =
    [
        CreateLevel(1, "Bronze", "Đồng", 5, 10, 100),
        CreateLevel(2, "Silver", "Bạc", 10, 20, 200),
        CreateLevel(3, "Gold", "Vàng", 15, 30, 300),
    ];

    private static VipLevel CreateLevel(int id, string english, string vietnamese, int bonus, int dailyCoins, int weeklyPrice) => new()
    {
        Id = id,
        NameEn = english,
        NameVi = vietnamese,
        ExperiencePercent = bonus,
        ZenPercent = bonus,
        DailyCoins = dailyCoins,
        Offers =
        [
            new(7, weeklyPrice, CashShopCoinType.WCoinC),
            new(30, weeklyPrice * 4, CashShopCoinType.WCoinC),
            new(90, weeklyPrice * 11, CashShopCoinType.WCoinC),
        ],
    };
}
