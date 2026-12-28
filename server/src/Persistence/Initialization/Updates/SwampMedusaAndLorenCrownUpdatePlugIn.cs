// <copyright file="SwampMedusaAndLorenCrownUpdatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.Interfaces;
using HNMO.Persistence.Initialization.Properties;
using HNMO.Persistence.Initialization.Skills;
using HNMO.Persistence.Initialization.VersionSeasonSix.Maps;
using HNMO.PlugIns;

/// <summary>
/// Adds missing Medusa (561) monster definition and Swamp of Calmness spawn to pre-1.0.8 databases,
/// and removes the duplicate Crown (216) NPC spawn at (176, 212) in Valley of Loren.
/// </summary>
[PlugIn]
[Display(Name = PlugInName, Description = PlugInDescription)]
[Guid("B8E34D12-6C79-4E3A-9D5B-2F4A8C1E7019")]
public class SwampMedusaAndLorenCrownUpdatePlugIn : UpdatePlugInBase
{
    /// <summary>The plug-in name.</summary>
    internal const string PlugInName = "Swamp of Calmness Medusa & Valley of Loren Crown fixes";

    /// <summary>The plug-in description.</summary>
    internal const string PlugInDescription = "Ensures Medusa (561) and its Swamp of Calmness spawn at (141, 45) exist on older databases, and removes the duplicate Crown (216) spawn at (176, 212) in Valley of Loren.";

    private const short MedusaNumber = 561;
    private const short CrownNumber = 216;

    /// <inheritdoc />
    public override string Name => PlugInName;

    /// <inheritdoc />
    public override string Description => PlugInDescription;

    /// <inheritdoc />
    public override string DataInitializationKey => VersionSeasonSix.DataInitialization.Id;

    /// <inheritdoc />
    public override bool IsMandatory => true;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 27, 20, 20, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    protected override async ValueTask ApplyAsync(IContext context, GameConfiguration gameConfiguration)
    {
        EnsureMedusa(context, gameConfiguration);
        await DeduplicateValleyOfLorenCrownAsync(context, gameConfiguration).ConfigureAwait(false);
    }

    private static void EnsureMedusa(IContext context, GameConfiguration gameConfiguration)
    {
        if (gameConfiguration.Maps.FirstOrDefault(m => m.Number == SwampOfCalmness.Number) is not { } swamp)
        {
            return;
        }

        var medusa = gameConfiguration.Monsters.FirstOrDefault(m => m.Number == MedusaNumber);
        if (medusa is null)
        {
            medusa = context.CreateNew<MonsterDefinition>();
            gameConfiguration.Monsters.Add(medusa);
            medusa.Number = MedusaNumber;
            medusa.Designation = LocalizedString.FromResource(() => MonsterNames.Medusa);
            medusa.MoveRange = 4;
            medusa.AttackRange = 4;
            medusa.ViewRange = 9;
            medusa.MoveDelay = new TimeSpan(600 * TimeSpan.TicksPerMillisecond);
            medusa.AttackDelay = new TimeSpan(1600 * TimeSpan.TicksPerMillisecond);
            medusa.RespawnDelay = new TimeSpan(14400 * TimeSpan.TicksPerSecond);
            medusa.Attribute = 2;
            medusa.NumberOfMaximumItemDrops = 3;
            medusa.AttackSkill = gameConfiguration.Skills.FirstOrDefault(s => s.Number == (short)SkillNumber.MonsterSkill);
            var attributes = new Dictionary<AttributeDefinition, float>
            {
                { Stats.Level, 175 },
                { Stats.MaximumHealth, 3500000 },
                { Stats.MinimumPhysBaseDmg, 1850 },
                { Stats.MaximumPhysBaseDmg, 2400 },
                { Stats.DefenseBase, 950 },
                { Stats.AttackRatePvm, 1900 },
                { Stats.DefenseRatePvm, 1100 },
                { Stats.PoisonResistance, 254f / 255 },
                { Stats.IceResistance, 254f / 255 },
                { Stats.LightningResistance, 150f / 255 },
                { Stats.FireResistance, 150f / 255 },
            };

            medusa.AddAttributes(attributes, context, gameConfiguration);
            medusa.SetGuid(medusa.Number);
        }

        if (!swamp.MonsterSpawns.Any(s => s.MonsterDefinition?.Number == MedusaNumber))
        {
            var spawn = context.CreateNew<MonsterSpawnArea>();
            swamp.MonsterSpawns.Add(spawn);
            spawn.GameMap = swamp;
            spawn.MonsterDefinition = medusa;
            spawn.Quantity = 1;
            spawn.SpawnTrigger = SpawnTrigger.Automatic;
            spawn.X1 = 141;
            spawn.X2 = 141;
            spawn.Y1 = 45;
            spawn.Y2 = 45;
            spawn.SetGuid(swamp.Number, 500);
        }
    }

    private static async ValueTask DeduplicateValleyOfLorenCrownAsync(IContext context, GameConfiguration gameConfiguration)
    {
        if (gameConfiguration.Maps.FirstOrDefault(m => m.Number == ValleyOfLoren.Number) is not { } loren)
        {
            return;
        }

        var duplicates = loren.MonsterSpawns
            .Where(s => s.MonsterDefinition?.Number == CrownNumber
                && s.X1 == 176
                && s.Y1 == 212
                && s.X2 == 176
                && s.Y2 == 212
                && s.Quantity == 1
                && s.Direction == Direction.SouthWest
                && s.SpawnTrigger == SpawnTrigger.Automatic
                && s.WaveNumber == 0
                && s.MaximumHealthOverride is null)
            .Skip(1)
            .ToList();

        foreach (var duplicate in duplicates)
        {
            loren.MonsterSpawns.Remove(duplicate);
            await context.DeleteAsync(duplicate).ConfigureAwait(false);
        }
    }
}
