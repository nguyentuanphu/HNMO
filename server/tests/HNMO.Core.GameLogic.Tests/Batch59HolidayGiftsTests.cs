// <copyright file="Batch59HolidayGiftsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns.HolidayGifts;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.NPC;
using HNMO.GameLogic.Tests.Players;
using Model = HNMO.Persistence.BasicModel;

/// <summary>
/// Regression tests for Batch #59 Piece 5 (Holiday Gifts):
/// 18-entry catalog (5 Classic / 5 General / 8 S9), defaults off, clamping 0..100, host-TZ inclusive date windows,
/// unparseable dates disabling rules with EN/VI reasons, first-match-stops-evaluation, party/solo ownership,
/// bot/non-monster skips, all 4 seasons, and fireworks broadcast trigger.
/// </summary>
[TestFixture]
internal sealed class Batch59HolidayGiftsTests
{
    /// <summary>Verifies the fixed catalog has exactly 18 entries: 5 Classic, 5 General, and 8 Season 9.</summary>
    [Test]
    public void CatalogHasExactSeasonCounts()
    {
        Assert.Multiple(() =>
        {
            Assert.That(HolidayGiftCatalog.Entries, Has.Count.EqualTo(18));
            Assert.That(HolidayGiftCatalog.Entries.Count(e => e.Tier == HolidayGiftTier.Classic), Is.EqualTo(5));
            Assert.That(HolidayGiftCatalog.Entries.Count(e => e.Tier == HolidayGiftTier.General), Is.EqualTo(5));
            Assert.That(HolidayGiftCatalog.Entries.Count(e => e.Tier == HolidayGiftTier.SeasonNine), Is.EqualTo(8));
            Assert.That(HolidayGiftCatalog.Entries.Select(e => e.Key).Distinct(StringComparer.OrdinalIgnoreCase).Count(), Is.EqualTo(18));
            Assert.That(HolidayGiftCatalog.GetForRealm(RealmKind.Classic), Has.Count.EqualTo(5));
            Assert.That(HolidayGiftCatalog.GetForRealm(RealmKind.SeasonSix), Has.Count.EqualTo(18));
            Assert.That(HolidayGiftCatalog.GetForRealm(RealmKind.SeasonNine), Has.Count.EqualTo(18));
            Assert.That(HolidayGiftCatalog.GetForRealm(RealmKind.Arena), Has.Count.EqualTo(18));
        });
    }

    /// <summary>Default config is OFF with all 18 rules disabled and 1% default drop chance; chances clamp to 0..100.</summary>
    [Test]
    public void DefaultConfigDisabledAndChanceClamped()
    {
        var plugIn = new HolidayGiftsPlugIn();
        var cfg = (HolidayGiftsConfiguration)plugIn.CreateDefaultConfig();

        Assert.Multiple(() =>
        {
            Assert.That(cfg.Enabled, Is.False);
            Assert.That(cfg.TimeZone, Is.Empty);
            Assert.That(HolidayGiftsPlugIn.ResolveTimeZone(cfg.TimeZone), Is.EqualTo(TimeZoneInfo.Local));
            Assert.That(cfg.Rules, Has.Count.EqualTo(18));
            Assert.That(cfg.Rules.All(r => !r.Enabled), Is.True);
            Assert.That(cfg.Rules.All(r => Math.Abs(r.DropChancePercent - 1.0) < 0.0001), Is.True);
            Assert.That(cfg.HasInvalidRules, Is.False);
        });

        var rule = new HolidayGiftDropRule { DropChancePercent = -25 };
        Assert.That(rule.GetClampedDropChancePercent(), Is.EqualTo(0.0));
        rule.DropChancePercent = 250;
        Assert.That(rule.GetClampedDropChancePercent(), Is.EqualTo(100.0));
        rule.DropChancePercent = double.NaN;
        Assert.That(rule.GetClampedDropChancePercent(), Is.EqualTo(0.0));
    }

