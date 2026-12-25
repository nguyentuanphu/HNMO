// <copyright file="RespawnUpdatePlugIn097d.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.DataModel.Configuration;
using HNMO.Persistence.Initialization.Properties;
using HNMO.PlugIns;

/// <summary>
/// Classic 0.97d: Gorgon and Dark Phoenix come back after 150 seconds, not after 10 and 15.
/// </summary>
/// <remarks>
/// <see cref="MonsterRespawnFromSuitesUpdatePlugIn"/> does the same for Season 6 databases. Its new databases need it as well,
/// because the monsters are defined with the older versions. A time which the host changed is left alone.
/// </remarks>
[PlugIn]
[Display(Name = nameof(PlugInResources.RespawnUpdatePlugIn097d_Name), Description = nameof(PlugInResources.RespawnUpdatePlugIn097d_Description), ResourceType = typeof(PlugInResources))]
[Guid("7C2E9A05-4D61-4B3F-8F18-A6D30B95E274")]
public class RespawnUpdatePlugIn097d : UpdatePlugInBase
{
    private const short GorgonNumber = 18;

    private const short DarkPhoenixNumber = 77;

    /// <inheritdoc />
    public override string Name => PlugInResources.RespawnUpdatePlugIn097d_Name;

    /// <inheritdoc />
    public override string Description => PlugInResources.RespawnUpdatePlugIn097d_Description;

    /// <inheritdoc />
    public override string DataInitializationKey => Version097d.DataInitialization.Id;

    /// <inheritdoc />
    public override bool IsMandatory => true;

    /// <inheritdoc />
    public override bool RunsOnNewDatabase => true;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 24, 23, 30, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    protected override ValueTask ApplyAsync(IContext context, GameConfiguration gameConfiguration)
    {
        foreach (var change in MonsterRespawnFromSuitesUpdatePlugIn.ChangeList.Where(c => c.Monster is GorgonNumber or DarkPhoenixNumber))
        {
            if (gameConfiguration.Monsters.FirstOrDefault(m => m.Number == change.Monster) is { } monster
                && change.HasOldValue(monster))
            {
                MonsterValueChange.Set(monster, change.Value, change.New, context, gameConfiguration);
            }
        }

        return ValueTask.CompletedTask;
    }
}
