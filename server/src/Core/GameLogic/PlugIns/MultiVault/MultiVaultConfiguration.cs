// <copyright file="MultiVaultConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.MultiVault;

using System.ComponentModel.DataAnnotations;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Properties;

/// <summary>Configuration for <see cref="MultiVaultPlugIn"/>.</summary>
public sealed class MultiVaultConfiguration
{
    /// <summary>Gets or sets a value indicating whether multi-vault pages are enabled.</summary>
    [Display(Name = nameof(PlugInResources.MultiVaultConfiguration_Enabled_Name), Description = nameof(PlugInResources.MultiVaultConfiguration_Enabled_Description), ResourceType = typeof(PlugInResources))]
    public bool Enabled { get; set; } = true;

    /// <summary>Gets or sets the default unlocked vault pages (1..20).</summary>
    [Range(1, 20)]
    public int DefaultVaultCount { get; set; } = 2;

    /// <summary>Gets or sets the maximum vault pages per account (1..30).</summary>
    [Range(1, 30)]
    public int MaxVaultsPerAccount { get; set; } = 5;

    /// <summary>Gets or sets bonus vault pages granted while VIP is active (0..20).</summary>
    [Range(0, 20)]
    public int VipExtraVaults { get; set; } = 1;

    /// <summary>Gets or sets the coin cost to permanently unlock one extra vault page.</summary>
    [Range(0, 1_000_000)]
    public int PurchaseExtraVaultCost { get; set; } = 200;

    /// <summary>Gets or sets the coin currency for unlocking extra vault pages.</summary>
    public CashShopCoinType PurchaseCoinType { get; set; } = CashShopCoinType.WCoinC;

    /// <summary>Gets or sets the JSON state file name.</summary>
    [MaxLength(260)]
    public string FileName { get; set; } = HnmoSaveFolder.DefaultStateFileName;
}
