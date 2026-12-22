// <copyright file="IShowVaultPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Vault;

/// <summary>
/// Opens the vault.
/// </summary>
public interface IShowVaultPlugIn : IViewPlugIn
{
    /// <summary>Shows the vault with its items.</summary>
    /// <returns>The task.</returns>
    ValueTask ShowVaultAsync();
}
