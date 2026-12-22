// <copyright file="IShowVaultLockChangeResponse.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Vault;

/// <summary>
/// Shows the result of locking or unlocking the vault.
/// </summary>
public interface IShowVaultLockChangeResponse : IViewPlugIn
{
    /// <summary>Shows the result.</summary>
    /// <param name="result">The result.</param>
    /// <returns>The task.</returns>
    ValueTask ShowResponseAsync(VaultLockChangeResult result);
}
