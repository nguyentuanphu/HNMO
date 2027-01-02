// <copyright file="RemoveVaultPinAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Vault;

using HNMO.GameLogic.Views.Vault;

/// <summary>
/// Action which removes the pin for the vault of a player, if the correct account password is provided.
/// </summary>
public class RemoveVaultPinAction
{
    /// <summary>
    ///  Removes the pin for the vault of a player, if the correct account password is provided.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="accountPassword">The account password.</param>
    public async ValueTask RemovePinAsync(Player player, string accountPassword)
    {
        if (!player.IsEveryItemStored)
        {
            var isVi = string.Equals(player.Culture.TwoLetterISOLanguageName, "vi", StringComparison.OrdinalIgnoreCase);
            await player.ShowBlueMessageAsync(isVi
                ? "Hãy cất vật phẩm ở cửa sổ khác vào túi đồ trước."
                : "Put the items from the other window back into your bag first.").ConfigureAwait(false);
            await player.InvokeViewPlugInAsync<IShowVaultLockChangeResponse>(p => p.ShowResponseAsync(VaultLockChangeResult.RemovePinFailedByWrongPassword)).ConfigureAwait(false);
            return;
        }

        if (player.Account is not null && BCrypt.Net.BCrypt.Verify(accountPassword, player.Account.PasswordHash))
        {
            var previousPassword = player.Account.VaultPassword;
            var previousLocked = player.IsVaultLocked;
            player.Account.VaultPassword = string.Empty;
            player.IsVaultLocked = false;

            bool saved;
            try
            {
                saved = await player.SaveProgressAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                player.Logger.LogError(ex, "Saving vault PIN removal failed for {Player}.", player.Name);
                saved = false;
            }

            if (!saved)
            {
                player.Account.VaultPassword = previousPassword;
                player.IsVaultLocked = previousLocked;
                var isVi = string.Equals(player.Culture.TwoLetterISOLanguageName, "vi", StringComparison.OrdinalIgnoreCase);
                await player.ShowBlueMessageAsync(isVi ? "Không thể lưu việc xoá mã PIN rương đồ. Vui lòng thử lại." : "Could not save removing the vault PIN. Please try again.").ConfigureAwait(false);
                await player.InvokeViewPlugInAsync<IShowVaultLockChangeResponse>(p => p.ShowResponseAsync(VaultLockChangeResult.RemovePinFailedByWrongPassword)).ConfigureAwait(false);
                return;
            }

            await player.InvokeViewPlugInAsync<IUpdateVaultStatePlugIn>(p => p.UpdateStateAsync()).ConfigureAwait(false);
        }
        else
        {
            await player.InvokeViewPlugInAsync<IShowVaultLockChangeResponse>(p => p.ShowResponseAsync(VaultLockChangeResult.RemovePinFailedByWrongPassword)).ConfigureAwait(false);
        }
    }
}