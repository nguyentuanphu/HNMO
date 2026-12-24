// <copyright file="CashShopPackageBuyingArgs.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel;
using HNMO.DataModel.Configuration;

/// <summary>Somebody wants to buy a package.</summary>
/// <param name="buyer">The buyer.</param>
/// <param name="package">The package.</param>
/// <param name="recipientName">The character which gets it as a gift, if it is one.</param>
public class CashShopPackageBuyingArgs(Player buyer, CashShopPackage package, string? recipientName) : CancelEventArgs
{
    /// <summary>Gets the buyer.</summary>
    public Player Buyer { get; } = buyer;

    /// <summary>Gets the package.</summary>
    public CashShopPackage Package { get; } = package;

    /// <summary>Gets the name of the character which gets the package as a gift; <c>null</c> if it isn't one.</summary>
    public string? RecipientName { get; } = recipientName;
}
