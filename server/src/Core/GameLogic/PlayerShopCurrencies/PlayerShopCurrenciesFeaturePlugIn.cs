// <copyright file="PlayerShopCurrenciesFeaturePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerShopCurrencies;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>Allows prices in items and coins in personal stores.</summary>
[Guid("FF970BE2-DF92-4371-9FE0-C16E9DCA7AB9")]
[PlugIn]
[Display(Name = nameof(PlugInResources.PlayerShopCurrenciesFeaturePlugIn_Name), Description = nameof(PlugInResources.PlayerShopCurrenciesFeaturePlugIn_Description), ResourceType = typeof(PlugInResources))]
public class PlayerShopCurrenciesFeaturePlugIn : IFeaturePlugIn, ISupportCustomConfiguration<PlayerShopCurrenciesConfiguration>, ISupportDefaultCustomConfiguration, IDisabledByDefault
{
    /// <inheritdoc />
    public PlayerShopCurrenciesConfiguration? Configuration { get; set; }

    /// <inheritdoc />
    public object CreateDefaultConfig() => new PlayerShopCurrenciesConfiguration();
}
