// <copyright file="GoldenSoldierBoxUpdatePlugInClassic.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.DataModel.Configuration;
using HNMO.Persistence.Initialization.Properties;
using HNMO.PlugIns;

/// <summary>
/// Gives the Golden Soldier, the Golden Vepar (81) and the Golden Wheel (83) of Classic the box of the other golden monster
/// of their map. A monster with drops of the host stays as it is. It's the twin of <see cref="GoldenMonstersAppearUpdatePlugIn"/> for Classic.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.GoldenSoldierBoxUpdatePlugInClassic_Name), Description = nameof(PlugInResources.GoldenSoldierBoxUpdatePlugInClassic_Description), ResourceType = typeof(PlugInResources))]
[Guid("A84D1F60-6B27-4E39-9C52-1E7F03DB8A46")]
public class GoldenSoldierBoxUpdatePlugInClassic : UpdatePlugInBase
{
    /// <inheritdoc />
    public override string Name => PlugInResources.GoldenSoldierBoxUpdatePlugInClassic_Name;

    /// <inheritdoc />
    public override string Description => PlugInResources.GoldenSoldierBoxUpdatePlugInClassic_Description;

    /// <inheritdoc />
    public override string DataInitializationKey => Version097d.DataInitialization.Id;

    /// <inheritdoc />
    public override bool IsMandatory => true;

    /// <inheritdoc />
    /// <remarks>Version 2 adds the Golden Vepar and the Golden Wheel.</remarks>
    public override int Version => 2;

    /// <inheritdoc />
    public override bool RunsOnNewDatabase => true;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 25, 3, 45, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    protected override ValueTask ApplyAsync(IContext context, GameConfiguration gameConfiguration)
    {
        foreach (var (monster, box) in GoldenMonstersAppearUpdatePlugIn.MonstersWithoutBox)
        {
            GoldenMonstersAppearUpdatePlugIn.AddBox(context, gameConfiguration, monster, box);
        }

        return ValueTask.CompletedTask;
    }
}
