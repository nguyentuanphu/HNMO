// <copyright file="CashShopPackage.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration;

using System.Globalization;

/// <summary>
/// A package of the cash shop.
/// </summary>
[Cloneable]
public partial class CashShopPackage
{
    /// <summary>Gets or sets the sequence of the package.</summary>
    public int PackageSequence { get; set; }

    /// <summary>Gets or sets the name.</summary>
    public LocalizedString Name { get; set; } = string.Empty;

    /// <summary>Gets or sets the price.</summary>
    public int Price { get; set; }

    /// <summary>Gets or sets the type of the coins.</summary>
    public CashShopCoinType CoinType { get; set; }

    /// <summary>Gets or sets a value indicating whether the package is for sale.</summary>
    public bool IsForSale { get; set; }

    /// <summary>Gets or sets a value indicating whether the package can be a gift.</summary>
    public bool IsGiftable { get; set; }

    /// <summary>Gets or sets a value indicating whether the package is a bundle.</summary>
    public bool IsBundle { get; set; }

    /// <summary>Gets the products.</summary>
    [MemberOfAggregate]
    public virtual ICollection<CashShopProduct> Products { get; protected set; } = null!;

    /// <summary>Shows the sequence and the name, in the language of the user interface.</summary>
    /// <returns>The text.</returns>
    public override string ToString() => $"{this.PackageSequence}: {this.Name.GetTranslation(CultureInfo.CurrentUICulture)}";
}
