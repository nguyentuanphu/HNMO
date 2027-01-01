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
    /// <summary>Minimum allowed contract deadline in hours.</summary>
    public const int MinDeadlineHours = 1;

    /// <summary>Maximum allowed fee percentage.</summary>
    public const double MaxFeePercent = 25.0;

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

    /// <summary>Gets or sets a value indicating whether the host explicitly acknowledged compliance for direct real-money transfer.</summary>
    public bool DirectVndComplianceAcknowledged { get; set; }

    /// <summary>Gets or sets a value indicating whether the host explicitly acknowledged compliance for host-mediated real-money transfer.</summary>
    public bool HostVndComplianceAcknowledged { get; set; }

    /// <summary>Gets or sets a value indicating whether the host explicitly acknowledged compliance for convertible trade credit.</summary>
    public bool TradeCreditComplianceAcknowledged { get; set; }

    /// <summary>Gets or sets the optional time zone ID for displaying contract timestamps; empty uses host <see cref="TimeZoneInfo.Local"/>.</summary>
    public string? TimeZoneId { get; set; }

    /// <summary>Gets or sets the optional public bank name displayed when host-mediated mode is active.</summary>
    public string? BankName { get; set; }

    /// <summary>Gets or sets the optional seller bond amount displayed in public browse.</summary>
    public long SellerBondAmount { get; set; }

    /// <summary>Gets a value indicating whether direct real-money transfer is effectively active (enabled + explicit compliance acknowledgement).</summary>
    public bool IsDirectVndActive => this.DirectVndEnabled && this.DirectVndComplianceAcknowledged;

    /// <summary>Gets a value indicating whether host-mediated real-money transfer is effectively active (enabled + explicit compliance acknowledgement).</summary>
    public bool IsHostVndActive => this.HostVndEnabled && this.HostVndComplianceAcknowledged;

    /// <summary>Gets a value indicating whether convertible trade credit is effectively active (enabled + explicit compliance acknowledgement).</summary>
    public bool IsTradeCreditActive => this.TradeCreditEnabled && this.TradeCreditComplianceAcknowledged;

    /// <summary>Gets the clamped fee percentage (<c>0..25</c>).</summary>
    public double EffectiveFeePercent => Math.Clamp(this.FeePercent, 0.0, MaxFeePercent);

    /// <summary>Gets the effective maximum deadline in hours (at least <c>1</c>).</summary>
    public int EffectiveMaxDeadlineHours => Math.Max(MinDeadlineHours, this.MaxDeadlineHours);

    /// <summary>Gets the effective default deadline in hours clamped to <c>1..EffectiveMaxDeadlineHours</c>.</summary>
    public int EffectiveDefaultDeadlineHours => Math.Clamp(this.DefaultDeadlineHours, MinDeadlineHours, this.EffectiveMaxDeadlineHours);

    /// <summary>Gets the effective maximum simultaneous open contracts per account (at least <c>1</c>).</summary>
    public int EffectiveMaxOpenContractsPerAccount => Math.Max(1, this.MaxOpenContractsPerAccount);

    /// <summary>Gets the effective minimum account age in days (non-negative).</summary>
    public int EffectiveMinAccountAgeDays => Math.Max(0, this.MinAccountAgeDays);

    /// <summary>Gets the effective post-completion holding cooldown in hours (non-negative).</summary>
    public int EffectivePostEscrowTradeCooldownHours => Math.Max(0, this.PostEscrowTradeCooldownHours);

    /// <summary>Resolves the configured time zone, falling back to host <see cref="TimeZoneInfo.Local"/>.</summary>
    /// <param name="timeZoneId">The optional IANA or system time zone ID.</param>
    /// <returns>The resolved <see cref="TimeZoneInfo"/>.</returns>
    public static TimeZoneInfo ResolveTimeZone(string? timeZoneId)
    {
        if (string.IsNullOrWhiteSpace(timeZoneId))
        {
            return TimeZoneInfo.Local;
        }

        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(timeZoneId.Trim());
        }
#pragma warning disable CA1031 // Unknown configured timezone safely falls back to host local time.
        catch (Exception)
#pragma warning restore CA1031
        {
            return TimeZoneInfo.Local;
        }
    }
}
