// <copyright file="Batch25S9EventsLmsPrizesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.ExtraEventPrizes;
using HNMO.GameLogic.PlugIns.InvasionEvents;
using HNMO.GameLogic.PlugIns.S6Events;
using HNMO.GameLogic.SeasonNine.Events;
using HNMO.GameLogic.Tests.Players;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for Batch #25: Season 9 events, Uruk guards / S9 invasions, LMS &amp; Loren Deep, and Extra Event Prize host settings.</summary>
[TestFixture]
internal sealed class Batch25S9EventsLmsPrizesTests
{
    /// <summary>All four Season 9 events are refused on Classic/S6/Arena and run full lifecycle on Season 9.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SeasonNineEventsAreGatedAndRunLifecycleAsync()
    {
        var plugIn = new SeasonNineEventsPlugIn
        {
            Configuration = new SeasonNineEventsConfiguration { Enabled = true, SeasonNineOnly = true },
        };
        var now = new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);
        var kinds = Enum.GetValues<SeasonNineEventKind>();

        Assert.Multiple(() =>
        {
            foreach (var realm in new[] { RealmKind.Classic, RealmKind.SeasonSix, RealmKind.Arena })
            {
                foreach (var kind in kinds)
                {
                    Assert.That(plugIn.IsEventAllowed(realm, kind), Is.False);
                    Assert.That(plugIn.TryOpenRegistration(realm, kind, now), Is.False);
                }

                Assert.That(InvasionConfigurationDefaults.GetSeasonNineInvasions(realm), Is.Empty);
                Assert.That(InvasionConfigurationDefaults.GetUrukGuards(realm), Is.Empty);
            }

            Assert.That(InvasionConfigurationDefaults.GetSeasonNineInvasions(RealmKind.SeasonNine), Has.Count.EqualTo(6));
            Assert.That(InvasionConfigurationDefaults.GetUrukGuards(RealmKind.SeasonNine), Has.Count.EqualTo(2));
        });

