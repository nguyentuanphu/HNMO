// <copyright file="SeasonNineKeptItemsUpdatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates.SeasonNine;

using System.Runtime.InteropServices;
using HNMO.DataModel.Configuration;
using HNMO.Persistence.Initialization.Properties;
using HNMO.PlugIns;

/// <summary>
/// Season 9: the eggs and the reward boxes which can't be traded can't be put on the ground either, where another player
/// could take them. The clients refused it already, the server didn't. An item which a host made tradable is left alone.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.SeasonNineKeptItemsUpdatePlugIn_Name), Description = nameof(PlugInResources.SeasonNineKeptItemsUpdatePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("F1207ACE-1876-43CB-B3C0-8458FD9DB218")]
public class SeasonNineKeptItemsUpdatePlugIn : SeasonNineUpdatePlugInBase
{
    /// <summary>The eggs, Reward Jars and Evomon boxes.</summary>
    internal static readonly (byte Group, short Number)[] KeptItems =
    [
        (13, 210), (13, 220), (13, 221), (13, 222), (13, 350),
        (14, 236), (14, 237), (14, 238), (14, 239), (14, 240), (14, 241),
        (14, 248), (14, 249), (14, 250), (14, 251), (14, 252), (14, 253),
    ];

    /// <summary>
    /// Initializes a new instance of the <see cref="SeasonNineKeptItemsUpdatePlugIn"/> class.
    /// </summary>
    public SeasonNineKeptItemsUpdatePlugIn()
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="SeasonNineKeptItemsUpdatePlugIn"/> class with an explicit season check.
    /// </summary>
    /// <param name="isSeasonNine">Returns <c>true</c> when running in Season 9 mode.</param>
    internal SeasonNineKeptItemsUpdatePlugIn(Func<bool> isSeasonNine)
        : base(isSeasonNine)
    {
    }

    /// <inheritdoc />
    public override string Name => PlugInResources.SeasonNineKeptItemsUpdatePlugIn_Name;

    /// <inheritdoc />
    public override string Description => PlugInResources.SeasonNineKeptItemsUpdatePlugIn_Description;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 25, 14, 15, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    protected override ValueTask ApplySeasonNineAsync(IContext context, GameConfiguration gameConfiguration)
    {
        foreach (var item in gameConfiguration.Items.Where(i => !i.IsTradable && KeptItems.Contains((i.Group, i.Number))))
        {
            item.IsDroppable = false;
        }

        return ValueTask.CompletedTask;
    }
}
