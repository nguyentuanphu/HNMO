// <copyright file="LuckyCoinItemUpdatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.DataModel.Configuration;
using HNMO.Persistence.Initialization.Properties;
using HNMO.PlugIns;

/// <summary>
/// Adds the Lucky Coin (14:100), which the exchange at Delgado and <c>/luckycoin</c> ask for.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.LuckyCoinItemUpdatePlugIn_Name), Description = nameof(PlugInResources.LuckyCoinItemUpdatePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("64C8F1D3-2B07-4E9A-9D56-E1A37B40F825")]
public class LuckyCoinItemUpdatePlugIn : UpdatePlugInBase
{
    /// <inheritdoc />
    public override string Name => PlugInResources.LuckyCoinItemUpdatePlugIn_Name;

    /// <inheritdoc />
    public override string Description => PlugInResources.LuckyCoinItemUpdatePlugIn_Description;

    /// <inheritdoc />
    public override string DataInitializationKey => VersionSeasonSix.DataInitialization.Id;

    /// <inheritdoc />
    public override bool IsMandatory => true;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 25, 0, 0, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    protected override ValueTask ApplyAsync(IContext context, GameConfiguration gameConfiguration)
    {
        S6EventsMonstersAndItemsUpdatePlugIn.ApplyItems(context, gameConfiguration);

        // The coin has the price of the Golden Cherry Blossom Branch: 300 zen for each piece.
        if (gameConfiguration.Items.FirstOrDefault(i => i.Group == 14 && i.Number == 100) is { PriceDefinition: null } coin)
        {
            coin.PriceDefinition = gameConfiguration.Items.FirstOrDefault(i => i.Group == 14 && i.Number == 90)?.PriceDefinition;
        }
        return ValueTask.CompletedTask;
    }
}
