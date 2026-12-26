// <copyright file="MapGroundsUpdatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.DataModel.Configuration;
using HNMO.PlugIns;

/// <summary>
/// Gives the maps of existing Season 6.3 and Arena databases the ground of the client.
/// </summary>
[PlugIn]
[Display(Name = nameof(Properties.PlugInResources.MapGroundsUpdatePlugIn_Name), Description = nameof(Properties.PlugInResources.MapGroundsUpdatePlugIn_Description), ResourceType = typeof(Properties.PlugInResources))]
[Guid("7D1C2B9A-4E63-4F0D-9B58-2A6E1F7C3D40")]
public class MapGroundsUpdatePlugIn : UpdatePlugInBase
{
    /// <inheritdoc />
    public override string DataInitializationKey => VersionSeasonSix.DataInitialization.Id;

    /// <inheritdoc />
    public override string Name => Properties.PlugInResources.MapGroundsUpdatePlugIn_Name;

    /// <inheritdoc />
    public override string Description => Properties.PlugInResources.MapGroundsUpdatePlugIn_Description;

    /// <inheritdoc />
    public override bool IsMandatory => true;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 25, 12, 0, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    protected override ValueTask ApplyAsync(IContext context, GameConfiguration gameConfiguration)
    {
        MapGrounds.Apply(gameConfiguration);
        return ValueTask.CompletedTask;
    }
}
