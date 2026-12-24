// <copyright file="ICashShopPackageBoughtPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;

/// <summary>Is called after a package was bought in the cash shop.</summary>
[Guid("F6F3ABA9-30BC-488A-A65B-8F5E4AB0BA04")]
[PlugInPoint("Cash shop package bought", "Is called after a package was bought in the cash shop.")]
public interface ICashShopPackageBoughtPlugIn
{
    /// <summary>Is called when the purchase is saved.</summary>
    /// <param name="buyer">The buyer.</param>
    /// <param name="package">The package.</param>
    /// <param name="recipientName">The name of the character which gets it as a gift; <c>null</c> if it isn't one.</param>
    /// <returns>The task.</returns>
    /// <remarks>Unconfirmed: the name and the parameters.</remarks>
    ValueTask PackageBoughtAsync(Player buyer, CashShopPackage package, string? recipientName);
}
