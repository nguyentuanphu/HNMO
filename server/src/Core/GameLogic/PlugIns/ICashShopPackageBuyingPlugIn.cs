// <copyright file="ICashShopPackageBuyingPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;

/// <summary>Is called before a package is bought in the cash shop, which can be prevented.</summary>
[Guid("9A049232-237A-440F-A624-DB5198B0EA12")]
[PlugInPoint("Cash shop package buying", "Is called before a package is bought in the cash shop, which can be prevented.")]
public interface ICashShopPackageBuyingPlugIn
{
    /// <summary>Is called before the coins are taken. To prevent it, set <see cref="System.ComponentModel.CancelEventArgs.Cancel"/>.</summary>
    /// <param name="args">The details.</param>
    /// <returns>The task.</returns>
    /// <remarks>Unconfirmed: the name and the parameters.</remarks>
    ValueTask PackageBuyingAsync(CashShopPackageBuyingArgs args);
}