    /// <summary>Unparseable or inverted dates force the rule OFF and expose EN/VI validation reasons on settings.</summary>
    /// <param name="startDate">The start date string.</param>
    /// <param name="endDate">The end date string.</param>
    [TestCase("not-a-date", null)]
    [TestCase(null, "2027-13-45")]
    [TestCase("2027-01-10", "2027-01-05")]
    public void InvalidDatesDisableRuleAndExposeEnViReason(string? startDate, string? endDate)
    {
        var rule = new HolidayGiftDropRule
        {
            GiftKey = "star_of_sacred_birth",
            Enabled = true,
            DropChancePercent = 100,
            StartDate = startDate,
            EndDate = endDate,
        };
        var cfg = new HolidayGiftsConfiguration { Enabled = true, Rules = [rule] };
        var status = cfg.GetRuleStatuses().Single();

        Assert.Multiple(() =>
        {
            Assert.That(cfg.HasInvalidRules, Is.True);
            Assert.That(status.ConfiguredEnabled, Is.True);
            Assert.That(status.EffectiveEnabled, Is.False);
            Assert.That(status.ReasonEn, Is.Not.Empty);
            Assert.That(status.ReasonVi, Is.Not.Empty);
            Assert.That(rule.IsActiveOn(new DateOnly(2027, 1, 7)), Is.False);
            Assert.That(cfg.ValidationSummaryEn, Is.Not.Empty);
            Assert.That(cfg.ValidationSummaryVi, Is.Not.Empty);
        });
    }

    /// <summary>Default, empty, whitespace, or invalid time zone values resolve to the host's local time zone, while explicit IDs are honored.</summary>
    [Test]
    public void DefaultTimeZoneResolvesToHostLocalTimeZone()
    {
        var cfg = new HolidayGiftsConfiguration();
        Assert.Multiple(() =>
        {
            Assert.That(cfg.TimeZone, Is.Empty);
            Assert.That(HolidayGiftsPlugIn.ResolveTimeZone(cfg.TimeZone), Is.EqualTo(TimeZoneInfo.Local));
            Assert.That(HolidayGiftsPlugIn.ResolveTimeZone(null), Is.EqualTo(TimeZoneInfo.Local));
            Assert.That(HolidayGiftsPlugIn.ResolveTimeZone("   "), Is.EqualTo(TimeZoneInfo.Local));
            Assert.That(HolidayGiftsPlugIn.ResolveTimeZone("Not/A_Real_TimeZone"), Is.EqualTo(TimeZoneInfo.Local));
            Assert.That(HolidayGiftsPlugIn.ResolveTimeZone("Australia/Sydney"), Is.EqualTo(TimeZoneInfo.FindSystemTimeZoneById("Australia/Sydney")));
        });
    }

    /// <summary>A null killer skips quietly with zero drops and no exception.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task NullKillerSkipsQuietlyAsync()
    {
        var world = new PlayerWorld { Realm = RealmKind.SeasonSix };
        var entry = AddGiftItemDefinition(world, HolidayGiftCatalog.Entries[0]);
        var monster = CreateRegularMonster(world);
        var plugIn = new HolidayGiftsPlugIn
        {
            Configuration = new HolidayGiftsConfiguration
            {
                Enabled = true,
                Rules =
                [
                    new()
                    {
                        GiftKey = entry.Key,
                        Enabled = true,
                        DropChancePercent = 100,
                    },
                ],
            },
        };

        await plugIn.AttackableGotKilledAsync(monster, null!).ConfigureAwait(false);
        Assert.That(world.FirstMap.GetObjects().OfType<DroppedItem>(), Is.Empty);
    }

    /// <summary>Inclusive date window is evaluated in the host's configured time zone (Australia/Sydney DST +11).</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task HostTimeZoneInclusiveDateBoundariesAsync()
    {
        var world = new PlayerWorld { Realm = RealmKind.SeasonSix };
        var origin = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        world.Clock.Shift = new DateTime(2026, 12, 31, 13, 0, 0, DateTimeKind.Utc) - origin; // 2027-01-01 00:00:00 +11:00 in Sydney!
        var itemDef = AddGiftItemDefinition(world, HolidayGiftCatalog.Entries[0]);
        var (player, _) = await world.EnterAsync().ConfigureAwait(false);
        await using var _ = player.ConfigureAwait(false);
        var monster = CreateRegularMonster(world);

        var plugIn = new HolidayGiftsPlugIn
        {
            Configuration = new HolidayGiftsConfiguration
            {
                Enabled = true,
                TimeZone = "Australia/Sydney",
                Rules =
                [
                    new()
                    {
                        GiftKey = itemDef.Key,
                        Enabled = true,
                        DropChancePercent = 100,
                        StartDate = "2027-01-01",
                        EndDate = "2027-01-01",
                    },
                ],
            },
        };

        await plugIn.AttackableGotKilledAsync(monster, player).ConfigureAwait(false);
        Assert.That(world.FirstMap.GetObjects().OfType<DroppedItem>().Count(), Is.EqualTo(1));

        // 1 second before Sydney midnight (2026-12-31 23:59:59 +11:00) must NOT drop.
        world.Clock.Shift = new DateTime(2026, 12, 31, 12, 59, 59, DateTimeKind.Utc) - origin;
        await plugIn.AttackableGotKilledAsync(monster, player).ConfigureAwait(false);
        Assert.That(world.FirstMap.GetObjects().OfType<DroppedItem>().Count(), Is.EqualTo(1));

        // 1 second after Sydney end-of-day (2027-01-02 00:00:00 +11:00) must NOT drop.
        world.Clock.Shift = new DateTime(2027, 1, 1, 13, 0, 0, DateTimeKind.Utc) - origin;
        await plugIn.AttackableGotKilledAsync(monster, player).ConfigureAwait(false);
        Assert.That(world.FirstMap.GetObjects().OfType<DroppedItem>().Count(), Is.EqualTo(1));
    }

