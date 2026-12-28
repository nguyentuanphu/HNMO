// <copyright file="BankTopUpPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>Enables automated and manual VietQR, Casso, and SePay bank top-ups into CashShop coins.</summary>
[Guid("C4F1A7D2-3B8E-4E59-9A16-7D2E5B3C8F41")]
[PlugIn]
[Display(Name = nameof(PlugInResources.BankTopUpPlugIn_Name), Description = nameof(PlugInResources.BankTopUpPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class BankTopUpPlugIn : IFeaturePlugIn, ISupportCustomConfiguration<BankTopUpConfiguration>, ISupportDefaultCustomConfiguration, IDisabledByDefault
{
    /// <summary>The legacy Techcombank NAPAS BIN.</summary>
    public const string TechcombankBin = VietnameseBanks.TechcombankBin;

    /// <summary>The legacy Vietcombank NAPAS BIN.</summary>
    public const string VietcombankBin = VietnameseBanks.VietcombankBin;

    /// <inheritdoc />
    public BankTopUpConfiguration? Configuration { get; set; }

    /// <inheritdoc />
    public object CreateDefaultConfig() => new BankTopUpConfiguration();
}
