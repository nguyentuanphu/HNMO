// <copyright file="GoldenMonstersUpdatePlugIn097d.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.DataModel.Configuration;
using HNMO.Persistence.Initialization.Properties;
using HNMO.PlugIns;

/// <summary>
/// Switches the golden monsters (<see cref="Version097d.DataInitialization.GoldenMonsters"/>) on for databases of Classic 0.97d, so that they appear in the golden invasion.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.GoldenMonstersUpdatePlugIn097d_Name), Description = nameof(PlugInResources.GoldenMonstersUpdatePlugIn097d_Description), ResourceType = typeof(PlugInResources))]
[Guid("E8B4D1F7-05A9-4C36-AD72-61C3F09E8B54")]
public class GoldenMonstersUpdatePlugIn097d : UpdatePlugInBase
{
    /// <inheritdoc />
    public override string Name => PlugInResources.GoldenMonstersUpdatePlugIn097d_Name;

    /// <inheritdoc />
    public override string Description => PlugInResources.GoldenMonstersUpdatePlugIn097d_Description;

    /// <inheritdoc />
    public override string DataInitializationKey => Version097d.DataInitialization.Id;

    /// <inheritdoc />
    public override bool IsMandatory => true;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 24, 23, 0, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    protected override ValueTask ApplyAsync(IContext context, GameConfiguration gameConfiguration)
    {
        foreach (var monster in gameConfiguration.Monsters.Where(m => Version097d.DataInitialization.GoldenMonsters.Contains(m.Number)))
        {
            monster.IsActive = true;
        }

        return ValueTask.CompletedTask;
    }
}
