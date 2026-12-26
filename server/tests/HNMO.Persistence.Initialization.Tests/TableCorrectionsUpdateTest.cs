// <copyright file="TableCorrectionsUpdateTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.Attributes;
using HNMO.Persistence.Initialization.Updates;
using HNMO.Persistence.InMemory;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// Verifies <see cref="TableCorrectionsUpdatePlugIn"/> and the corresponding Season 6.3 initializer
/// defaults for Life Stone (278), Cursed Santa (476), and Jack O'Lantern Blessing (14-46).
/// </summary>
[TestFixture]
internal class TableCorrectionsUpdateTest
{
    /// <summary>
    /// Verifies fresh Season 6 initialization sets the corrected Life Stone, Cursed Santa,
    /// and Jack O'Lantern Blessing values.
    /// </summary>
    [Test]
    public async Task FreshSeasonSixInitializationHasCorrectedValuesAsync()
    {
        var (context, config) = await CreateSeason6ConfigurationAsync().ConfigureAwait(false);
        using var _ = context;

        var lifeStone = config.Monsters.Single(m => m.Number == 278);
        Assert.That(GetStat(lifeStone, Stats.Level), Is.EqualTo(2f));
        Assert.That(GetStat(lifeStone, Stats.MaximumHealth), Is.EqualTo(250_000f));
        Assert.That(GetStat(lifeStone, Stats.DefenseBase), Is.EqualTo(70f));
        Assert.That(GetStat(lifeStone, Stats.DefenseRatePvm), Is.EqualTo(30f));

        var santa = config.Monsters.Single(m => m.Number == 476);
        Assert.That(santa.ObjectKind, Is.EqualTo(NpcObjectKind.Monster));
        Assert.That(santa.MoveRange, Is.EqualTo(4));
        Assert.That(santa.AttackRange, Is.EqualTo(2));
        Assert.That(santa.ViewRange, Is.EqualTo(6));
        Assert.That(santa.MoveDelay, Is.EqualTo(TimeSpan.FromMilliseconds(400)));
        Assert.That(santa.AttackDelay, Is.EqualTo(TimeSpan.FromMilliseconds(2200)));
        Assert.That(santa.RespawnDelay, Is.EqualTo(TimeSpan.FromSeconds(10)));
        Assert.That(GetStat(santa, Stats.Level), Is.EqualTo(149f));
        Assert.That(GetStat(santa, Stats.MaximumHealth), Is.EqualTo(26_000f));
        Assert.That(GetStat(santa, Stats.MinimumPhysBaseDmg), Is.EqualTo(370f));
        Assert.That(GetStat(santa, Stats.MaximumPhysBaseDmg), Is.EqualTo(410f));
        Assert.That(GetStat(santa, Stats.DefenseBase), Is.EqualTo(400f));
        Assert.That(GetStat(santa, Stats.AttackRatePvm), Is.EqualTo(550f));
        Assert.That(GetStat(santa, Stats.DefenseRatePvm), Is.EqualTo(200f));
        Assert.That(GetStat(santa, Stats.IceResistance), Is.EqualTo(15f / 255f).Within(0.0001f));
        Assert.That(GetStat(santa, Stats.PoisonResistance), Is.EqualTo(15f / 255f).Within(0.0001f));
        Assert.That(GetStat(santa, Stats.LightningResistance), Is.EqualTo(20f / 255f).Within(0.0001f));
        Assert.That(GetStat(santa, Stats.FireResistance), Is.EqualTo(15f / 255f).Within(0.0001f));

        var blessing = config.Items.Single(i => i.Group == 14 && i.Number == 46);
        Assert.That(blessing.ConsumeEffect?.Duration?.ConstantValue.Value, Is.EqualTo(1800f));
    }

    /// <summary>
    /// Verifies <see cref="TableCorrectionsUpdatePlugIn"/> updates legacy values on existing
    /// databases while preserving host-customized values.
    /// </summary>
    [Test]
    public async Task UpdateCorrectsLegacyValuesAndPreservesCustomizationsAsync()
    {
        var (context, config) = await CreateSeason6ConfigurationAsync().ConfigureAwait(false);
        using var _ = context;

        // Simulate legacy Life Stone state (10,000 HP, 0 def, missing Level & DefenseRatePvm).
        var lifeStone = config.Monsters.Single(m => m.Number == 278);
        lifeStone.Attributes.Clear();
        lifeStone.AddAttributes(
            new Dictionary<HNMO.AttributeSystem.AttributeDefinition, float>
            {
                { Stats.MaximumHealth, 10_000f },
                { Stats.DefenseBase, 0f },
            },
            context,
            config);

        // Simulate legacy Cursed Santa state (PassiveNpc with no attributes).
        var santa = config.Monsters.Single(m => m.Number == 476);
        santa.ObjectKind = NpcObjectKind.PassiveNpc;
        santa.MoveRange = 0;
        santa.AttackRange = 0;
        santa.ViewRange = 0;
        santa.Attributes.Clear();

        // Simulate legacy Jack O'Lantern Blessing duration (32 minutes = 1920 seconds).
        var blessing = config.Items.Single(i => i.Group == 14 && i.Number == 46);
        blessing.ConsumeEffect!.Duration!.ConstantValue.Value = 1920f;

        var update = new TableCorrectionsUpdatePlugIn();
        await update.ApplyUpdateAsync(context, config).ConfigureAwait(false);

        Assert.That(GetStat(lifeStone, Stats.Level), Is.EqualTo(2f));
        Assert.That(GetStat(lifeStone, Stats.MaximumHealth), Is.EqualTo(250_000f));
        Assert.That(GetStat(lifeStone, Stats.DefenseBase), Is.EqualTo(70f));
        Assert.That(GetStat(lifeStone, Stats.DefenseRatePvm), Is.EqualTo(30f));

        Assert.That(santa.ObjectKind, Is.EqualTo(NpcObjectKind.Monster));
        Assert.That(GetStat(santa, Stats.Level), Is.EqualTo(149f));
        Assert.That(GetStat(santa, Stats.MaximumHealth), Is.EqualTo(26_000f));
        Assert.That(blessing.ConsumeEffect.Duration.ConstantValue.Value, Is.EqualTo(1800f));

        // Host-customized values must not be overwritten if the update runs again.
        lifeStone.Attributes.First(a => a.AttributeDefinition?.Id == Stats.MaximumHealth.Id).Value = 300_000f;
        blessing.ConsumeEffect.Duration.ConstantValue.Value = 2700f;
        await update.ApplyUpdateAsync(context, config).ConfigureAwait(false);

        Assert.That(GetStat(lifeStone, Stats.MaximumHealth), Is.EqualTo(300_000f));
        Assert.That(blessing.ConsumeEffect.Duration.ConstantValue.Value, Is.EqualTo(2700f));
    }

    private static float GetStat(MonsterDefinition monster, HNMO.AttributeSystem.AttributeDefinition stat)
    {
        return monster.Attributes.Single(a => a.AttributeDefinition?.Id == stat.Id).Value;
    }

    private static async Task<(IContext Context, GameConfiguration Configuration)> CreateSeason6ConfigurationAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        var dataInitialization = new VersionSeasonSix.DataInitialization(provider, NullLoggerFactory.Instance);
        await dataInitialization.CreateInitialDataAsync(1, true).ConfigureAwait(false);
        var context = provider.CreateNewContext();
        var configurations = await context.GetAsync<GameConfiguration>().ConfigureAwait(false);
        return (context, configurations.First());
    }
}
