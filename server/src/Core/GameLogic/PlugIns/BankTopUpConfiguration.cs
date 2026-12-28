// <copyright file="BankTopUpConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Properties;

/// <summary>Configuration for <see cref="BankTopUpPlugIn"/>.</summary>
public class BankTopUpConfiguration
{
    /// <summary>Gets or sets the default beneficiary account holder name used on QR codes when an account omits <see cref="BankTopUpAccount.Holder"/>.</summary>
    [Display(Name = nameof(PlugInResources.BankTopUpConfiguration_AccountName_Caption), Description = nameof(PlugInResources.BankTopUpConfiguration_AccountName_Description), ResourceType = typeof(PlugInResources))]
    public string AccountName { get; set; } = string.Empty;

    /// <summary>Gets or sets the configured receiving bank accounts.</summary>
    [Display(Name = nameof(PlugInResources.BankTopUpConfiguration_Accounts_Caption), Description = nameof(PlugInResources.BankTopUpConfiguration_Accounts_Description), ResourceType = typeof(PlugInResources))]
    public List<BankTopUpAccount> Accounts { get; set; } = [];

    /// <summary>Gets or sets the legacy Techcombank account number (BIN <c>970407</c>).</summary>
    [Display(Name = nameof(PlugInResources.BankTopUpConfiguration_TechcombankAccount_Caption), Description = nameof(PlugInResources.BankTopUpConfiguration_TechcombankAccount_Description), ResourceType = typeof(PlugInResources))]
    public string TechcombankAccount { get; set; } = string.Empty;

    /// <summary>Gets or sets the legacy Vietcombank account number (BIN <c>970436</c>).</summary>
    [Display(Name = nameof(PlugInResources.BankTopUpConfiguration_VietcombankAccount_Caption), Description = nameof(PlugInResources.BankTopUpConfiguration_VietcombankAccount_Description), ResourceType = typeof(PlugInResources))]
    public string VietcombankAccount { get; set; } = string.Empty;

    /// <summary>Gets or sets how many VND buy one CashShop coin.</summary>
    [Range(1, 10_000_000)]
    [Display(Name = nameof(PlugInResources.BankTopUpConfiguration_VndPerCoin_Caption), Description = nameof(PlugInResources.BankTopUpConfiguration_VndPerCoin_Description), ResourceType = typeof(PlugInResources))]
    public int VndPerCoin { get; set; } = 100;

    /// <summary>Gets or sets the minimum accepted VND transfer amount.</summary>
    [Range(1_000, 100_000_000)]
    [Display(Name = nameof(PlugInResources.BankTopUpConfiguration_MinimumVnd_Caption), Description = nameof(PlugInResources.BankTopUpConfiguration_MinimumVnd_Description), ResourceType = typeof(PlugInResources))]
    public int MinimumVnd { get; set; } = 10_000;

    /// <summary>Gets or sets which CashShop coin currency is credited.</summary>
    [Display(Name = nameof(PlugInResources.BankTopUpConfiguration_CoinType_Caption), Description = nameof(PlugInResources.BankTopUpConfiguration_CoinType_Description), ResourceType = typeof(PlugInResources))]
    public CashShopCoinType CoinType { get; set; } = CashShopCoinType.WCoinC;

    /// <summary>Gets or sets the short alphanumeric prefix prepended to generated bank transfer codes.</summary>
    [Required]
    [RegularExpression(@"^[A-Za-z0-9]{2,10}$")]
    [Display(Name = nameof(PlugInResources.BankTopUpConfiguration_TransferPrefix_Caption), Description = nameof(PlugInResources.BankTopUpConfiguration_TransferPrefix_Description), ResourceType = typeof(PlugInResources))]
    public string TransferPrefix { get; set; } = "HNMO";

    /// <summary>Gets or sets the shared secret token used to authenticate Casso webhooks.</summary>
    [Display(Name = nameof(PlugInResources.BankTopUpConfiguration_CassoSecureToken_Caption), Description = nameof(PlugInResources.BankTopUpConfiguration_CassoSecureToken_Description), ResourceType = typeof(PlugInResources))]
    public string CassoSecureToken { get; set; } = string.Empty;

    /// <summary>Gets or sets the shared API key used to authenticate SePay webhooks.</summary>
    [Display(Name = nameof(PlugInResources.BankTopUpConfiguration_SepayApiKey_Caption), Description = nameof(PlugInResources.BankTopUpConfiguration_SepayApiKey_Description), ResourceType = typeof(PlugInResources))]
    public string SepayApiKey { get; set; } = string.Empty;
}
