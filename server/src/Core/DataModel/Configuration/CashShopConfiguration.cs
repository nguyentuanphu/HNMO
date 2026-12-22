// <copyright file="CashShopConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration;

/// <summary>
/// The configuration of the cash shop.
/// </summary>
[Cloneable]
public partial class CashShopConfiguration
{
    /// <summary>Gets or sets the sale zone of the script.</summary>
    public short ScriptSaleZone { get; set; }

    /// <summary>Gets or sets the year of the script.</summary>
    public short ScriptYear { get; set; }

    /// <summary>Gets or sets the id of the year of the script.</summary>
    public short ScriptYearId { get; set; }

    /// <summary>Gets or sets the sale zone of the banner.</summary>
    public short BannerSaleZone { get; set; }

    /// <summary>Gets or sets the year of the banner.</summary>
    public short BannerYear { get; set; }

    /// <summary>Gets or sets the id of the year of the banner.</summary>
    public short BannerYearId { get; set; }

    /// <summary>Gets the packages.</summary>
    [MemberOfAggregate]
    public virtual ICollection<CashShopPackage> Packages { get; protected set; } = null!;
}
