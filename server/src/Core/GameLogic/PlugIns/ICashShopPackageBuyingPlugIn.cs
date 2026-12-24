// <copyright file="ICashShopPackageBuyingPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;

/// <summary>Is called before a package is bought, and can prevent it.</summary>
[Guid("9A049232-237A-440F-A624-DB5198B0EA12")]
[PlugInPoint("Cash shop package buying", "Is called before a package is bought in the cash shop, which can be prevented.")]
public interface ICashShopPackageBuyingPlugIn
{
    /// <summary>A package is about to be bought.</summary>
    /// <param name="player">The buyer, who has the turn of the persistence.</param>
    /// <param name="package">The package.</param>
    /// <param name="products">The products which are bought.</param>
    /// <param name="giftRecipientName">The character which gets it; <c>null</c> if it isn't a gift.</param>
    /// <param name="eventArgs">The arguments with which it can be prevented.</param>
    /// <returns>The task.</returns>
    ValueTask PackageBuyingAsync(Player player, CashShopPackage package, IReadOnlyCollection<CashShopProduct> products, string? giftRecipientName, CancelEventArgs eventArgs);
}
