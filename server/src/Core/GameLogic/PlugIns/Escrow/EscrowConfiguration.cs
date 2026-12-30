// <copyright file="EscrowConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Escrow;

using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using HNMO.GameLogic.Properties;

/// <summary>Who pays the escrow contract fee.</summary>
public enum EscrowFeePayer
{
    Seller = 0,
    Buyer = 1,
    Split = 2,
}

/// <summary>Configuration for <see cref="EscrowContractsPlugIn"/>.</summary>
public sealed class EscrowConfiguration
{
    [Display(Name = nameof(PlugInResources.EscrowConfiguration_Enabled_Name), Description = nameof(PlugInResources.EscrowConfiguration_Enabled_Description), ResourceType = typeof(PlugInResources))]
    public bool Enabled { get; set; }

    [MaxLength(260)]
    [Display(Name = nameof(PlugInResources.EscrowConfiguration_FileName_Name), Description = nameof(PlugInResources.EscrowConfiguration_FileName_Description), ResourceType = typeof(PlugInResources))]
    public string FileName { get; set; } = "save/hnmo-escrow.json";

    [MaxLength(260)]
    public string ActivityLogFileName { get; set; } = "save/hnmo-state.json";

    public double FeePercent { get; set; } = 2.5;
    public long MinFee { get; set; } = 1;
    public long MaxFee { get; set; }
    public EscrowFeePayer FeePayer { get; set; } = EscrowFeePayer.Seller;

    [JsonConverter(typeof(EscrowCurrencyListJsonConverter))]
    public List<string> AllowedCurrencies { get; set; } =
        ["Zen", "WCoinC", "WCoinP", "GoblinPoints", "JewelBless", "JewelSoul", "JewelChaos", "JewelCreation", "JewelLife"];

    public int MaxOpenContractsPerAccount { get; set; } = 10;
    public int DefaultDeadlineHours { get; set; } = 24;
    public int MaxDeadlineHours { get; set; } = 168;
    public List<string> BannedItems { get; set; } = ["13:20"];
    public int MinAccountAgeDays { get; set; } = 3;
    public int PostEscrowTradeCooldownHours { get; set; } = 24;
    public bool RequireSecondPassword { get; set; } = true;
    public long HighValueThresholdCoins { get; set; } = 1000;
    public long HighValueThresholdZen { get; set; } = 100_000_000;
    public long HighValueThresholdJewels { get; set; } = 50;
    public bool DirectVndEnabled { get; set; }
    public bool HostVndEnabled { get; set; }
    public bool TradeCreditEnabled { get; set; }
}
