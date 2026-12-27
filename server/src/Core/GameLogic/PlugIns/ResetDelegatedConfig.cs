// <copyright file="ResetDelegatedConfig.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using HNMO.DataModel.Configuration;

/// <summary>Delegated offline auto-reset settings for <see cref="ResetOptionsConfiguration"/>.</summary>
public class ResetDelegatedConfig
{
    /// <summary>Gets or sets a value indicating whether delegated auto-reset is enabled.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Gets or sets extra Zen charged per delegated reset.</summary>
    public long ExtraZen { get; set; }

    /// <summary>Gets or sets extra coins charged per delegated reset.</summary>
    public int ExtraCoins { get; set; }

    /// <summary>Gets or sets the coin type for <see cref="ExtraCoins"/>.</summary>
    public CashShopCoinType ExtraCoinType { get; set; } = CashShopCoinType.GoblinPoints;

    /// <summary>Gets or sets the daily delegated reset limit (0 or negative for unlimited).</summary>
    public int DailyLimit { get; set; }

    /// <summary>Gets or sets a value indicating whether allocated stats are preserved on delegated resets.</summary>
    public bool KeepBuild { get; set; } = true;

    /// <summary>Gets or sets the polling interval in seconds.</summary>
    public int CheckSeconds { get; set; } = 30;
}
