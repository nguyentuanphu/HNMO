// <copyright file="IUpdateVaultMoneyPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Vault;

/// <summary>
/// Shows the money in the vault.
/// </summary>
public interface IUpdateVaultMoneyPlugIn : IViewPlugIn
{
    /// <summary>Shows the current amount after money was moved.</summary>
    /// <param name="success">If set to <c>true</c>, it succeeded.</param>
    /// <returns>The task.</returns>
    ValueTask UpdateVaultMoneyAsync(bool success);
}
