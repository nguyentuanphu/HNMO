// <copyright file="SeasonNineUnfinishedItemsUpdatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates.SeasonNine;

using System.Runtime.InteropServices;
using HNMO.DataModel.Configuration;
using HNMO.Persistence.Initialization.Properties;
using HNMO.PlugIns;

/// <summary>
/// Season 9: switches off items which aren't finished. The helm and the gloves of Bloody Dragon have no real values, so the
/// set can't be used, and the other items do nothing when a player has them.
/// The items stay in the configuration: a host can switch them on again, and an item which a player already has is kept.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.SeasonNineUnfinishedItemsUpdatePlugIn_Name), Description = nameof(PlugInResources.SeasonNineUnfinishedItemsUpdatePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("5E0B7C42-91D6-4F3A-8C27-B1A46F9D3E58")]
public class SeasonNineUnfinishedItemsUpdatePlugIn : SeasonNineUpdatePlugInBase
{
    /// <summary>
    /// The items without real values or without any function on the server.
    /// </summary>
    internal static readonly (byte Group, short Number)[] UnfinishedItems =
    [
        (7, 77), // Bloody Dragon Helm
        (8, 77), // Bloody Dragon Armor
        (9, 77), // Bloody Dragon Pants
        (10, 77), // Bloody Dragon Gloves
        (11, 77), // Bloody Dragon Boots
        (13, 162), // Fighter Amulet
        (13, 166), // Brown Panda Transformation Ring
        (13, 168), // Gold Character Card
        (14, 172), // Magic Backpack1
        (14, 173), // Magic Backpack2
        (14, 174), // Magic Backpack3
        (14, 175), // Magic Backpack4
    ];

    /// <summary>
    /// Initializes a new instance of the <see cref="SeasonNineUnfinishedItemsUpdatePlugIn"/> class.
    /// </summary>
    public SeasonNineUnfinishedItemsUpdatePlugIn()
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="SeasonNineUnfinishedItemsUpdatePlugIn"/> class with an explicit season check.
    /// </summary>
    /// <param name="isSeasonNine">Returns <c>true</c> when running in Season 9 mode.</param>
    internal SeasonNineUnfinishedItemsUpdatePlugIn(Func<bool> isSeasonNine)
        : base(isSeasonNine)
    {
    }

    /// <inheritdoc />
    public override string Name => PlugInResources.SeasonNineUnfinishedItemsUpdatePlugIn_Name;

    /// <inheritdoc />
    public override string Description => PlugInResources.SeasonNineUnfinishedItemsUpdatePlugIn_Description;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 25, 6, 30, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    protected override ValueTask ApplySeasonNineAsync(IContext context, GameConfiguration gameConfiguration)
    {
        foreach (var item in gameConfiguration.Items.Where(i => UnfinishedItems.Contains((i.Group, i.Number))))
        {
            item.IsActive = false;
        }

        return ValueTask.CompletedTask;
    }
}
