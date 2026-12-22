// <copyright file="VaultLockChangeResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Vault;

/// <summary>
/// The results of locking or unlocking the vault.
/// </summary>
public enum VaultLockChangeResult
{
    /// <summary>The PIN was wrong.</summary>
    UnlockFailedByWrongPin,

    /// <summary>No PIN could be set, because the vault is locked.</summary>
    SetPinFailedBecauseLock,

    /// <summary>The vault is unlocked.</summary>
    Unlocked,

    /// <summary>The PIN wasn't removed, because the password was wrong.</summary>
    RemovePinFailedByWrongPassword,
}
