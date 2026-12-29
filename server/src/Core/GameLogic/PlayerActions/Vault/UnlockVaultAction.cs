// <copyright file="UnlockVaultAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Vault;

using System.Runtime.CompilerServices;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns.AccountSafety;
using HNMO.GameLogic.Views.Vault;

/// <summary>Unlocks the vault with its PIN using unified BCrypt/legacy verification and wrong-PIN lockout.</summary>
public class UnlockVaultAction
{
    private const int DefaultMaxWrongTries = 5;
    private static readonly TimeSpan DefaultLockoutDuration = TimeSpan.FromMinutes(30);
    private static readonly ConditionalWeakTable<Account, LockoutRecord> FallbackLockouts = [];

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
            if (player.IsVaultLocked)
            {
                if (AccountSafetyPlugIn.Find(player.GameContext) is { } safety)
                {
                    if (safety.TryVerifyPinWithLockout(player, pin, out _, out _))
                    {
                        safety.GrantSessionUnlock(player);
                    }
                }
                else if (VerifyWithFallbackLockout(player, pin))
                {
                    player.UnlockVault();
                }
            }

            return ValueTask.FromResult(!player.IsVaultLocked);
        }).ConfigureAwait(false);
        await player.InvokeViewPlugInAsync<IShowVaultLockChangeResponse>(
            x => x.ShowResponseAsync(isUnlocked ? VaultLockChangeResult.Unlocked : VaultLockChangeResult.UnlockFailedByWrongPin)).ConfigureAwait(false);
    }

    private static bool VerifyWithFallbackLockout(Player player, string pin)
    {
        if (player.Account is not { } account)
        {
            return false;
        }

        var now = player.GameContext.Clock.UtcNow;
        var record = FallbackLockouts.GetValue(account, static _ => new());
        lock (record)
        {
            if (record.LockedOutUntilUtc is { } until && now < until)
            {
                return false;
            }

            if (VaultPinSecurity.VerifyPin(pin, account.VaultPassword))
            {
                record.WrongTries = 0;
                record.LockedOutUntilUtc = null;
                return true;
            }

            record.WrongTries++;
            if (record.WrongTries >= DefaultMaxWrongTries)
            {
                record.LockedOutUntilUtc = now + DefaultLockoutDuration;
            }

            return false;
        }
    }

    private sealed class LockoutRecord
    {
        public int WrongTries { get; set; }

        public DateTime? LockedOutUntilUtc { get; set; }
    }
}
