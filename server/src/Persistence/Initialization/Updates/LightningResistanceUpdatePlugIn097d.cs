// <copyright file="LightningResistanceUpdatePlugIn097d.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.DataModel.Configuration;
using HNMO.Persistence.Initialization.Properties;
using HNMO.PlugIns;

/// <summary>
/// Gives the monsters of Classic 0.97d their lightning resistance: it was stored as water resistance, which no lightning skill reads.
/// </summary>
/// <remarks>
/// <see cref="MonsterResistancesFromSuitesUpdatePlugIn"/> does the same for Season 6 databases, with the other values of Season 6.
/// Classic keeps its own values and only gets this correction. Its new databases need it as well, because its monsters are defined
/// with the older versions. A monster whose water resistance the host changed, or which has a lightning resistance already, is left alone.
/// </remarks>
[PlugIn]
[Display(Name = nameof(PlugInResources.LightningResistanceUpdatePlugIn097d_Name), Description = nameof(PlugInResources.LightningResistanceUpdatePlugIn097d_Description), ResourceType = typeof(PlugInResources))]
[Guid("5D0B7E94-3C1F-4A86-9E52-B7F4016C8D23")]
public class LightningResistanceUpdatePlugIn097d : UpdatePlugInBase
{
    /// <inheritdoc />
    public override string Name => PlugInResources.LightningResistanceUpdatePlugIn097d_Name;

    /// <inheritdoc />
    public override string Description => PlugInResources.LightningResistanceUpdatePlugIn097d_Description;

    /// <inheritdoc />
    public override string DataInitializationKey => Version097d.DataInitialization.Id;

    /// <inheritdoc />
    public override bool IsMandatory => true;

    /// <inheritdoc />
    public override bool RunsOnNewDatabase => true;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 24, 23, 0, 0, DateTimeKind.Utc);

    /// <summary>
    /// Gets the wrongly stored water resistances: monster number, value and the old value.
    /// </summary>
    internal static IReadOnlyList<MonsterValueChange> WaterResistances { get; } =
        MonsterResistancesFromSuitesUpdatePlugIn.ChangeList.Where(change => change.Value == MonsterValue.WaterResistance).ToList();

    /// <inheritdoc />
    protected override ValueTask ApplyAsync(IContext context, GameConfiguration gameConfiguration)
    {
        foreach (var change in WaterResistances)
        {
            if (gameConfiguration.Monsters.FirstOrDefault(m => m.Number == change.Monster) is not { } monster
                || !change.HasOldValue(monster)
                || !float.IsNaN(MonsterValueChange.Get(monster, MonsterValue.LightningResistance)))
            {
                continue;
            }

            MonsterValueChange.Set(monster, MonsterValue.LightningResistance, change.Old, context, gameConfiguration);
            MonsterValueChange.Set(monster, MonsterValue.WaterResistance, float.NaN, context, gameConfiguration);
        }

        return ValueTask.CompletedTask;
    }
}
