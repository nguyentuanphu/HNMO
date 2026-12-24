// <copyright file="PlayerViews.Vault.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Players;

using HNMO.GameLogic.Views.Vault;

/// <summary>The money of the vault which the client is told.</summary>
internal sealed partial class PlayerViews : IUpdateVaultMoneyPlugIn
{
    /// <inheritdoc />
    public ValueTask UpdateVaultMoneyAsync(bool success) => this.Write($"vault money {success}");
}
