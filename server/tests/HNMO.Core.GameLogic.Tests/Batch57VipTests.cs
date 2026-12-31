// <copyright file="Batch57VipTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Reflection;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Vip;
using HNMO.GameLogic.Seasons;
using HNMO.GameLogic.Tests.Players;
using HNMO.Persistence;

/// <summary>Covers all 5 required stop/recovery rows, tier switching, closing mode, Classic cash-shop hiding, and config validation for <see cref="VipPlugIn"/>.</summary>
[TestFixture]
internal sealed class Batch57VipTests
{
    /// <summary>Row 1: quoting an offer charges no coins and leaves membership unchanged.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Row1QuoteDoesNotChargeOrMutateMembershipAsync()
    {
        var world = new PlayerWorld { Realm = RealmKind.SeasonSix };
        var store = new InMemoryStateStore();
        var vip = CreateVip(store);
        var (player, _) = await world.EnterAsync().ConfigureAwait(false);
        try
        {
            player.Account!.LoginName = "vipq";
            player.Account.WCoinC = 500;

            var quote = vip.QuoteOffer(player, 1, 7, "pay-q1");
            Assert.Multiple(() =>
            {
                Assert.That(quote.Succeeded, Is.True);
                Assert.That(quote.OperationId, Is.EqualTo("pay-q1"));
                Assert.That(quote.OfferToken, Is.EqualTo("1:7"));
                Assert.That(player.Account.WCoinC, Is.EqualTo(500));
                Assert.That(store.Read<VipPlugIn.VipState>(vip.Configuration!.FileName, VipPlugIn.SectionKey), Is.Null);
            });
        }
        finally
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Row 2: unknown coin debit keeps purchase pending without refunding or extending, rejects mismatched payment ID reuse, and reconciles once when receipt is proved.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Row2UnknownDebitStaysPendingAndReconcilesOnceAsync()
    {
        var world = new PlayerWorld { Realm = RealmKind.SeasonSix };
        var store = new InMemoryStateStore();
        var vip = CreateVip(store);
        var (player, _) = await world.EnterAsync().ConfigureAwait(false);
        try
        {
            player.Account!.LoginName = "vipu";
            player.Account.WCoinC = 500;
            var startUtc = world.Clock.UtcNow;

            // Simulate unknown save outcome (returns null).
            SetPersistenceStore(player, () => ValueTask.FromResult<bool?>(null));
            var unknown = await vip.TryPurchaseOfferWithResultAsync(player, 1, 7, "pay-u1").ConfigureAwait(false);
            var afterUnknown = store.Read<VipPlugIn.VipState>(vip.Configuration!.FileName, VipPlugIn.SectionKey)!;
            Assert.Multiple(() =>
            {
                Assert.That(unknown.Status, Is.EqualTo(VipOperationStatus.Pending));
                Assert.That(afterUnknown.PendingPurchases["vipu"].Status, Is.EqualTo(VipPlugIn.PurchaseStatusDebitUnknown));
                Assert.That(afterUnknown.Memberships.ContainsKey("vipu"), Is.False);
                Assert.That(player.SavesDisabled, Is.True);
            });

            // Different payment ID is blocked while pending exists.
            var other = await vip.TryPurchaseOfferWithResultAsync(player, 1, 7, "pay-u2").ConfigureAwait(false);
            Assert.That(other.Status, Is.EqualTo(VipOperationStatus.Pending));

            // Reusing the same payment ID for a different offer is rejected.
            var mismatch = await vip.TryPurchaseOfferWithResultAsync(player, 2, 7, "pay-u1").ConfigureAwait(false);
            Assert.That(mismatch.Status, Is.EqualTo(VipOperationStatus.PaymentIdMismatch));

            // Persistence.InMemory stores CreateNew entities immediately across contexts; simulate PG where the uncommitted receipt is absent.
            using (var purge = world.PersistenceContextProvider.CreateNewPlayerContext(world.Configuration))
            {
                foreach (var g in (await purge.GetCashShopCoinHistoryAsync(player.Account.GetId(), 0, 50).ConfigureAwait(false)).Where(x => x.Reference == "vip:buy:vipu:pay-u1").ToList())
                {
                    await purge.DeleteAsync(g).ConfigureAwait(false);
                }

                await purge.SaveChangesAsync().ConfigureAwait(false);
            }

            // Without durable receipt proof, reconciliation stays pending and never extends.
            var stillPending = await vip.ReconcilePendingPurchaseAsync(player).ConfigureAwait(false);
            Assert.That(stillPending.Status, Is.EqualTo(VipOperationStatus.Pending));

            // Once durable receipt proof exists, replay reconciles once to the exact quoted expiry.
            await SeedReceiptAsync(world, player.Account.GetId(), CashShopCoinType.WCoinC, -100, "vip:buy:vipu:pay-u1", "VipPurchase", startUtc, startUtc).ConfigureAwait(false);
            var reconciled = await vip.TryPurchaseOfferWithResultAsync(player, 1, 7, "pay-u1").ConfigureAwait(false);
            var replay = await vip.TryPurchaseOfferWithResultAsync(player, 1, 7, "pay-u1").ConfigureAwait(false);
            var finalState = store.Read<VipPlugIn.VipState>(vip.Configuration!.FileName, VipPlugIn.SectionKey)!;
            Assert.Multiple(() =>
            {
                Assert.That(reconciled.Succeeded, Is.True);
                Assert.That(replay.Status, Is.EqualTo(VipOperationStatus.AlreadyCompleted));
                Assert.That(finalState.PendingPurchases, Is.Empty);
                Assert.That(finalState.Memberships["vipu"].UntilUtc, Is.EqualTo(startUtc.AddDays(7)));
            });
        }
        finally
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Row 3: debit confirmed with interrupted membership write recovers once to exact quoted expiry without double-extending.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Row3ConfirmedDebitRecoversMembershipToExactQuotedExpiryAsync()
    {
        var world = new PlayerWorld { Realm = RealmKind.SeasonSix };
        var store = new InMemoryStateStore();
        var vip = CreateVip(store);
        var (player, _) = await world.EnterAsync().ConfigureAwait(false);
        try
        {
            player.Account!.LoginName = "vipr";
            var baseExpiry = world.Clock.UtcNow.AddDays(5);
            var quotedUntil = baseExpiry.AddDays(7);

            store.Update<VipPlugIn.VipState>(vip.Configuration!.FileName, VipPlugIn.SectionKey, _ => new VipPlugIn.VipState
            {
                Memberships = { ["vipr"] = new VipPlugIn.VipMembership { LevelId = 1, FromUtc = world.Clock.UtcNow, UntilUtc = baseExpiry } },
                PendingPurchases =
                {
                    ["vipr"] = new VipPlugIn.VipPendingPurchase
                    {
                        OperationId = "pay-r1",
                        OfferToken = "1:7",
                        LevelId = 1,
                        Days = 7,
                        Price = 100,
                        CoinType = CashShopCoinType.WCoinC,
                        TargetFromUtc = baseExpiry,
                        TargetUntilUtc = quotedUntil,
                        Status = VipPlugIn.PurchaseStatusDebitConfirmed,
                        ReceiptReference = "vip:buy:vipr:pay-r1",
                        CreatedAtUtc = world.Clock.UtcNow,
                    },
                },
            });

            world.Clock.Advance(60_000);
            var first = await vip.ReconcilePendingPurchaseAsync(player).ConfigureAwait(false);
            var second = await vip.TryPurchaseOfferWithResultAsync(player, 1, 7, "pay-r1").ConfigureAwait(false);
            var state = store.Read<VipPlugIn.VipState>(vip.Configuration!.FileName, VipPlugIn.SectionKey)!;
            Assert.Multiple(() =>
            {
                Assert.That(first.Succeeded, Is.True);
                Assert.That(second.Status, Is.EqualTo(VipOperationStatus.AlreadyCompleted));
                Assert.That(state.Memberships["vipr"].UntilUtc, Is.EqualTo(quotedUntil), "Must apply exact quoted expiry without double-extending.");
                Assert.That(state.PendingPurchases, Is.Empty);
                Assert.That(state.CompletedPurchases.ContainsKey("vip:buy:vipr:pay-r1"), Is.True);
            });
        }
        finally
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Row 4: daily claim interrupted after grant recorded (before wallet updated) finishes applying the owed grant using the same reference without granting a second day's bonus.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Row4DailyGrantRecordedBeforeWalletCreditSettlesWithoutDuplicatingAsync()
    {
        var world = new PlayerWorld { Realm = RealmKind.SeasonSix };
        var store = new InMemoryStateStore();
        var vip = CreateVip(store);
        var (player, _) = await world.EnterAsync().ConfigureAwait(false);
        try
        {
            player.Account!.LoginName = "vipd";
            player.Account.WCoinC = 0;
            var now = world.Clock.UtcNow;
            var dayKey = now.ToUniversalTime().ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
            var grantRef = $"vip:daily:vipd:{dayKey}";

            await SeedReceiptAsync(world, player.Account.GetId(), CashShopCoinType.WCoinC, 10, grantRef, "VipDailyCoins", now, appliedAt: null).ConfigureAwait(false);
            store.Update<VipPlugIn.VipState>(vip.Configuration!.FileName, VipPlugIn.SectionKey, _ => new VipPlugIn.VipState
            {
                Memberships = { ["vipd"] = new VipPlugIn.VipMembership { LevelId = 1, FromUtc = now, UntilUtc = now.AddDays(7), LastDailyClaimDate = dayKey, LastDailyClaimAtUtc = now, LastDailyTimeZoneId = "UTC" } },
                DailyClaims =
                {
                    [$"vipd|{dayKey}"] = new VipPlugIn.VipDailyClaimRecord
                    {
                        AccountLogin = "vipd",
                        HostDayKey = dayKey,
                        HostTimeZoneId = "UTC",
                        CoinType = CashShopCoinType.WCoinC,
                        Amount = 10,
                        GrantReference = grantRef,
                        Status = VipPlugIn.DailyStatusGrantRecorded,
                        ClaimedAtUtc = now,
                    },
                },
            });

            var first = await vip.TryClaimDailyWithResultAsync(player).ConfigureAwait(false);
            var second = await vip.TryClaimDailyWithResultAsync(player).ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(first.Succeeded, Is.True);
                Assert.That(player.Account.WCoinC, Is.EqualTo(10));
                Assert.That(second.Status, Is.EqualTo(VipOperationStatus.DailyUnavailable));
                Assert.That(player.Account.WCoinC, Is.EqualTo(10), "Must not grant a second day's bonus.");
            });
        }
        finally
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Row 5: admin removal stops active benefits while preserving payment replay history and same-day daily claim history.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Row5AdminRemoveStopsBenefitsAndPreservesReplayAndDailyHistoryAsync()
    {
        var world = new PlayerWorld { Realm = RealmKind.SeasonSix };
        var store = new InMemoryStateStore();
        var vip = CreateVip(store);
        var (player, _) = await world.EnterAsync().ConfigureAwait(false);
        try
        {
            player.Account!.LoginName = "vipa";
            player.Account.WCoinC = 500;
            Assert.That((await vip.TryPurchaseOfferWithResultAsync(player, 1, 7, "pay-a1").ConfigureAwait(false)).Succeeded, Is.True);
            Assert.That((await vip.TryClaimDailyWithResultAsync(player).ConfigureAwait(false)).Succeeded, Is.True);

            Assert.That(vip.AdminRemoveVip("vipa", "admin-1", "chargeback", world.Clock.UtcNow), Is.True);
            var after = store.Read<VipPlugIn.VipState>(vip.Configuration!.FileName, VipPlugIn.SectionKey)!;
            var expArgs = new ExperienceCalculationArgs(player, player, 100.0);
            await vip.CalculateExperienceAsync(expArgs).ConfigureAwait(false);
            var replay = await vip.TryPurchaseOfferWithResultAsync(player, 1, 7, "pay-a1").ConfigureAwait(false);
            var daily = await vip.TryClaimDailyWithResultAsync(player).ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(after.Memberships.ContainsKey("vipa"), Is.False, "Active membership must be removed.");
                Assert.That(expArgs.Experience, Is.EqualTo(100.0), "Active EXP benefit must stop immediately.");
                Assert.That(after.CompletedPurchases.ContainsKey("vip:buy:vipa:pay-a1"), Is.True);
                Assert.That(after.DailyClaims, Has.Count.EqualTo(1));
                Assert.That(after.AdminAudit.Single().Actor, Is.EqualTo("admin-1"));
                Assert.That(after.AdminAudit.Single().Reason, Is.EqualTo("chargeback"));
                Assert.That(replay.Status, Is.EqualTo(VipOperationStatus.AlreadyCompleted));
                Assert.That(daily.Status, Is.EqualTo(VipOperationStatus.DailyUnavailable));
            });
        }
        finally
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Refuses different active tier, honors closing mode and Classic cash-shop hiding, and validates duplicate config entries.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TierConflictClosingClassicAndConfigValidationAsync()
    {
        var store = new InMemoryStateStore();
        var vip = CreateVip(store);
        var s6 = new PlayerWorld { Realm = RealmKind.SeasonSix };
        var (p6, _) = await s6.EnterAsync().ConfigureAwait(false);
        try
        {
            p6.Account!.LoginName = "viptier";
            p6.Account.WCoinC = 1000;
            Assert.That((await vip.TryPurchaseOfferWithResultAsync(p6, 1, 7, "t1").ConfigureAwait(false)).Succeeded, Is.True);
            Assert.That((await vip.TryPurchaseOfferWithResultAsync(p6, 2, 7, "t2").ConfigureAwait(false)).Status, Is.EqualTo(VipOperationStatus.DifferentTierActive));

            vip.Configuration!.Closing = true;
            Assert.That(vip.QuoteOffer(p6, 1, 7).Status, Is.EqualTo(VipOperationStatus.Closing));
            Assert.That((await vip.TryClaimDailyWithResultAsync(p6).ConfigureAwait(false)).Status, Is.EqualTo(VipOperationStatus.Closing));
        }
        finally
        {
            await p6.DisposeAsync().ConfigureAwait(false);
        }

        var noCashShop = SeasonRegistry.All.FirstOrDefault(s => !s.SupportsCashShop);
        if (noCashShop is not null)
        {
            var disabledRealmWorld = new PlayerWorld { Realm = noCashShop.RealmKind };
            var (pa, _) = await disabledRealmWorld.EnterAsync().ConfigureAwait(false);
            try
            {
                pa.Account!.LoginName = "vipnocash";
                vip.Configuration!.Closing = false;
                Assert.That(vip.QuoteOffer(pa, 1, 7).Status, Is.EqualTo(VipOperationStatus.NoCashShop));
                Assert.That((await vip.TryClaimDailyWithResultAsync(pa).ConfigureAwait(false)).Status, Is.EqualTo(VipOperationStatus.NoCashShop));
            }
            finally
            {
                await pa.DisposeAsync().ConfigureAwait(false);
            }
        }

        var enabledRealm = SeasonRegistry.All.First(s => s.SupportsCashShop);
        var cashShopWorld = new PlayerWorld { Realm = enabledRealm.RealmKind };
        var (pc, _) = await cashShopWorld.EnterAsync().ConfigureAwait(false);
        try
        {
            pc.Account!.LoginName = "vipcash";
            vip.Configuration!.Closing = false;
            Assert.That(vip.QuoteOffer(pc, 1, 7).Status, Is.EqualTo(VipOperationStatus.Ok));
        }
        finally
        {
            await pc.DisposeAsync().ConfigureAwait(false);
        }

        var dupCfg = new VipConfiguration
        {
            Levels =
            [
                new() { LevelId = 1, Offers = [new() { Days = 7, Price = 10 }, new() { Days = 7, Price = 20 }] },
                new() { LevelId = 1, Offers = [new() { Days = 30, Price = 30 }] },
            ],
        };
        Assert.That(dupCfg.Validate(), Has.Count.GreaterThanOrEqualTo(2));
    }

    /// <summary>Changing host timezone into the next calendar day still requires 24 hours UTC since the last claim.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DailyClaimRequiresNewHostDayAndFull24HoursUtcAcrossTimezoneChangeAsync()
    {
        var world = new PlayerWorld { Realm = RealmKind.SeasonSix };
        var store = new InMemoryStateStore();
        var vip = CreateVip(store);
        vip.Configuration!.HostTimeZoneId = "UTC";
        var (player, _) = await world.EnterAsync().ConfigureAwait(false);
        try
        {
            player.Account!.LoginName = "viptz";
            player.Account.WCoinC = 500;
            Assert.That((await vip.TryPurchaseOfferWithResultAsync(player, 1, 7, "tz-buy").ConfigureAwait(false)).Succeeded, Is.True);
            Assert.That((await vip.TryClaimDailyWithResultAsync(player).ConfigureAwait(false)).Succeeded, Is.True);
            var afterFirst = player.Account.WCoinC;

            // Advance 2 hours and jump host timezone forward (+14h / Pacific/Kiritimati or AUS Eastern Standard Time) into the next calendar day.
            world.Clock.Advance(2 * 60 * 60 * 1000);
            vip.Configuration.HostTimeZoneId = "UTC";
            var jumpTz = TimeZoneInfo.GetSystemTimeZones().FirstOrDefault(tz => tz.BaseUtcOffset >= TimeSpan.FromHours(10));
            if (jumpTz is not null)
            {
                vip.Configuration.HostTimeZoneId = jumpTz.Id;
            }

            // Still < 24h UTC -> refused even if the calendar day rolled forward.
            var tooSoon = await vip.TryClaimDailyWithResultAsync(player).ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(tooSoon.Status, Is.EqualTo(VipOperationStatus.DailyUnavailable));
                Assert.That(player.Account.WCoinC, Is.EqualTo(afterFirst));
            });

            // Advance remaining 22 hours (total 24h UTC) -> allowed on the new host day.
            world.Clock.Advance(22 * 60 * 60 * 1000);
            var allowed = await vip.TryClaimDailyWithResultAsync(player).ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(allowed.Succeeded, Is.True);
                Assert.That(player.Account.WCoinC, Is.EqualTo(afterFirst + 10));
            });
        }
        finally
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Empty HostTimeZoneId defaults to Sydney (Australia/Sydney or AUS Eastern Standard Time), splitting 2026-12-31T12:30Z and 13:30Z across calendar days.</summary>
    [Test]
    public void EmptyHostTimeZoneDefaultsToSydneyCalendarDay()
    {
        var method = typeof(VipPlugIn).GetMethod("ResolveHostDay", BindingFlags.Static | BindingFlags.NonPublic)!;
        var cfg = new VipConfiguration { HostTimeZoneId = "   " };
        var beforeMidnight = ((string HostDayKey, string TimeZoneId))method.Invoke(null, [new DateTime(2026, 12, 31, 12, 30, 0, DateTimeKind.Utc), cfg])!;
        var afterMidnight = ((string HostDayKey, string TimeZoneId))method.Invoke(null, [new DateTime(2026, 12, 31, 13, 30, 0, DateTimeKind.Utc), cfg])!;

        Assert.Multiple(() =>
        {
            Assert.That(beforeMidnight.HostDayKey, Is.EqualTo("2026-12-31"));
            Assert.That(afterMidnight.HostDayKey, Is.EqualTo("2027-01-01"));
            Assert.That(beforeMidnight.TimeZoneId, Is.AnyOf("Australia/Sydney", "AUS Eastern Standard Time"));
        });
    }

    private static VipPlugIn CreateVip(IHnmoStateStore store)
        => new()
        {
            StateStore = store,
            Configuration = new VipConfiguration { Enabled = true, FileName = "vip-b57.json" },
        };

    private static void SetPersistenceStore(Player player, Func<ValueTask<bool?>> storeCallback)
    {
        var persistence = typeof(Player).GetField("_persistence", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(player)!;
        var storeProp = typeof(PlayerPersistence).GetProperty("Store", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;
        storeProp.SetValue(persistence, storeCallback);
    }

    private static async Task SeedReceiptAsync(PlayerWorld world, Guid accountId, CashShopCoinType coinType, int amount, string reference, string reason, DateTime createdAt, DateTime? appliedAt)
    {
        using var ctx = world.PersistenceContextProvider.CreateNewPlayerContext(world.Configuration);
        var grant = ctx.CreateNew<CashShopCoinGrant>();
        grant.AccountId = accountId;
        grant.CoinType = coinType;
        grant.Amount = amount;
        grant.Reference = reference;
        grant.Reason = reason;
        grant.GrantedBy = "HNMO";
        grant.CreatedAt = createdAt;
        grant.AppliedAt = appliedAt;
        Assert.That(await ctx.SaveChangesAsync().ConfigureAwait(false), Is.True);
    }

    private sealed class InMemoryStateStore : IHnmoStateStore
    {
        private readonly Dictionary<string, string> _data = new(StringComparer.OrdinalIgnoreCase);

        public T? Read<T>(string? fileName, string sectionKey)
            where T : class
        {
            var key = $"{fileName}::{sectionKey}";
            return this._data.TryGetValue(key, out var json)
                ? System.Text.Json.JsonSerializer.Deserialize<T>(json)
                : null;
        }

        public T Update<T>(string? fileName, string sectionKey, Func<T?, T> mutator)
            where T : class
        {
            var key = $"{fileName}::{sectionKey}";
            var next = mutator(this.Read<T>(fileName, sectionKey));
            this._data[key] = System.Text.Json.JsonSerializer.Serialize(next);
            return next;
        }
    }
}
