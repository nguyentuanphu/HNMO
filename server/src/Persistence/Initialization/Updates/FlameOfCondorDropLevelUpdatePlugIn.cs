// <copyright file="FlameOfCondorDropLevelUpdatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.DataModel.Configuration;
using HNMO.PlugIns;

/// <summary>
/// Lets the Flame of Condor (13, 52) drop in the Barracks of Balgass: its drop level of 120 was above the level of the
/// monsters there, so it never dropped. A drop level which the host changed is kept.
/// </summary>
[PlugIn]
[Display(
    Name = nameof(Properties.PlugInResources.FlameOfCondorDropLevelUpdatePlugIn_Name),
    Description = nameof(Properties.PlugInResources.FlameOfCondorDropLevelUpdatePlugIn_Description),
    ResourceType = typeof(Properties.PlugInResources))]
[Guid("3C0B7F5E-6A0D-4C47-9E7B-6B2C6D0C6E11")]
public class FlameOfCondorDropLevelUpdatePlugIn : UpdatePlugInBase
{
    private const byte OldDropLevel = 120;

    /// <inheritdoc />
    public override string DataInitializationKey => VersionSeasonSix.DataInitialization.Id;

    /// <inheritdoc />
    public override string Name => Properties.PlugInResources.FlameOfCondorDropLevelUpdatePlugIn_Name;

    /// <inheritdoc />
    public override string Description => Properties.PlugInResources.FlameOfCondorDropLevelUpdatePlugIn_Description;

    /// <inheritdoc />
    public override bool IsMandatory => true;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 22, 1, 0, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    protected override ValueTask ApplyAsync(IContext context, GameConfiguration gameConfiguration)
    {
        if (gameConfiguration.Items.FirstOrDefault(i => i.Group == 13 && i.Number == 52) is { DropLevel: OldDropLevel } flame)
        {
            flame.DropLevel = 0;
        }

        return ValueTask.CompletedTask;
    }
}
