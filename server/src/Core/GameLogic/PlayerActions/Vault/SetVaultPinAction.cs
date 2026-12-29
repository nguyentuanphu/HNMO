// <copyright file="SetVaultPinAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Vault;

using HNMO.GameLogic.PlugIns.AccountSafety;
using HNMO.GameLogic.Views.Vault;

/// <summary>Sets the PIN of the vault.</summary>
/// <remarks>
/// Unconfirmed: the vault stays unlocked for whoever sets the PIN, until the account logs out, and a wrong password is answered like the one
/// for removing the PIN. The caller checks before that the vault is open, and that the PIN has four digits. Missing: the PIN of the safety of accounts.
/// </remarks>
public class SetVaultPinAction
{
    /// <summary>Sets the PIN.</summary>
    /// <param name="player">The player.</param>
    /// <param name="newPin">The PIN.</param>
    /// <param name="accountPassword">The password of the account.</param>
    /// <returns>The task.</returns>
    public async ValueTask SetPinAsync(Player player, string newPin, string accountPassword)
    {
        if (await player.GameContext.Restrictions.RefuseInRealmAsync(player, RestrictedAction.Vault).ConfigureAwait(false))
        {
            return;
        }

        VaultLockChangeResult? failure = player.IsVaultLocked ? VaultLockChangeResult.SetPinFailedBecauseLock : null;
        if (failure is null && !await AccountPassword.IsRightAsync(player, accountPassword).ConfigureAwait(false))
        {
            failure = VaultLockChangeResult.RemovePinFailedByWrongPassword;
        }

        failure ??= await player.RunPersistenceExclusiveAsync(() =>
        {
            if (player.Account is not { } account || player.IsVaultLocked)
            {
                return ValueTask.FromResult<VaultLockChangeResult?>(VaultLockChangeResult.SetPinFailedBecauseLock);
            }

            player.UnlockVault();
            account.VaultPassword = string.IsNullOrEmpty(newPin) ? string.Empty : VaultPinSecurity.HashPin(newPin);
            return ValueTask.FromResult<VaultLockChangeResult?>(null);
        }).ConfigureAwait(false);
        if (failure is { } result)
        {
            await player.InvokeViewPlugInAsync<IShowVaultLockChangeResponse>(x => x.ShowResponseAsync(result)).ConfigureAwait(false);
        }
        else
        {
            await player.InvokeViewPlugInAsync<IUpdateVaultStatePlugIn>(x => x.UpdateStateAsync()).ConfigureAwait(false);
        }
    }
}
