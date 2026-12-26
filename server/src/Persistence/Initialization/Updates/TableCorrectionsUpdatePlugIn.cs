// <copyright file="TableCorrectionsUpdatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.Attributes;
using HNMO.PlugIns;

/// <summary>
/// Updates Castle Siege Life Stone (278) survivability attributes, Cursed Santa (476) monster
/// definition and combat stats, and Jack O'Lantern Blessing (14-46) duration on existing
/// Season 6.3 / Season 9 / Arena databases while preserving host-customized values.
/// </summary>
[PlugIn]
[Display(Name = PlugInName, Description = PlugInDescription)]
[Guid("A4E92C1B-7F3D-4B8E-9A51-2C6D8E0F4B19")]
public class TableCorrectionsUpdatePlugIn : UpdatePlugInBase
{
    /// <summary>The plug-in name.</summary>
    internal const string PlugInName = "Table corrections: Life Stone, Cursed Santa, Jack O'Lantern Blessing";

    /// <summary>The plug-in description.</summary>
    internal const string PlugInDescription = "Sets Life Stone (278) to level 2 with 250,000 HP, 70 defense, and 30 defense rate; converts Cursed Santa (476) to a fighting monster; and sets Jack O'Lantern Blessing (14-46) duration to 30 minutes.";

    private const short LifeStoneNumber = 278;
    private const short CursedSantaNumber = 476;
    private const byte PotionGroup = 14;
    private const short JackOLanternBlessingNumber = 46;

    /// <inheritdoc />
    public override string Name => PlugInName;

    /// <inheritdoc />
    public override string Description => PlugInDescription;

    /// <inheritdoc />
    public override string DataInitializationKey => VersionSeasonSix.DataInitialization.Id;

    /// <inheritdoc />
    public override bool IsMandatory => true;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 25, 7, 40, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    protected override ValueTask ApplyAsync(IContext context, GameConfiguration gameConfiguration)
    {
        ApplyLifeStone(context, gameConfiguration);
        ApplyCursedSanta(context, gameConfiguration);
        ApplyJackOLanternBlessing(gameConfiguration);

        return ValueTask.CompletedTask;
    }

    private static void ApplyLifeStone(IContext context, GameConfiguration gameConfiguration)
    {
        if (gameConfiguration.Monsters.FirstOrDefault(m => m.Number == LifeStoneNumber) is not { } lifeStone)
        {
            return;
        }

        SetOrAddIfDefault(context, gameConfiguration, lifeStone, Stats.Level, 0f, 2f);
        SetOrAddIfDefault(context, gameConfiguration, lifeStone, Stats.MaximumHealth, 10_000f, 250_000f);
        SetOrAddIfDefault(context, gameConfiguration, lifeStone, Stats.DefenseBase, 0f, 70f);
        SetOrAddIfDefault(context, gameConfiguration, lifeStone, Stats.DefenseRatePvm, 0f, 30f);
    }

    private static void SetOrAddIfDefault(
        IContext context,
        GameConfiguration gameConfiguration,
        MonsterDefinition monster,
        AttributeDefinition attributeDefinition,
        float oldDefaultValue,
        float newValue)
    {
        var existing = monster.Attributes.FirstOrDefault(a => a.AttributeDefinition?.Id == attributeDefinition.Id);
        if (existing is not null)
        {
            if (Math.Abs(existing.Value - oldDefaultValue) < 0.01f)
            {
                existing.Value = newValue;
            }

            return;
        }

        monster.AddAttributes(
            new Dictionary<AttributeDefinition, float> { { attributeDefinition, newValue } },
            context,
            gameConfiguration);
    }

    private static void ApplyCursedSanta(IContext context, GameConfiguration gameConfiguration)
    {
        if (gameConfiguration.Monsters.FirstOrDefault(m => m.Number == CursedSantaNumber) is not { } santa)
        {
            return;
        }

        if (santa.ObjectKind != NpcObjectKind.PassiveNpc || santa.Attributes.Count > 0)
        {
            return;
        }

        santa.ObjectKind = NpcObjectKind.Monster;
        santa.MoveRange = 4;
        santa.AttackRange = 2;
        santa.ViewRange = 6;
        santa.MoveDelay = TimeSpan.FromMilliseconds(400);
        santa.AttackDelay = TimeSpan.FromMilliseconds(2200);
        santa.RespawnDelay = TimeSpan.FromSeconds(10);
        santa.Attribute = 2;
        santa.NumberOfMaximumItemDrops = 2;

        var attributes = new Dictionary<AttributeDefinition, float>
        {
            { Stats.Level, 149f },
            { Stats.MaximumHealth, 26_000f },
            { Stats.MinimumPhysBaseDmg, 370f },
            { Stats.MaximumPhysBaseDmg, 410f },
            { Stats.DefenseBase, 400f },
            { Stats.AttackRatePvm, 550f },
            { Stats.DefenseRatePvm, 200f },
            { Stats.IceResistance, 15f / 255f },
            { Stats.PoisonResistance, 15f / 255f },
            { Stats.LightningResistance, 20f / 255f },
            { Stats.FireResistance, 15f / 255f },
        };
        santa.AddAttributes(attributes, context, gameConfiguration);
    }

    private static void ApplyJackOLanternBlessing(GameConfiguration gameConfiguration)
    {
        var item = gameConfiguration.Items.FirstOrDefault(i => i.Group == PotionGroup && i.Number == JackOLanternBlessingNumber);
        if (item?.ConsumeEffect?.Duration?.ConstantValue is { } duration
            && Math.Abs(duration.Value - 1920f) < 0.01f)
        {
            duration.Value = 1800f;
        }
    }
}