    /// <summary>Evaluates enabled rules in order, drops at most one gift per kill, and respects Classic exclusion and all 4 seasons.</summary>
    /// <param name="realm">The realm kind under test.</param>
    /// <param name="expectDrop">Whether the general gift should drop.</param>
    /// <returns>The task.</returns>
    [TestCase(RealmKind.Classic, false)]
    [TestCase(RealmKind.SeasonSix, true)]
    [TestCase(RealmKind.SeasonNine, true)]
    [TestCase(RealmKind.Arena, true)]
    public async Task FirstMatchStopsAndClassicExcludesNonClassicEntriesAsync(RealmKind realm, bool expectDrop)
    {
        var world = new PlayerWorld { Realm = realm };
        var generalEntry = HolidayGiftCatalog.Entries.First(e => e.Tier == HolidayGiftTier.General);
        var classicEntry = HolidayGiftCatalog.Entries.First(e => e.Tier == HolidayGiftTier.Classic);
        AddGiftItemDefinition(world, generalEntry);
        AddGiftItemDefinition(world, classicEntry);

        var (player, _) = await world.EnterAsync().ConfigureAwait(false);
        await using var _ = player.ConfigureAwait(false);
        var monster = CreateRegularMonster(world);

        var plugIn = new HolidayGiftsPlugIn
        {
            Configuration = new HolidayGiftsConfiguration
            {
                Enabled = true,
                Rules =
                [
                    new() { GiftKey = generalEntry.Key, Enabled = true, DropChancePercent = 100 },
                    new() { GiftKey = classicEntry.Key, Enabled = true, DropChancePercent = 100 },
                ],
            },
        };

        await plugIn.AttackableGotKilledAsync(monster, player).ConfigureAwait(false);
        var drops = world.FirstMap.GetObjects().OfType<DroppedItem>().ToList();

        Assert.That(drops, Has.Count.EqualTo(1));
        var expectedEntry = expectDrop ? generalEntry : classicEntry;
        Assert.Multiple(() =>
        {
            Assert.That(drops[0].Item.Definition!.Group, Is.EqualTo(expectedEntry.Group));
            Assert.That(drops[0].Item.Definition!.Number, Is.EqualTo(expectedEntry.Number));
            Assert.That(drops[0].Item.Level, Is.EqualTo(expectedEntry.ItemLevel));
        });
    }

