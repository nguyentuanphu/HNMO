// <copyright file="IUpdateVaultStatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Vault;

/// <summary>
/// Shows whether the vault is locked.
/// </summary>
public interface IUpdateVaultStatePlugIn : IViewPlugIn
{
    /// <summary>Shows the current state.</summary>
    /// <returns>The task.</returns>
    ValueTask UpdateStateAsync();
}
