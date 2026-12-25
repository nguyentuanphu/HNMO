// <copyright file="MapGroundsUpdatePlugIn097d.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.DataModel.Configuration;
using HNMO.PlugIns;

/// <summary>
/// Gives the maps of existing Classic databases the ground of the client.
/// </summary>
[PlugIn]
[Display(Name = nameof(Properties.PlugInResources.MapGroundsUpdatePlugIn_Name), Description = nameof(Properties.PlugInResources.MapGroundsUpdatePlugIn_Description), ResourceType = typeof(Properties.PlugInResources))]
[Guid("C94F0E37-58AB-4D12-8E71-6B3D9A2F5C18")]
public class MapGroundsUpdatePlugIn097d : UpdatePlugInBase
{
    /// <inheritdoc />
    public override string DataInitializationKey => Version097d.DataInitialization.Id;

    /// <inheritdoc />
    public override string Name => Properties.PlugInResources.MapGroundsUpdatePlugIn_Name;

    /// <inheritdoc />
    public override string Description => Properties.PlugInResources.MapGroundsUpdatePlugIn_Description;

    /// <inheritdoc />
    public override bool IsMandatory => true;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 25, 12, 1, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    protected override ValueTask ApplyAsync(IContext context, GameConfiguration gameConfiguration)
    {
        MapGrounds.Apply(gameConfiguration);
        return ValueTask.CompletedTask;
    }
}