    /// <summary>Party drops belong to the killer's party; solo drops belong to the killer alone; bots, non-monsters, inactive/unconfigured items, and invalid dates skip quietly.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OwnershipAndQuietSkipsAsync()
    {
        var world = new PlayerWorld { Realm = RealmKind.SeasonNine };
        var s9Entry = HolidayGiftCatalog.Entries.First(e => e.Tier == HolidayGiftTier.SeasonNine);
        var inactiveEntry = HolidayGiftCatalog.Entries.First(e => e.Key == "s9_christmas_star");
        var noDropsEntry = HolidayGiftCatalog.Entries.First(e => e.Key == "s9_gm_gift_box");
        AddGiftItemDefinition(world, s9Entry, isActive: true, withDropGroup: true);
        AddGiftItemDefinition(world, inactiveEntry, isActive: false, withDropGroup: true);
        AddGiftItemDefinition(world, noDropsEntry, isActive: true, withDropGroup: false);

        var (killer, _) = await world.EnterAsync().ConfigureAwait(false);
        var (mate, _) = await world.EnterAsync().ConfigureAwait(false);
        var botChar = world.Character();
        var (bot, _) = await world.EnterAsync(botChar).ConfigureAwait(false);
        bot.Account!.IsBot = true;
        await using var _ = killer.ConfigureAwait(false);
        await using var __ = mate.ConfigureAwait(false);
        await using var ___ = bot.ConfigureAwait(false);

        var monster = CreateRegularMonster(world);
        var plugIn = new HolidayGiftsPlugIn
        {
            Configuration = new HolidayGiftsConfiguration
            {
                Enabled = true,
                Rules =
                [
                    new() { GiftKey = "unknown_key", Enabled = true, DropChancePercent = 100 },
                    new() { GiftKey = inactiveEntry.Key, Enabled = true, DropChancePercent = 100 },
                    new() { GiftKey = noDropsEntry.Key, Enabled = true, DropChancePercent = 100 },
                    new() { GiftKey = s9Entry.Key, Enabled = true, DropChancePercent = 100, StartDate = "bad-date" },
                    new() { GiftKey = s9Entry.Key, Enabled = true, DropChancePercent = 100, AllowedMapNumbers = [99] },
                    new() { GiftKey = s9Entry.Key, Enabled = true, DropChancePercent = 0 },
                    new() { GiftKey = s9Entry.Key, Enabled = true, DropChancePercent = 100 },
                ],
            },
        };

        // Bot kill and non-monster kill must skip quietly.
        await plugIn.AttackableGotKilledAsync(monster, bot).ConfigureAwait(false);
        await plugIn.AttackableGotKilledAsync(mate, killer).ConfigureAwait(false);
        Assert.That(world.FirstMap.GetObjects().OfType<DroppedItem>(), Is.Empty);

        // Solo kill -> owned by killer alone.
        await plugIn.AttackableGotKilledAsync(monster, killer).ConfigureAwait(false);
        var soloDrop = world.FirstMap.GetObjects().OfType<DroppedItem>().Single();
        Assert.That(soloDrop.Owners, Is.EquivalentTo(new[] { killer }));

        // Party kill -> owned by party members.
        world.PartyManager.CreateParty(killer, mate);
        await plugIn.AttackableGotKilledAsync(monster, killer).ConfigureAwait(false);
        var partyDrop = world.FirstMap.GetObjects().OfType<DroppedItem>().Last();
        Assert.That(partyDrop.Owners, Is.EquivalentTo(new[] { killer, mate }));
    }

    /// <summary>Fireworks trigger notifies only online real players (skipping bots) and returns the exact notified count.</summary>
    /// <param name="seasonal">True for Christmas fireworks; false for normal fireworks.</param>
    /// <returns>The task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task FireworksTriggerNotifiesRealPlayersOnlyAsync(bool seasonal)
    {
        var world = new PlayerWorld();
        var (p1, v1) = await world.EnterAsync().ConfigureAwait(false);
        var (p2, v2) = await world.EnterAsync().ConfigureAwait(false);
        var (bot, vBot) = await world.EnterAsync().ConfigureAwait(false);
        bot.Account!.IsBot = true;
        world.Players.AddRange([p1, p2, bot]);
        await using var _ = p1.ConfigureAwait(false);
        await using var __ = p2.ConfigureAwait(false);
        await using var ___ = bot.ConfigureAwait(false);

        v1.TakeLog();
        v2.TakeLog();
        vBot.TakeLog();

        var notified = await HolidayGiftsPlugIn.TriggerFireworksAsync(world, seasonal).ConfigureAwait(false);
        var expectedEffect = seasonal ? ItemDropEffect.ChristmasFireworks : ItemDropEffect.Fireworks;

        Assert.Multiple(() =>
        {
            Assert.That(notified, Is.EqualTo(2));
            Assert.That(v1.TakeLog(), Has.One.Contains(expectedEffect.ToString()));
            Assert.That(v2.TakeLog(), Has.One.Contains(expectedEffect.ToString()));
            Assert.That(vBot.TakeLog(), Is.Empty);
        });
    }

    private static HolidayGiftCatalogEntry AddGiftItemDefinition(PlayerWorld world, HolidayGiftCatalogEntry entry, bool isActive = true, bool withDropGroup = true)
    {
        var def = new Model.ItemDefinition
        {
            Id = Guid.NewGuid(),
            Group = entry.Group,
            Number = entry.Number,
            Durability = 1,
            Width = 1,
            Height = 1,
            IsActive = isActive,
            Name = entry.NameEn,
        };
        if (withDropGroup)
        {
            def.DropItems.Add(new Model.ItemDropItemGroup
            {
                Id = Guid.NewGuid(),
                SourceItemLevel = entry.ItemLevel,
                Chance = 1.0,
            });
        }

        world.Configuration.Items.Add(def);
        return entry;
    }

    private static Monster CreateRegularMonster(PlayerWorld world)
    {
        var def = MonsterAttributeTests.CreateDefinition((Stats.MaximumHealth, 100));
        var area = new Model.MonsterSpawnArea { Id = Guid.NewGuid(), X1 = 100, X2 = 100, Y1 = 100, Y2 = 100, Quantity = 1 };
        return new Monster(area, def, world.FirstMap, world.Realm, clock: world.Clock);
    }
}
