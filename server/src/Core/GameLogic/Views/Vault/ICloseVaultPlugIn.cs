// <copyright file="ICloseVaultPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Vault;

/// <summary>
/// Closes the vault.
/// </summary>
public interface ICloseVaultPlugIn : IViewPlugIn
{
    /// <summary>Closes the vault in the client.</summary>
    /// <returns>The task.</returns>
    ValueTask CloseVaultAsync();
}
