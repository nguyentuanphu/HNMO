// <copyright file="SetVaultPinAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Vault;

using HNMO.GameLogic.Views.Vault;

/// <summary>
/// Action which sets a new pin for the vault of a player, if the correct account password is provided.
/// </summary>
public class SetVaultPinAction
{
    /// <summary>
    /// Sets a new pin for the vault of a player, if the correct account password is provided.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="newPin">The new pin.</param>
    /// <param name="accountPassword">The account password.</param>
    public async ValueTask SetPinAsync(Player player, string newPin, string accountPassword)
    {
        if (!player.IsEveryItemStored)
        {
            var isVi = string.Equals(player.Culture.TwoLetterISOLanguageName, "vi", StringComparison.OrdinalIgnoreCase);
            await player.ShowBlueMessageAsync(isVi
                ? "Hãy cất vật phẩm ở cửa sổ khác vào túi đồ trước."
                : "Put the items from the other window back into your bag first.").ConfigureAwait(false);
            await player.InvokeViewPlugInAsync<IShowVaultLockChangeResponse>(p => p.ShowResponseAsync(VaultLockChangeResult.SetPinFailedBecauseLock)).ConfigureAwait(false);
            return;
        }

        if (player.Account is null || player.IsVaultLocked)
        {
            await player.InvokeViewPlugInAsync<IShowVaultLockChangeResponse>(p => p.ShowResponseAsync(VaultLockChangeResult.SetPinFailedBecauseLock)).ConfigureAwait(false);
            return;
        }

        if (BCrypt.Net.BCrypt.Verify(accountPassword, player.Account.PasswordHash))
        {
            var previousPassword = player.Account.VaultPassword;
            // HNMO's account safety: the PIN is kept hashed; setting it counts as entered.
            player.Account.VaultPassword = int.TryParse(newPin, out var number) && PlugIns.AccountSafety.AccountSafetyEngine.PinOf(number) is { } normalized
                ? PlugIns.AccountSafety.AccountSafetyEngine.HashPin(normalized)
                : newPin;

            bool saved;
            try
            {
                saved = await player.SaveProgressAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                player.Logger.LogError(ex, "Saving new vault PIN failed for {Player}.", player.Name);
                saved = false;
            }

            if (!saved)
            {
                player.Account.VaultPassword = previousPassword;
                var isVi = string.Equals(player.Culture.TwoLetterISOLanguageName, "vi", StringComparison.OrdinalIgnoreCase);
                await player.ShowBlueMessageAsync(isVi ? "Không thể lưu mã PIN rương đồ. Vui lòng thử lại." : "Could not save the vault PIN. Please try again.").ConfigureAwait(false);
                await player.InvokeViewPlugInAsync<IShowVaultLockChangeResponse>(p => p.ShowResponseAsync(VaultLockChangeResult.SetPinFailedBecauseLock)).ConfigureAwait(false);
                return;
            }

            PlugIns.AccountSafety.AccountSafetyPlugIn.Get(player.GameContext)?.PinSetInGame(player);
            await player.InvokeViewPlugInAsync<IShowVaultLockChangeResponse>(p => p.ShowResponseAsync(VaultLockChangeResult.Unlocked)).ConfigureAwait(false);
        }
        else
        {
            await player.InvokeViewPlugInAsync<IShowVaultLockChangeResponse>(p => p.ShowResponseAsync(VaultLockChangeResult.SetPinFailedBecauseLock)).ConfigureAwait(false);
        }
    }
}