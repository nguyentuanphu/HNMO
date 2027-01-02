// <copyright file="PlayerMoneyExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// Extensions to move money between the inventory and the vault of a <see cref="Player"/>.
/// </summary>
public static class PlayerMoneyExtensions
{
    /// <summary>
    /// Tries to remove the money from the player inventory.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="value">The value that should be removed.</param>
    /// <returns><c>True</c>, if the player inventory had enough money to remove; Otherwise, <c>false</c>.</returns>
    public static bool TryRemoveMoney(this Player player, int value)
    {
        if (player.Money < value)
        {
            return false;
        }

        player.Money = checked(player.Money - value);
        return true;
    }

    /// <summary>
    /// Tries to add the money to the player inventory.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="value">The value that should be added.</param>
    /// <returns><c>True</c>, if the player inventory had space to add money; Otherwise, <c>false</c>.</returns>
    public static bool TryAddMoney(this Player player, int value)
    {
        // Normal vault withdrawals/trades can legitimately move up to 2,000,000,000 Zen (max inventory cap).
        if (value < 0 || value > 2_000_000_000)
        {
            HNMO.Interfaces.ServerIncidentTelemetry.Default.ReportSecurityAnomaly(
                "ECONOMY_ZEN_SPIKE",
                "Unexpected single-call Zen spike or negative TryAddMoney.",
                new Dictionary<string, string> { ["deltaMagnitude"] = Math.Abs((long)value).ToString(System.Globalization.CultureInfo.InvariantCulture) },
                severity: "P1");
        }

        if (!player.CanAddMoney(value))
        {
            return false;
        }

        player.Money = checked(player.Money + value);
        return true;
    }

    /// <summary>
    /// Determines whether the money could be added to the player inventory, without adding it.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="value">The value that should be added.</param>
    /// <returns><c>True</c>, if <see cref="TryAddMoney"/> would add the money; Otherwise, <c>false</c>.</returns>
    public static bool CanAddMoney(this Player player, int value)
    {
        if (player.Money + value > player.GameContext?.Configuration?.MaximumInventoryMoney)
        {
            return false;
        }

        return player.Money + value >= 0;
    }

    /// <summary>
    /// Tries to deposit the money from the player inventory.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="value">The value that should be moved to the vault.</param>
    /// <returns><c>True</c>, if the player inventory had enough money to move; Otherwise, <c>false</c>.</returns>
    public static bool TryDepositVaultMoney(this Player player, uint value, bool recordLog = true)
    {
        if (player.Vault is null)
        {
            return false;
        }

        // The sum is calculated as long and limited to int.MaxValue, so it can't wrap and the value fits into an int.
        var maximum = player.GameContext?.Configuration?.MaximumVaultMoney ?? int.MaxValue;
        if ((long)player.Vault.ItemStorage.Money + value > maximum)
        {
            return false;
        }

        if (player.TryRemoveMoney((int)value))
        {
            return player.Vault.TryAddMoney((int)value) && (!recordLog || RecordVaultZen(player, -(long)value));
        }

        return false;
    }

    /// <summary>
    /// Tries to take the money from the vault.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="value">The value that should be retrieved from the vault.</param>
    /// <returns><c>True</c>, if the vault is not locked, had enough money to move and player inventory isn't maximum; Otherwise, <c>false</c>.</returns>
    public static bool TryTakeVaultMoney(this Player player, uint value, bool recordLog = true)
    {
        if (player.Vault is null || player.IsVaultLocked)
        {
            return false;
        }

        // The sum is calculated as long and limited to int.MaxValue, so it can't wrap and the value fits into an int.
        var maximum = player.GameContext?.Configuration?.MaximumInventoryMoney ?? int.MaxValue;
        if ((long)player.Money + value > maximum)
        {
            return false;
        }

        if (player.Vault.TryRemoveMoney((int)value))
        {
            return player.TryAddMoney((int)value) && (!recordLog || RecordVaultZen(player, value));
        }

        return false;
    }

    private static bool RecordVaultZen(Player player, long zen)
    {
        if (zen != 0 && player.GameContext is { } gameContext)
        {
            PlugIns.ActivityLog.ActivityLogPlugIn.Get(gameContext)?.RecordVaultZen(player, zen);
        }

        return true;
    }
}
