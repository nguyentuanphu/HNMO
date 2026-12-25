// <copyright file="SeasonNineRingsUpdatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates.SeasonNine;

using System.Runtime.InteropServices;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.Attributes;
using HNMO.Persistence.Initialization.Items;
using HNMO.PlugIns;

/// <summary>
/// Season 9: wires Pet Panda's <see cref="Stats.IsPetPandaEquipped"/> flag and the stats/options
/// of the Season 9 transformation and decoration rings (13/77, 13/163, 13/164, 13/165, 13/169) on
/// existing Season 9 databases, while keeping 13/78 (Pink Panda Ring) inactive.
/// </summary>
[PlugIn]
[Display(Name = PlugInName, Description = PlugInDescription)]
[Guid("B9E3D7A2-4C1F-49E8-8A62-3D5F7C1E9042")]
public class SeasonNineRingsUpdatePlugIn : SeasonNineUpdatePlugInBase
{
    /// <summary>The plug-in name.</summary>
    internal const string PlugInName = "Season 9: transformation and decoration rings";

    /// <summary>The plug-in description.</summary>
    internal const string PlugInDescription = "Configures Brown Panda Ring (13/77), Robot Knight Ring (13/163), Mini Robot Ring (13/164), Great Heavenly Mage Ring (13/165), Decoration Ring (13/169), and Pet Panda (13/80) on existing Season 9 databases, keeping Pink Panda Ring (13/78) inactive.";

    /// <summary>Initializes a new instance of the <see cref="SeasonNineRingsUpdatePlugIn"/> class.</summary>
    public SeasonNineRingsUpdatePlugIn()
    {
    }

    /// <summary>Initializes a new instance of the <see cref="SeasonNineRingsUpdatePlugIn"/> class with an explicit season check.</summary>
    /// <param name="isSeasonNine">Returns <c>true</c> when running in Season 9 mode.</param>
    internal SeasonNineRingsUpdatePlugIn(Func<bool> isSeasonNine)
        : base(isSeasonNine)
    {
    }

    /// <inheritdoc />
    public override string Name => PlugInName;

    /// <inheritdoc />
    public override string Description => PlugInDescription;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 25, 7, 55, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    protected override ValueTask ApplySeasonNineAsync(IContext context, GameConfiguration gameConfiguration)
    {
        if (gameConfiguration.Items.FirstOrDefault(i => i.Group == (byte)ItemGroups.Misc1 && i.Number == 80) is { } petPanda
            && !petPanda.BasePowerUpAttributes.Any(a => a.TargetAttribute?.Id == Stats.IsPetPandaEquipped.Id))
        {
            var flag = context.CreateNew<ItemBasePowerUpDefinition>();
            flag.TargetAttribute = Stats.IsPetPandaEquipped.GetPersistent(gameConfiguration);
            flag.BaseValue = 1f;
            flag.AggregateType = AggregateType.AddRaw;
            petPanda.BasePowerUpAttributes.Add(flag);
        }

        foreach (var item in gameConfiguration.Items.Where(i =>
                     i.Group == (byte)ItemGroups.Misc1 && i.Number is 77 or 78 or 163 or 164 or 165 or 169))
        {
            SeasonNineOnlyItemsUpdatePlugIn.ConfigureSeasonNineRing(context, gameConfiguration, item);
        }

        return ValueTask.CompletedTask;
    }
}
