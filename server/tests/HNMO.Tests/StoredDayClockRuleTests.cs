// <copyright file="StoredDayClockRuleTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.ResetOptions;
using HNMO.GameLogic.PlugIns.S6Events;
using HNMO.GameLogic.PlugIns.Vip;

/// <summary>
/// Tests monotonic stored-day rules and the wrong-future-clock (&gt; 2 days ahead) cap across
/// <see cref="ResetEngine"/>, <see cref="S6EventsStore"/>, and <see cref="VipRules"/>.
/// </summary>
[TestFixture]
public class StoredDayClockRuleTests
{
    private static readonly DateTime DayNowUtc = new(2027, 1, 2, 12, 0, 0, DateTimeKind.Utc);

    [Test]
    public void ResetEngine_BackwardClockWithinTwoDays_KeepsDailyCount()
    {
        var store = new ResetStore(TempJsonPath());
        var config = new ResetOptionsConfiguration();
        var engine = new ResetEngine(config, store);
        var subject = new ResetSubject
        {
            CharacterId = "char-1",
            Name = "Hero",
            Login = "acc1",
            Class = 16,
            Level = 400,
            Resets = 0,
        };
        var plan = new ResetPlan { Result = ResetResult.Ok };

        // Record a reset on "2027-01-03" (e.g. before moving host timezone backward).
        engine.Record(subject, plan, DayNowUtc.AddDays(1), ResetSource.Game);

        // Moving back to "2027-01-02" (1 day behind stored key) must NOT wipe DayResets.
        var snap = engine.RecordOf("char-1", DayNowUtc);
        Assert.That(snap.DayResets, Is.EqualTo(1));

        engine.Record(subject, plan, DayNowUtc, ResetSource.Game);
        Assert.That(store.Data.Characters["char-1"].DayResets, Is.EqualTo(2));
        Assert.That(store.Data.Characters["char-1"].DayKey, Is.EqualTo("2027-01-03"));
    }

    [Test]
    public void ResetEngine_WrongFutureClockOverTwoDays_ResetsDailyCountToToday()
    {
        var store = new ResetStore(TempJsonPath());
        var config = new ResetOptionsConfiguration();
        var engine = new ResetEngine(config, store);
        var subject = new ResetSubject
        {
            CharacterId = "char-2",
            Name = "Hero2",
            Login = "acc2",
            Class = 16,
            Level = 400,
            Resets = 0,
        };
        var plan = new ResetPlan { Result = ResetResult.Ok };

        // Wrong PC clock in 2030.
        engine.Record(subject, plan, new DateTime(2030, 5, 1, 12, 0, 0, DateTimeKind.Utc), ResetSource.Game);

        // Fixed clock back in 2027 (> 2 days behind stored key) resets DayResets to 0.
        var snap = engine.RecordOf("char-2", DayNowUtc);
        Assert.That(snap.DayResets, Is.EqualTo(0));

        engine.Record(subject, plan, DayNowUtc, ResetSource.Game);
        Assert.That(store.Data.Characters["char-2"].DayResets, Is.EqualTo(1));
        Assert.That(store.Data.Characters["char-2"].DayKey, Is.EqualTo("2027-01-02"));
    }

    [Test]
    public void S6EventsStore_XMasGift_BackwardClockKeepsAccountCount_FutureClockResets()
    {
        var store = S6EventsStore.Open(TempJsonPath());

        // Claim on 2027-01-03 with limit 1/day.
        var first = store.TryClaimXMasGift("Hero", cooldownMinutes: 0, DayNowUtc, "ACC1", "2027-01-03", giftsPerDay: 1, out _, out var limit1);
        Assert.That(first, Is.True);
        Assert.That(limit1, Is.False);

        // Backward clock to 2027-01-02 (1 day behind) must NOT clear XMasGiftsOfDayByAccount.
        var back = store.TryClaimXMasGift("Hero", cooldownMinutes: 0, DayNowUtc, "ACC1", "2027-01-02", giftsPerDay: 1, out _, out var limitBack);
        Assert.That(back, Is.False);
        Assert.That(limitBack, Is.True);

        // Far-ahead stored day (2030-01-01) rolls forward and clears the map, then fixing the clock back to 2027-01-02 (>2d behind) resets cleanly.
        var future = store.TryClaimXMasGift("Hero", cooldownMinutes: 0, DayNowUtc, "ACC1", "2030-01-01", giftsPerDay: 1, out _, out _);
        Assert.That(future, Is.True);
        Assert.That(store.Snapshot().XMasGiftDay, Is.EqualTo("2030-01-01"));

        var reset = store.TryClaimXMasGift("Hero", cooldownMinutes: 0, DayNowUtc, "ACC1", "2027-01-02", giftsPerDay: 1, out _, out var limitAfterReset);
        Assert.That(reset, Is.True);
        Assert.That(limitAfterReset, Is.False);
        Assert.That(store.Snapshot().XMasGiftDay, Is.EqualTo("2027-01-02"));
    }

    [Test]
    public void VipRules_CanClaimDaily_BackwardClockBlocked_FutureClockResetsWithoutDoubleClaim()
    {
        var store = VipStateStore.CreateInMemory();
        var config = new VipConfiguration
        {
            Enabled = true,
            Levels =
            [
                new VipLevel
                {
                    Id = 1,
                    NameEn = "Gold",
                    NameVi = "Vang",
                    DailyCoins = 100,
                    Offers = [new VipOffer(30, 1000, CashShopCoinType.WCoinC)],
                },
            ],
        };
        store.Data.Memberships["ACC1"] = new VipMembership(
            "ACC1",
            1,
            DayNowUtc.AddDays(-10),
            new DateTime(2031, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        var rules = new VipRules(config, store, () => TimeZoneInfo.Utc);

        // Backward clock: stored day 2027-01-03 is 1 day ahead of 2027-01-02 -> stays blocked, does NOT rewrite day.
        store.Data.DailyClaims["ACC1"] = "2027-01-03";
        Assert.That(rules.CanClaimDaily("ACC1", DayNowUtc), Is.False);
        Assert.That(store.Data.DailyClaims["ACC1"], Is.EqualTo("2027-01-03"));

        // Far-ahead wrong clock: stored day 2030-05-01 resets to today (2027-01-02) and stays blocked for today.
        store.Data.DailyClaims["ACC1"] = "2030-05-01";
        Assert.That(rules.CanClaimDaily("ACC1", DayNowUtc), Is.False);
        Assert.That(store.Data.DailyClaims["ACC1"], Is.EqualTo("2027-01-02"));

        // Next real day unlocks normally.
        Assert.That(rules.CanClaimDaily("ACC1", DayNowUtc.AddDays(1)), Is.True);
    }

    private static string TempJsonPath() => Path.Combine(Path.GetTempPath(), $"hnmo-day-rule-{Guid.NewGuid():N}.json");
}
