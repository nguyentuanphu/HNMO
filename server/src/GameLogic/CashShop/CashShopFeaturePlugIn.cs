// <copyright file="CashShopFeaturePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CashShop;

using System.Runtime.InteropServices;
using HNMO.PlugIns;

/// <summary>
/// The feature plugin of the cash shop. When it's deactivated, the cash shop is closed,
/// and it holds the <see cref="CashShopSettings"/>.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.CashShopFeaturePlugIn_Name), Description = nameof(PlugInResources.CashShopFeaturePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("8F5E4988-DB22-4313-BDBD-09A680AD92F8")]
public class CashShopFeaturePlugIn : IFeaturePlugIn, ISupportCustomConfiguration<CashShopSettings>, ISupportDefaultCustomConfiguration
{
    /// <summary>
    /// Gets a value indicating whether the cash shop is only open for what players already have: they spend their coins and
    /// take out what they bought, but no way to new coins is open. See <see cref="IHubFeatureGate.IsFeatureClosing"/>.
    /// </summary>
    public static bool IsClosing => HubFeatureGate.Default.IsFeatureClosing("payments-vip:cashshop");

    /// <summary>
    /// Gets a value indicating whether this host may give players new coins. Everything which makes coins that nobody had
    /// before asks this; coins which only change hands, come back or are owed already don't. The test
    /// <c>NewCoinsGuardTests</c> knows every place which writes coins.
    /// </summary>
    public static bool GivesNewCoins => HubFeatureGate.Default.IsFeatureAllowed("payments-vip:cashshop");

    /// <inheritdoc />
    public CashShopSettings? Configuration { get; set; }

    /// <summary>
    /// Gets the settings of the cash shop.
    /// </summary>
    /// <param name="gameContext">The game context.</param>
    /// <returns>The settings; <c>null</c>, if the cash shop feature is deactivated.</returns>
    public static CashShopSettings? GetSettings(IGameContext gameContext)
    {
        return gameContext.FeaturePlugIns.GetPlugIn<CashShopFeaturePlugIn>() is { } plugIn
            ? plugIn.Configuration ?? new CashShopSettings()
            : null;
    }

    /// <inheritdoc />
    public object CreateDefaultConfig()
    {
        return new CashShopSettings();
    }
}
