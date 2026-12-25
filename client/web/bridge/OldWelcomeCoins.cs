// Up to 1.0.7 the website gave the welcome coins, with the amount of "Portal:StartingCoins" and the coin type of
// "Portal:StartingCoinType" (web/appsettings.json, which an update keeps, the environment or the command line). Since 1.0.8
// the game server gives them, with the amount of the host's settings. A host who had set another amount, or 0, keeps it:
// the first start of 1.0.8 takes it over, before the game server starts and gives missed coins.
using HNMO.Interfaces;

internal static class OldWelcomeCoins
{
    private static readonly string[] CoinTypes = ["WCoinC", "WCoinP", "GoblinPoints"];

    /// <summary>Takes the old amount over, once: later the amount in the host's settings counts.</summary>
    /// <param name="settingsPath">The host's settings file; it can be read.</param>
    /// <param name="settings">The settings which were read from it.</param>
    /// <param name="isNewFile">Whether this start made the file, so that the amount in it is only the default.</param>
    /// <param name="portal">The website's settings.</param>
    /// <returns>What happened, for the console; <c>null</c> when there was nothing to do.</returns>
    public static string? TakeOver(string settingsPath, HostSettings settings, bool isNewFile, IConfiguration portal)
    {
        Environment.SetEnvironmentVariable(HostSettingsStore.WelcomeCoinsWaitVariableName, null);
        var oldAmount = portal["StartingCoins"];
        var oldType = portal["StartingCoinType"];
        if ((string.IsNullOrWhiteSpace(oldAmount) && string.IsNullOrWhiteSpace(oldType))
            || (!isNewFile && HostSettingsStore.HoldsWelcomeCoins(settingsPath)))
        {
            return null;
        }

        var amount = settings.WelcomeCoins;
        var type = string.IsNullOrWhiteSpace(oldType)
            ? settings.WelcomeCoinType
            : CoinTypes.FirstOrDefault(known => known.Equals(oldType.Trim(), StringComparison.OrdinalIgnoreCase));
        if (type is null || (!string.IsNullOrWhiteSpace(oldAmount) && !int.TryParse(oldAmount, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out amount)))
        {
            return Wait("the amount or coin type isn't valid / số lượng hoặc loại coin không hợp lệ");
        }

        amount = Math.Max(0, amount);
        try
        {
            HostSettingsStore.SetWelcomeCoins(settingsPath, amount, type);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Wait(ex.Message);
        }

        settings.WelcomeCoins = amount;
        settings.WelcomeCoinType = type;
        return $"HNMO: welcome coins for new accounts taken over from the website's old setting: {amount} {type} / đã lấy số coin chào mừng từ cài đặt cũ của trang web: {amount} {type}";
    }

    /// <summary>The game servers, which inherit the variable, give no welcome coins until the settings hold an amount.</summary>
    private static string Wait(string why)
    {
        Environment.SetEnvironmentVariable(HostSettingsStore.WelcomeCoinsWaitVariableName, "1");
        return "HNMO: the website's old setting of the welcome coins couldn't be taken over, so nobody gets them yet. Set the amount in the admin panel, Coins & currencies. / "
            + $"Chưa lấy được số coin chào mừng từ cài đặt cũ của trang web nên chưa tặng ai. Hãy đặt số lượng trong bảng quản trị, trang Xu & tiền tệ. ({why})";
    }
}
