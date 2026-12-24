// <copyright file="SeasonNineAncientSetsUpdatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates.SeasonNine;

using System.Runtime.InteropServices;
using HNMO.DataModel.Configuration;
using HNMO.Persistence.Initialization.Properties;
using HNMO.Persistence.Initialization.VersionSeasonSix.Items;
using HNMO.PlugIns;

/// <summary>
/// Adds the ancient sets 50 to 63 on a Season 9 realm, and stops the drop of two items without any use there:
/// Gem of Secret (12, 20) and Blind Parchment (15, 25).
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.SeasonNineAncientSetsUpdatePlugIn_Name), Description = nameof(PlugInResources.SeasonNineAncientSetsUpdatePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("7F18187D-1E9E-4445-B87C-8E159341268D")]
public class SeasonNineAncientSetsUpdatePlugIn : SeasonNineUpdatePlugInBase
{
    /// <summary>
    /// Initializes a new instance of the <see cref="SeasonNineAncientSetsUpdatePlugIn"/> class.
    /// </summary>
    public SeasonNineAncientSetsUpdatePlugIn()
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="SeasonNineAncientSetsUpdatePlugIn"/> class with a test season selector.
    /// </summary>
    /// <param name="isSeasonNine">Returns <c>true</c> when running in Season 9 mode.</param>
    internal SeasonNineAncientSetsUpdatePlugIn(Func<bool> isSeasonNine)
        : base(isSeasonNine)
    {
    }

    /// <inheritdoc />
    public override string Name => PlugInResources.SeasonNineAncientSetsUpdatePlugIn_Name;

    /// <inheritdoc />
    public override string Description => PlugInResources.SeasonNineAncientSetsUpdatePlugIn_Description;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 24, 19, 5, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    public override IEnumerable<UpdateDependency> DependsOn => [typeof(SeasonNineOnlyItemsUpdatePlugIn).GUID];

    /// <inheritdoc />
    protected override ValueTask ApplySeasonNineAsync(IContext context, GameConfiguration gameConfiguration)
    {
        new AncientSets(context, gameConfiguration).AddSeasonNineSets();
        foreach (var item in gameConfiguration.Items.Where(i => i is { Group: 12, Number: 20 } or { Group: 15, Number: 25 }))
        {
            item.DropsFromMonsters = false;
        }

        return ValueTask.CompletedTask;
    }
}
