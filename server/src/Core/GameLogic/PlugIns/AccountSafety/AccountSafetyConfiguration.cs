// <copyright file="AccountSafetyConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.AccountSafety;

using System.ComponentModel.DataAnnotations;
using HNMO.GameLogic.Properties;

/// <summary>Configuration for <see cref="AccountSafetyPlugIn"/>.</summary>
public sealed class AccountSafetyConfiguration
{
    /// <summary>Gets or sets the JSON state file path.</summary>
    [MaxLength(260)]
    [Display(Name = nameof(PlugInResources.AccountSafetyConfiguration_FileName_Name), Description = nameof(PlugInResources.AccountSafetyConfiguration_FileName_Description), ResourceType = typeof(PlugInResources))]
    public string FileName { get; set; } = "../save/hnmo-state.json";

    public bool RequireForVault { get; set; } = true;
    public bool RequireForTrade { get; set; } = true;
    public bool RequireForPersonalStore { get; set; } = true;
    public bool RequireForValuableItems { get; set; }
    public int ValuableMinimumLevel { get; set; } = 9;
    public int UnlockedMinutes { get; set; }
    public int MaxWrongTries { get; set; } = 5;
    public int LockoutMinutes { get; set; } = 30;
    public bool AllowWebsitePinChange { get; set; } = true;
    public bool ItemLockEnabled { get; set; } = true;
    public int UnlockWaitHours { get; set; } = 24;
    public int MaxLockedItems { get; set; } = 50;
}
