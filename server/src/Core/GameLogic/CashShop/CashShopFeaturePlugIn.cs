// <copyright file="CashShopFeaturePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CashShop;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>Switches the cash shop on. The setup of the classic realm switches it off.</summary>
[Guid("8F5E4988-DB22-4313-BDBD-09A680AD92F8")]
[PlugIn]
[Display(Name = nameof(PlugInResources.CashShopFeaturePlugIn_Name), Description = nameof(PlugInResources.CashShopFeaturePlugIn_Description), ResourceType = typeof(PlugInResources))]
public class CashShopFeaturePlugIn : IFeaturePlugIn, ISupportCustomConfiguration<CashShopSettings>, ISupportDefaultCustomConfiguration
{
    /// <inheritdoc />
    public CashShopSettings? Configuration { get; set; }

    /// <inheritdoc />
    public object CreateDefaultConfig() => new CashShopSettings();

    /// <summary>Gets the settings of the shop of a game.</summary>
    /// <param name="gameContext">The game.</param>
    /// <returns>The settings; <c>null</c> if there is no shop.</returns>
    internal static CashShopSettings? GetSettings(IGameContext gameContext)
        => new FeaturePlugInContainer(gameContext.PlugInManager).GetPlugIn<CashShopFeaturePlugIn>() is { } feature ? feature.Configuration ??= new() : null;
}
