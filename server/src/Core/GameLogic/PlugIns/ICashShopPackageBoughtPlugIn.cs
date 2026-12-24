// <copyright file="ICashShopPackageBoughtPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;

/// <summary>Is called after a package was bought and saved.</summary>
[Guid("F6F3ABA9-30BC-488A-A65B-8F5E4AB0BA04")]
[PlugInPoint("Cash shop package bought", "Is called after a package was bought in the cash shop.")]
public interface ICashShopPackageBoughtPlugIn
{
    /// <summary>A package was bought.</summary>
    /// <param name="player">The buyer.</param>
    /// <param name="package">The package.</param>
    /// <param name="products">The products which were bought.</param>
    /// <param name="price">The price.</param>
    /// <param name="giftRecipientName">The character which gets it; <c>null</c> if it isn't a gift.</param>
    /// <returns>The task.</returns>
    ValueTask PackageBoughtAsync(Player player, CashShopPackage package, IReadOnlyCollection<CashShopProduct> products, int price, string? giftRecipientName);
}
