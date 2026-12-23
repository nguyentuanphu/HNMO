// <copyright file="RemoveVaultPinAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Vault;

using HNMO.GameLogic.Views.Vault;

/// <summary>Removes the PIN of the vault.</summary>
/// <remarks>Unconfirmed: it's also possible while the vault is locked, for somebody who has forgotten the PIN.</remarks>
public class RemoveVaultPinAction
{
    /// <summary>Removes the PIN.</summary>
    /// <param name="player">The player.</param>
    /// <param name="accountPassword">The password of the account.</param>
    /// <returns>The task.</returns>
    public async ValueTask RemovePinAsync(Player player, string accountPassword)
    {
        if (await player.GameContext.Restrictions.RefuseInRealmAsync(player, RestrictedAction.Vault).ConfigureAwait(false))
        {
            return;
        }

        if (!await AccountPassword.IsRightAsync(player, accountPassword).ConfigureAwait(false))
        {
            await player.InvokeViewPlugInAsync<IShowVaultLockChangeResponse>(x => x.ShowResponseAsync(VaultLockChangeResult.RemovePinFailedByWrongPassword)).ConfigureAwait(false);
            return;
        }

        await player.RunPersistenceExclusiveAsync(() =>
        {
            if (player.Account is { } account)
            {
                account.VaultPassword = string.Empty;
            }

            return default;
        }).ConfigureAwait(false);
        await player.InvokeViewPlugInAsync<IUpdateVaultStatePlugIn>(x => x.UpdateStateAsync()).ConfigureAwait(false);
    }
}
