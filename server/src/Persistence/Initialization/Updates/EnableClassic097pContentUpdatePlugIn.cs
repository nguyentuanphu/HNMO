// <copyright file="EnableClassic097pContentUpdatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns;
using HNMO.Persistence.Initialization.Properties;
using HNMO.PlugIns;

/// <summary>
/// Switches on the content of 0.97p which belongs to Classic on existing Classic databases: Marlon, who stands in the world
/// and has the quests already, the Great Reign Crossbow, and the scrolls of Decay, Ice Storm and Nova. It does the same for
/// the content of an unknown version which the owner chose to have on: the rings and pendants, the golden monsters, Alex and
/// Thompson (see <see cref="ClassicRules"/>). New databases have it from the start.
/// </summary>
/// <remarks>
/// It runs once and changes nothing but the active state, so the values which a host edited stay,
/// and a host can switch the content off again.
/// </remarks>
[PlugIn]
[Display(Name = nameof(PlugInResources.EnableClassic097pContentUpdatePlugIn_Name), Description = nameof(PlugInResources.EnableClassic097pContentUpdatePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("0D07685F-E2B1-433F-B2D9-39E84FCE6056")]
public class EnableClassic097pContentUpdatePlugIn : UpdatePlugInBase
{
    /// <inheritdoc />
    public override string Name => PlugInResources.EnableClassic097pContentUpdatePlugIn_Name;

    /// <inheritdoc />
    public override string Description => PlugInResources.EnableClassic097pContentUpdatePlugIn_Description;

    /// <inheritdoc />
    public override string DataInitializationKey => Version097d.DataInitialization.Id;

    /// <inheritdoc />
    public override bool IsMandatory => true;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 22, 0, 0, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    protected override ValueTask ApplyAsync(IContext context, GameConfiguration gameConfiguration)
    {
        foreach (var monster in gameConfiguration.Monsters.Where(monster => ClassicRules.LaterMonstersOfClassic.Contains(monster.Number)))
        {
            monster.IsActive = true;
        }

        foreach (var item in gameConfiguration.Items.Where(item => ClassicRules.LaterItemsOfClassic.Contains((item.Group, item.Number))))
        {
            item.IsActive = true;
        }

        return ValueTask.CompletedTask;
    }
}
