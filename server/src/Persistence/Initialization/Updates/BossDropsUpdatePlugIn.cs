// <copyright file="BossDropsUpdatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.Attributes;
using HNMO.Interfaces;
using HNMO.Persistence.Initialization.Properties;
using HNMO.PlugIns;

/// <summary>
/// Gives nine bosses drops of their own, fills the empty GM Gift and adds the golden monsters 493 to 502.
/// </summary>
/// <remarks>
/// It runs on new databases, too, so both have the same data. A boss with a drop group of its own, a GM Gift with
/// content and a monster which exists are left alone: that's what the host set up.
/// Classic has no twin of this update: these bosses, the box and the golden monsters aren't part of version 0.97d and are
/// switched off there.
/// </remarks>
[PlugIn]
[Display(Name = nameof(PlugInResources.BossDropsUpdatePlugIn_Name), Description = nameof(PlugInResources.BossDropsUpdatePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("D2A96E47-3F0B-4C18-95E7-B8041C6DA3F5")]
public class BossDropsUpdatePlugIn : UpdatePlugInBase
{
    private const int GmGiftMoney = 5_000_000;

    private const float MaximumResistance = 255f;

    private static readonly GoldenMonster[] GoldenMonsters =
    [
        new(493, LocalizedString.FromResource(() => MonsterNames.GoldenDarkKnight), 60, 5000, 180, 195, 115, 300, 88, 3, 4, 7, 400, 2000, 10, 3, 5, 5, 5, 7),
        new(494, LocalizedString.FromResource(() => MonsterNames.GoldenDevil), 72, 10000, 250, 280, 190, 365, 120, 3, 1, 7, 400, 1400, 10, 0, 8, 8, 8, 8),
        new(495, LocalizedString.FromResource(() => MonsterNames.GoldenStoneGolem), 84, 25000, 375, 425, 275, 530, 190, 3, 4, 7, 400, 1400, 20, 17, 10, 10, 10, 10),
        new(496, LocalizedString.FromResource(() => MonsterNames.GoldenCrust), 92, 34500, 489, 540, 360, 620, 240, 3, 1, 5, 400, 1400, 10, 0, 13, 13, 14, 13),
        new(497, LocalizedString.FromResource(() => MonsterNames.GoldenSatyros), 108, 95000, 950, 1000, 600, 900, 350, 1, 6, 7, 400, 1500, 150, 150, 30, 30, 35, 30),
        new(498, LocalizedString.FromResource(() => MonsterNames.GoldenTwinTail), 130, 145000, 1040, 1085, 865, 1080, 440, 3, 6, 7, 500, 1500, 10, 17, 28, 28, 28, 28),
        new(499, LocalizedString.FromResource(() => MonsterNames.GoldenIronKnight), 145, 200000, 1743, 2092, 650, 1940, 840, 3, 6, 7, 500, 1500, 10, 7, 150, 30, 30, 30),
        new(500, LocalizedString.FromResource(() => MonsterNames.GoldenNapin), 112, 77000, 1441, 2017, 585, 1350, 840, 3, 3, 6, 500, 1500, 10, 0, 150, 30, 30, 30),
        new(501, LocalizedString.FromResource(() => MonsterNames.GreatGoldenDragon), 142, 95000, 1917, 2301, 660, 2000, 800, 3, 6, 7, 500, 1500, 10, 0, 150, 30, 30, 30),
        new(502, LocalizedString.FromResource(() => MonsterNames.GoldenRabbit), 40, 3000, 130, 135, 60, 200, 47, 3, 4, 7, 400, 1600, 10, 11, 3, 1, 1, 1),
    ];

    private static readonly (double Chance, SpecialItemType ItemType, (byte Group, short Number)[] Items)[] GmGiftParts =
    [
        (0.05 * 5 / 23, SpecialItemType.None, [(13, 1), (14, 13), (14, 22), (14, 16), (13, 20)]),
        (0.05 * 18 / 23, SpecialItemType.Excellent,
        [
            (3, 4), (4, 5), (5, 4), (7, 9), (8, 9), (9, 9), (10, 9), (11, 9), (7, 13), (8, 13), (9, 13), (10, 13), (11, 13),
            (7, 25), (8, 25), (9, 25), (10, 25), (11, 25),
        ]),
        (0.1, SpecialItemType.None, [(12, 15), (14, 14)]),
        (0.02, SpecialItemType.Excellent,
        [
            (5, 5), (4, 13), (2, 5), (2, 4), (3, 9), (0, 14), (2, 8), (7, 1), (8, 1), (9, 1), (10, 1), (11, 1), (7, 14), (8, 14),
            (9, 14), (10, 14), (11, 14), (7, 3), (8, 3), (9, 3), (10, 3), (11, 3), (7, 26), (8, 26), (9, 26), (10, 26), (11, 26),
        ]),
        (0.01, SpecialItemType.Excellent, [(13, 8), (13, 9), (13, 12)]),
    ];

    private readonly Func<bool> _isSeasonNine;

    /// <summary>
    /// Initializes a new instance of the <see cref="BossDropsUpdatePlugIn"/> class.
    /// </summary>
    public BossDropsUpdatePlugIn()
        : this(() => HnmoSeasonInstance.IsSeasonNine)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="BossDropsUpdatePlugIn"/> class with a season check (tests).
    /// </summary>
    /// <param name="isSeasonNine">Whether this instance is the Season 9 realm.</param>
    internal BossDropsUpdatePlugIn(Func<bool> isSeasonNine)
    {
        this._isSeasonNine = isSeasonNine;
    }

    /// <inheritdoc />
    public override string Name => PlugInResources.BossDropsUpdatePlugIn_Name;

    /// <inheritdoc />
    public override string Description => PlugInResources.BossDropsUpdatePlugIn_Description;

    /// <inheritdoc />
    public override string DataInitializationKey => VersionSeasonSix.DataInitialization.Id;

    /// <inheritdoc />
    public override bool IsMandatory => true;

    /// <inheritdoc />
    public override bool RunsOnNewDatabase => true;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 25, 1, 0, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    protected override ValueTask ApplyAsync(IContext context, GameConfiguration gameConfiguration)
    {
        foreach (var boss in BossDropsCatalog.Bosses)
        {
            AddBossDrops(context, gameConfiguration, boss, this._isSeasonNine() ? boss.ChanceSeasonNine : boss.Chance);
        }

        FillGmGift(context, gameConfiguration);
        AddGoldenMonsters(context, gameConfiguration);
        return ValueTask.CompletedTask;
    }

    private static void AddBossDrops(IContext context, GameConfiguration gameConfiguration, BossDropsCatalog.Boss boss, double chance)
    {
        if (gameConfiguration.Monsters.FirstOrDefault(m => m.Number == boss.Monster) is not { } monster
            || monster.DropItemGroups.Count > 0)
        {
            return;
        }

        monster.NumberOfMaximumItemDrops = monster.NumberOfMaximumItemDrops == 1 ? boss.Rolls : monster.NumberOfMaximumItemDrops;
        foreach (var part in boss.Parts)
        {
            var items = Find(gameConfiguration, part.Items);
            if (items.Count == 0 && part.ItemType != SpecialItemType.Ancient)
            {
                continue;
            }

            // A drop group has one item level, so a range of levels needs a group for each of them.
            var levels = part.MaximumLevel - part.MinimumLevel + 1;
            for (var level = part.MinimumLevel; level <= part.MaximumLevel; level++)
            {
                var group = context.CreateNew<DropItemGroup>();
                group.Description = boss.Description;
                group.ItemType = part.ItemType;
                group.Chance = chance * part.Share / levels;
                group.ItemLevel = part.ItemType == SpecialItemType.None ? level : null;
                items.ForEach(group.PossibleItems.Add);
                gameConfiguration.DropItemGroups.Add(group);
                monster.DropItemGroups.Add(group);
            }
        }
    }

    private static void FillGmGift(IContext context, GameConfiguration gameConfiguration)
    {
        if (gameConfiguration.Items.FirstOrDefault(i => i.Group == 14 && i.Number == 52) is not { DropItems.Count: 0 } box)
        {
            return;
        }

        foreach (var (chance, itemType, keys) in GmGiftParts)
        {
            var group = context.CreateNew<ItemDropItemGroup>();
            group.Description = LocalizedString.FromResource(() => ItemNames.GMGift);
            group.ItemType = itemType;
            group.Chance = chance;
            Find(gameConfiguration, keys).ForEach(group.PossibleItems.Add);
            box.DropItems.Add(group);
        }

        var money = context.CreateNew<ItemDropItemGroup>();
        money.Description = LocalizedString.FromResource(() => ItemDropDescriptions.GMGiftMoney);
        money.ItemType = SpecialItemType.Money;
        money.MoneyAmount = GmGiftMoney;
        money.Chance = 1;
        box.DropItems.Add(money);
    }

    /// <summary>Adds the golden monsters which are missing, and names the values which were saved without their stat.</summary>
    /// <param name="context">The context.</param>
    /// <param name="gameConfiguration">The game configuration.</param>
    internal static void AddGoldenMonsters(IContext context, GameConfiguration gameConfiguration)
    {
        foreach (var golden in GoldenMonsters)
        {
            S6EventsMonstersAndItemsUpdatePlugIn.EnsureMonster(
                context,
                gameConfiguration,
                golden.Number,
                golden.Name,
                NpcObjectKind.Monster,
                golden.MoveRange,
                golden.AttackRange,
                golden.ViewRange,
                golden.MoveDelay,
                golden.AttackDelay,
                golden.RespawnSeconds,
                attribute: 2,
                gameConfiguration.Skills.FirstOrDefault(s => golden.Skill > 0 && s.Number == golden.Skill),
                [
                    (Stats.Level, golden.Level),
                    (Stats.MaximumHealth, golden.Health),
                    (Stats.MinimumPhysBaseDmg, golden.MinimumDamage),
                    (Stats.MaximumPhysBaseDmg, golden.MaximumDamage),
                    (Stats.DefenseBase, golden.Defense),
                    (Stats.AttackRatePvm, golden.AttackRate),
                    (Stats.DefenseRatePvm, golden.DefenseRate),
                    (Stats.IceResistance, golden.Ice / MaximumResistance),
                    (Stats.PoisonResistance, golden.Poison / MaximumResistance),
                    (Stats.LightningResistance, golden.Lightning / MaximumResistance),
                    (Stats.FireResistance, golden.Fire / MaximumResistance),
                ]);
        }
    }

    private static List<ItemDefinition> Find(GameConfiguration gameConfiguration, (byte Group, short Number)[] keys)
        => keys.Select(key => gameConfiguration.Items.FirstOrDefault(i => i.Group == key.Group && i.Number == key.Number))
            .OfType<ItemDefinition>()
            .ToList();

    private sealed record GoldenMonster(
        short Number,
        LocalizedString Name,
        int Level,
        int Health,
        int MinimumDamage,
        int MaximumDamage,
        int Defense,
        int AttackRate,
        int DefenseRate,
        byte MoveRange,
        byte AttackRange,
        byte ViewRange,
        int MoveDelay,
        int AttackDelay,
        int RespawnSeconds,
        short Skill,
        int Ice,
        int Poison,
        int Lightning,
        int Fire);
}