        var world = new PlayerWorld { Realm = RealmKind.SeasonNine };
        world.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(plugIn);
        var (p1, _) = await world.EnterAsync(world.Character(100, 100)).ConfigureAwait(false);
        var (p2, _) = await world.EnterAsync(world.Character(101, 100)).ConfigureAwait(false);
        try
        {
            foreach (var kind in kinds)
            {
                Assert.That(plugIn.TryOpenRegistration(RealmKind.SeasonNine, kind, now), Is.True);
                Assert.That(plugIn.TryRegister(p1, kind), Is.True);
                Assert.That(plugIn.TryRegister(p2, kind), Is.True);
                Assert.That(plugIn.TryStart(RealmKind.SeasonNine, kind, now), Is.True);
                Assert.That(plugIn.GetState(kind).Phase, Is.EqualTo(SeasonNineEventPhase.Active));
                Assert.That(plugIn.TryFinish(kind, p1.Name), Is.True);
                Assert.That(plugIn.GetState(kind).WinnerName, Is.EqualTo(p1.Name));
            }

            var msg = await plugIn.HandleCommandAsync(p1, "acheron").ConfigureAwait(false);
            Assert.That(msg, Does.Contain("AcheronGuardian"));
        }
        finally
        {
            await p1.DisposeAsync().ConfigureAwait(false);
            await p2.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Last Man Standing enforces min level and entry fee, rejects duplicate join, and crowns sole survivor; Loren Deep selects raid mode by weights.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LmsAndLorenDeepLifecycleAsync()
    {
        var world = new PlayerWorld { Realm = RealmKind.SeasonSix };
        world.Configuration.MaximumInventoryMoney = 10_000_000;
        world.StoredValues.Add((Stats.Level, 100));
        var s6 = new S6EventsPlugIn
        {
            Configuration = new S6EventsConfiguration
            {
                Enabled = true,
                LmsEnabled = true,
                LmsMinLevel = 50,
                LmsMinPlayers = 2,
                LmsEntryFeeZen = 100_000,
                LorenDeepEnabled = true,
                LorenDeepCommonAssaultWeight = 50,
                LorenDeepSpecialRaidWeight = 50,
            },
        };
        world.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(s6);

        var (p1, _) = await world.EnterAsync(world.Character(100, 100)).ConfigureAwait(false);
        var (p2, _) = await world.EnterAsync(world.Character(101, 100)).ConfigureAwait(false);
        try
        {
            p1.TryAddMoney(200_000);
            p2.TryAddMoney(200_000);

            Assert.That(s6.TryStartLmsRegistration(), Is.True);
            Assert.That(s6.TryJoinLms(p1), Is.True);
            Assert.That(p1.Money, Is.EqualTo(100_000));

            // Duplicate join must refund entry fee and return false.
            Assert.That(s6.TryJoinLms(p1), Is.False);
            Assert.That(p1.Money, Is.EqualTo(100_000));

            Assert.That(s6.TryJoinLms(p2), Is.True);
            Assert.That(s6.TryStartLms(), Is.True);
            var winner = s6.Lms.RecordElimination(p2.SelectedCharacter!.Id);
            Assert.That(winner, Is.EqualTo((p1.SelectedCharacter!.Id, p1.SelectedCharacter.Name)));

            var now = world.Clock.UtcNow;
            Assert.That(s6.TryStartLorenDeep(now, new ScriptedRandomSource(75)), Is.True);
            Assert.Multiple(() =>
            {
                Assert.That(s6.LorenDeep.IsActive, Is.True);
                Assert.That(s6.LorenDeep.IsSpecialRaid, Is.True);
                Assert.That(s6.LorenDeep.Stop(), Is.True);
                Assert.That(s6.LorenDeep.IsActive, Is.False);
            });
        }
        finally
        {
            await p1.DisposeAsync().ConfigureAwait(false);
            await p2.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>ExtraEventPrizesPlugIn defaults to off/empty across all 7 events and awards Zen/coins idempotently when enabled.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ExtraEventPrizesDefaultOffAndAwardAtomicallyAsync()
    {
        var defaults = new ExtraEventPrizesConfiguration();
        Assert.Multiple(() =>
        {
            Assert.That(defaults.Enabled, Is.False);
            foreach (var kind in Enum.GetValues<ExtraEventPrizeKind>())
            {
                Assert.That(defaults.GetPrize(kind), Is.Null);
            }
        });

        var world = new PlayerWorld();
        world.Configuration.MaximumInventoryMoney = 10_000_000;
        var prizes = new ExtraEventPrizesPlugIn
        {
            Configuration = new ExtraEventPrizesConfiguration
            {
                Enabled = true,
                BloodCastle = new HnmoRewardConfig { Zen = 250_000, Coins = 50, CoinType = CashShopCoinType.WCoinC },
            },
        };
        world.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(prizes);

        var (player, _) = await world.EnterAsync(world.Character(100, 100)).ConfigureAwait(false);
        try
        {
            Assert.That(await ExtraEventPrizesPlugIn.TryAwardAsync(player, ExtraEventPrizeKind.DevilSquare, "ds:1").ConfigureAwait(false), Is.False);
            Assert.That(await ExtraEventPrizesPlugIn.TryAwardAsync(player, ExtraEventPrizeKind.BloodCastle, "bc:1").ConfigureAwait(false), Is.True);
            Assert.That(player.Money, Is.EqualTo(250_000));
            Assert.That(player.Account!.WCoinC, Is.EqualTo(50));

            // Duplicate grant reference must be refused.
            Assert.That(await ExtraEventPrizesPlugIn.TryAwardAsync(player, ExtraEventPrizeKind.BloodCastle, "bc:1").ConfigureAwait(false), Is.False);
            Assert.That(player.Money, Is.EqualTo(250_000));
        }
        finally
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }
}
