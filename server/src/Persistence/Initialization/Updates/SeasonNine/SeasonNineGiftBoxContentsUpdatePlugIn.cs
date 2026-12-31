// <copyright file="SeasonNineGiftBoxContentsUpdatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates.SeasonNine;

using System.Runtime.InteropServices;
using HNMO.DataModel.Configuration;
using HNMO.Persistence.Initialization.Properties;
using HNMO.PlugIns;

/// <summary>
/// Season 9: fills the gift boxes which only this season has. In a new database the Season 6 data fills the boxes before
/// these items exist, so they stayed empty there. A box which has contents is left alone.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.SeasonNineGiftBoxContentsUpdatePlugIn_Name), Description = nameof(PlugInResources.SeasonNineGiftBoxContentsUpdatePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("2417263E-57F7-419D-ACE1-BC0B52EC24B1")]
public class SeasonNineGiftBoxContentsUpdatePlugIn : SeasonNineUpdatePlugInBase
{
    /// <summary>
    /// Initializes a new instance of the <see cref="SeasonNineGiftBoxContentsUpdatePlugIn"/> class.
    /// </summary>
    public SeasonNineGiftBoxContentsUpdatePlugIn()
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="SeasonNineGiftBoxContentsUpdatePlugIn"/> class with an explicit season check.
    /// </summary>
    /// <param name="isSeasonNine">Returns <c>true</c> when running in Season 9 mode.</param>
    internal SeasonNineGiftBoxContentsUpdatePlugIn(Func<bool> isSeasonNine)
        : base(isSeasonNine)
    {
    }

    /// <inheritdoc />
    public override string Name => PlugInResources.SeasonNineGiftBoxContentsUpdatePlugIn_Name;

    /// <inheritdoc />
    public override string Description => PlugInResources.SeasonNineGiftBoxContentsUpdatePlugIn_Description;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 29, 0, 30, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    public override IEnumerable<UpdateDependency> DependsOn => [typeof(SeasonNineOnlyItemsUpdatePlugIn).GUID];

    /// <inheritdoc />
    protected override ValueTask ApplySeasonNineAsync(IContext context, GameConfiguration gameConfiguration)
    {
        HolidayBoxContentsSeeder.SeedSeasonNineBoxes(context, gameConfiguration);
        return ValueTask.CompletedTask;
    }
}
