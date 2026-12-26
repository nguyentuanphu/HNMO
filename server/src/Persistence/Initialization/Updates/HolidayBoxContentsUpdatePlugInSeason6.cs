// <copyright file="HolidayBoxContentsUpdatePlugInSeason6.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using HNMO.DataModel.Configuration;
using HNMO.Persistence.Initialization.Properties;
using HNMO.PlugIns;

/// <summary>
/// Seeds default holiday box contents for existing Season 6.3, Season 9, and Arena databases without overwriting host-edited boxes.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.HolidayBoxContentsUpdatePlugInSeason6_Name), Description = nameof(PlugInResources.HolidayBoxContentsUpdatePlugInSeason6_Description), ResourceType = typeof(PlugInResources))]
[Guid("A4E9C21B-7D3F-4B9E-8F11-2E6C5D4A9001")]
public class HolidayBoxContentsUpdatePlugInSeason6 : UpdatePlugInBase
{
    /// <inheritdoc />
    public override string Name => PlugInResources.HolidayBoxContentsUpdatePlugInSeason6_Name;

    /// <inheritdoc />
    public override string Description => PlugInResources.HolidayBoxContentsUpdatePlugInSeason6_Description;

    /// <inheritdoc />
    public override string DataInitializationKey => VersionSeasonSix.DataInitialization.Id;

    /// <inheritdoc />
    public override bool IsMandatory => true;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 26, 10, 0, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    protected override ValueTask ApplyAsync(IContext context, GameConfiguration gameConfiguration)
    {
        HolidayBoxContentsSeeder.Seed(context, gameConfiguration, isClassic: false, ensurePlugIn: true);
        return ValueTask.CompletedTask;
    }
}
