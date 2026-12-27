// <copyright file="BankTopUpAccount.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using HNMO.GameLogic.Properties;

/// <summary>A receiving bank account eligible for NAPAS 247 VietQR bank top-ups.</summary>
public class BankTopUpAccount
{
    /// <summary>Gets or sets the 6-digit NAPAS bank BIN (for example <c>970407</c> for Techcombank).</summary>
    [Required]
    [RegularExpression(@"^\d{6}$")]
    [Display(Name = nameof(PlugInResources.BankTopUpAccount_Bin_Caption), Description = nameof(PlugInResources.BankTopUpAccount_Bin_Description), ResourceType = typeof(PlugInResources))]
    public string Bin { get; set; } = string.Empty;

    /// <summary>Gets or sets the bank account number.</summary>
    [Required]
    [Display(Name = nameof(PlugInResources.BankTopUpAccount_Number_Caption), Description = nameof(PlugInResources.BankTopUpAccount_Number_Description), ResourceType = typeof(PlugInResources))]
    public string Number { get; set; } = string.Empty;

    /// <summary>Gets or sets the optional account holder display name.</summary>
    [Display(Name = nameof(PlugInResources.BankTopUpAccount_Holder_Caption), Description = nameof(PlugInResources.BankTopUpAccount_Holder_Description), ResourceType = typeof(PlugInResources))]
    public string Holder { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether players can top up to this account.</summary>
    [Display(Name = nameof(PlugInResources.BankTopUpAccount_Active_Caption), Description = nameof(PlugInResources.BankTopUpAccount_Active_Description), ResourceType = typeof(PlugInResources))]
    public bool Active { get; set; } = true;
}
