// <copyright file="AccountPassword.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Vault;

using Microsoft.Extensions.Logging;

/// <summary>Checks the password of an account.</summary>
internal static class AccountPassword
{
    /// <summary>Checks the code which protects what can't be undone. The password is right too, for accounts without any code.</summary>
    /// <param name="player">The player.</param>
    /// <param name="code">The code or the password.</param>
    /// <returns><c>true</c> if it's one of the account.</returns>
    public static async Task<bool> IsCodeOrPasswordAsync(Player player, string code)
        => (player.Account is { SecurityCode.Length: > 0 } account && account.SecurityCode == code) || await IsRightAsync(player, code).ConfigureAwait(false);

    /// <summary>Checks the password. That takes time on purpose, but only the player who gives it waits for it.</summary>
    /// <param name="player">The player.</param>
    /// <param name="password">The password.</param>
    /// <returns><c>true</c> if it's the one of the account.</returns>
    public static Task<bool> IsRightAsync(Player player, string password) => Task.Run(() =>
    {
        try
        {
            return player.Account is { PasswordHash.Length: > 0 } account && BCrypt.Net.BCrypt.Verify(password, account.PasswordHash);
        }
        catch (Exception ex) when (ex is BCrypt.Net.SaltParseException or ArgumentException)
        {
            player.Logger.LogWarning(ex, "The stored hash of a password can't be read.");
            return false;
        }
    });
}
