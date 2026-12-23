// <copyright file="UnlockVaultAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Vault;

using HNMO.GameLogic.Views.Vault;

/// <summary>Unlocks the vault with its PIN.</summary>
/// <remarks>Missing: the limit for wrong PINs, which belongs to the safety of accounts.</remarks>
public class UnlockVaultAction
{
    /// <summary>Unlocks the vault until the account logs out.</summary>
    /// <param name="player">The player.</param>
    /// <param name="pin">The PIN.</param>
    /// <returns>The task.</returns>
    public async ValueTask UnlockVaultAsync(Player player, string pin)
    {
        if (await player.GameContext.Restrictions.RefuseInRealmAsync(player, RestrictedAction.Vault).ConfigureAwait(false))
        {
            return;
        }

        var isUnlocked = await player.RunPersistenceExclusiveAsync(() =>
        {
            if (player.IsVaultLocked && player.Account?.VaultPassword == pin)
            {
                player.UnlockVault();
            }

            return ValueTask.FromResult(!player.IsVaultLocked);
        }).ConfigureAwait(false);
        await player.InvokeViewPlugInAsync<IShowVaultLockChangeResponse>(
            x => x.ShowResponseAsync(isUnlocked ? VaultLockChangeResult.Unlocked : VaultLockChangeResult.UnlockFailedByWrongPin)).ConfigureAwait(false);
    }
}
