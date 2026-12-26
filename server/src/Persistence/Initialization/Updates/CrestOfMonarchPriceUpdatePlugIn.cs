// <copyright file="CrestOfMonarchPriceUpdatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.DataModel.Configuration;
using HNMO.Interfaces;
using HNMO.Persistence.Initialization.Items;
using HNMO.Persistence.Initialization.Properties;
using HNMO.PlugIns;

/// <summary>
/// This update sets the price of the Crest of Monarch (Loch's Feather +1) to the reference value of 100,000 zen;
/// it was 7,500,000. A price the host changed is kept, and the price of Loch's Feather +0 isn't touched.
/// </summary>
[PlugIn]
[Display(
    Name = nameof(PlugInResources.CrestOfMonarchPriceUpdatePlugIn_Name),
    Description = nameof(PlugInResources.CrestOfMonarchPriceUpdatePlugIn_Description),
    ResourceType = typeof(PlugInResources))]
[Guid("6D0F3B92-58C1-4E7A-A3D4-91B7E2C6054F")]
public class CrestOfMonarchPriceUpdatePlugIn : UpdatePlugInBase
{
    private const int CrestLevel = 1;
    private const long OldPrice = 7_500_000;
    private const long NewPrice = 100_000;

    /// <inheritdoc />
    public override string Name => PlugInResources.CrestOfMonarchPriceUpdatePlugIn_Name;

    /// <inheritdoc />
    public override string Description => PlugInResources.CrestOfMonarchPriceUpdatePlugIn_Description;

    /// <inheritdoc />
    public override string DataInitializationKey => VersionSeasonSix.DataInitialization.Id;

    /// <inheritdoc />
    public override bool IsMandatory => true;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 26, 10, 0, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    protected override ValueTask ApplyAsync(IContext context, GameConfiguration gameConfiguration)
    {
        var name = ItemPriceDefinitionNames.ResourceManager.GetLocalizedString(nameof(ItemPriceDefinitionNames.LochsFeather));
        var rows = gameConfiguration.ItemPriceDefinitions
            .Where(definition => definition.Name.SourceKey == name.SourceKey || definition.Name.ValueInNeutralLanguage == name.ValueInNeutralLanguage)
            .SelectMany(definition => definition.PricePerLevel)
            .Where(row => row.Level == CrestLevel && row.Price == OldPrice);
        foreach (var row in rows)
        {
            row.Price = NewPrice;
        }

        return ValueTask.CompletedTask;
    }
}
