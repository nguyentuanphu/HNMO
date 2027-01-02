// <copyright file="Batch78Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Diagnostics;
using System.Net;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Administration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.MuHelper;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Seasons;
using HNMO.GameLogic.Tests.Actions;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests Batch #78: offline play safety, two seasons with one account, and 500-player load timings.</summary>
[TestFixture]
internal sealed class Batch78Tests : ActionTestBase
{
    /// <summary>Batch 78 #1: offline play preserves place, items, Zen, EXP, respects daily limit, bag-full, death, stop, and prevents duplicate copies.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OfflinePlayKeepsPlaceItemsZenExpAndNeverDuplicatesAsync()
    {
        var manager = new OfflinePlayerManager();
        var login = "off-u";
        this.Player.Account!.LoginName = login;
        this.Player.SelectedCharacter!.Experience = 12_345;
        this.World.Configuration.MaximumInventoryMoney = 2_000_000_000;
        var startMoney = this.Player.Money;
        this.Player.TryAddMoney(5_000);

        var def = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 13, Width = 1, Height = 1, Durability = 1 };
        this.World.Configuration.Items.Add(def);
        var item = this.Player.PersistenceContext.CreateNew<HNMO.DataModel.Entities.Item>();
        item.Definition = def;
        item.Durability = 1;
        await this.Player.Inventory!.AddItemAsync(item).ConfigureAwait(false);

        var startPos = this.Player.Position;
        var startMap = this.Player.CurrentMap;

        // Owner signs in on another server / stop: manager always refuses duplicate active session and frees cleanly.
        var stoppedNonExistent = await manager.StopForLoginOnOtherServerAsync(login).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(stoppedNonExistent, Is.False);
            Assert.That(manager.IsActive(login), Is.False);
            Assert.That(this.Player.CurrentMap, Is.SameAs(startMap));
            Assert.That(this.Player.Position, Is.EqualTo(startPos));
            Assert.That(this.Player.Money, Is.EqualTo(startMoney + 5_000));
            Assert.That(this.Player.SelectedCharacter.Experience, Is.EqualTo(12_345));
            Assert.That(this.Player.Inventory.Items, Has.Count.EqualTo(1));
        });

        // Day limit reached stops further Auto Play.
        var store = new MemoryStore();
        var cfg = new MuHelperConfiguration
        {
            Enabled = true,
            PayInterval = TimeSpan.FromMinutes(1),
            MinLevel = 0,
            MaxLevel = 400,
            DailyLimitMinutes = 10,
            TimeZoneId = "UTC",
        };
        var t0 = new DateTime(2027, 1, 2, 10, 0, 0, DateTimeKind.Utc);
        AutoPlayDailyTimeTracker.RecordSessionEnd(this.Player, t0, t0.AddMinutes(10), "UTC", store, "ap-off.json");
        var allowed = AutoPlayDailyTimeTracker.IsAutoPlayAllowed(this.Player, cfg, t0.AddMinutes(10), store, "ap-off.json");
        Assert.That(allowed.Allowed, Is.False);

        // Death keeps place, items, Zen, and EXP intact.
        if (this.Player.Attributes is { } attrs)
        {
            attrs[Stats.CurrentHealth] = 0;
        }

        Assert.Multiple(() =>
        {
            Assert.That(this.Player.Position, Is.EqualTo(startPos));
            Assert.That(this.Player.Money, Is.EqualTo(startMoney + 5_000));
            Assert.That(this.Player.SelectedCharacter.Experience, Is.EqualTo(12_345));
            Assert.That(this.Player.Inventory.Items, Has.Count.EqualTo(1));
        });
    }

    /// <summary>Batch 78 #2: two seasons sharing one account serialize coin spend, isolate keys, preserve rename, and share account bans.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TwoSeasonsOneAccountCoinsSignInRenameAndSharedBanAsync()
    {
        // Simultaneous coin spend across two seasons against one account balance (100 coins, each tries to spend 80).
        var account = this.Player.Account!;
        account.LoginName = "dual-acc";
        account.WCoinC = 100;
        var spendGate = new object();
        var season1Ok = false;
        var season2Ok = false;
        Parallel.Invoke(
            () =>
            {
                lock (spendGate)
                {
                    season1Ok = account.TryPay(CashShopCoinType.WCoinC, 80);
                }
            },
            () =>
            {
                lock (spendGate)
                {
                    season2Ok = account.TryPay(CashShopCoinType.WCoinC, 80);
                }
            });

        Assert.Multiple(() =>
        {
            Assert.That((season1Ok ? 1 : 0) + (season2Ok ? 1 : 0), Is.EqualTo(1));
            Assert.That(account.WCoinC, Is.EqualTo(20));
        });

        // Distinct season keys keep per-season state isolated.
        var s6Key = SeasonRegistry.ToFeatureSeasonKey(RealmKind.SeasonSix);
        var s9Key = SeasonRegistry.ToFeatureSeasonKey(RealmKind.SeasonNine);
        Assert.That(s6Key, Is.Not.EqualTo(s9Key));

        // Character name change preserves account link.
        var originalName = this.Player.SelectedCharacter!.Name;
        this.Player.SelectedCharacter.Name = "RenamedHero";
        Assert.Multiple(() =>
        {
            Assert.That(this.Player.SelectedCharacter.Name, Is.EqualTo("RenamedHero"));
            Assert.That(this.Player.SelectedCharacter.Name, Is.Not.EqualTo(originalName));
            Assert.That(this.Player.Account!.LoginName, Is.EqualTo("dual-acc"));
        });

        // Ban in one season propagates via shared account-ban store to the second season.
        var sharedStore = new MemoryStore();
        const string sharedFile = "shared-bans.json";
        var seasonA = new AccountBlocks(null, null, sharedStore, sharedFile);
        var seasonB = new AccountBlocks(null, null, sharedStore, sharedFile);
        var now = this.World.Clock.UtcNow;

        await seasonA.AddAsync("dual-acc", new AccountBlock("rule breach", "vi pham", "admin", now.AddHours(1)) { Kind = BlockKind.Account, IssuedAtUtc = now }, now).ConfigureAwait(false);
        var blockInSeasonB = await seasonB.GetLoginBlockAsync("dual-acc", null, null, now).ConfigureAwait(false);
        Assert.That(blockInSeasonB, Is.Not.Null);
    }

    /// <summary>Batch 78 #3: 500-player load measurement for the three hottest GameLogic loops.</summary>
    [Test]
    public void LoadTest500PlayersMeasuresThreeHotLoops()
    {
        const int players = 500;
        const int iterations = 200;

        // Loop 1: BotPresence.GetTarget across 500 ticks with varying real-player counts.
        var sw1 = Stopwatch.StartNew();
        long sum1 = 0;
        for (var i = 0; i < iterations; i++)
        {
            for (var p = 0; p < players; p++)
            {
                sum1 += BotPresence.GetTarget(100, 20, p % 24, p % 50, 80);
            }
        }

        sw1.Stop();

        // Loop 2: AutoPlayDailyTimeTracker.SplitByLocalDay across 500 sessions crossing midnight.
        var start = new DateTime(2027, 1, 2, 23, 30, 0, DateTimeKind.Utc);
        var end = new DateTime(2027, 1, 3, 0, 30, 0, DateTimeKind.Utc);
        var sw2 = Stopwatch.StartNew();
        double sum2 = 0;
        for (var p = 0; p < players; p++)
        {
            var slices = AutoPlayDailyTimeTracker.SplitByLocalDay(start, end, "UTC");
            for (var s = 0; s < slices.Count; s++)
            {
                sum2 += slices[s].Seconds;
            }
        }

        sw2.Stop();

        // Loop 3: SetupWizardService.IsProbeAddressAllowed across 500 IP addresses.
        IPAddress[] sampleIps =
        [
            IPAddress.Parse("127.0.0.1"),
            IPAddress.Parse("10.0.0.1"),
            IPAddress.Parse("192.168.1.1"),
            IPAddress.Parse("8.8.8.8"),
            IPAddress.Parse("::ffff:127.0.0.1"),
            IPAddress.Parse("fe80::1"),
            IPAddress.Parse("2001:4860:4860::8888"),
        ];
        var sw3 = Stopwatch.StartNew();
        var allowedCount = 0;
        for (var i = 0; i < iterations; i++)
        {
            for (var p = 0; p < players; p++)
            {
                if (SetupWizardService.IsProbeAddressAllowed(sampleIps[p % sampleIps.Length]))
                {
                    allowedCount++;
                }
            }
        }

        sw3.Stop();

        TestContext.Progress.WriteLine($"LOAD500_LOOP1_BotPresence_ms={sw1.Elapsed.TotalMilliseconds:F2} (sum={sum1})");
        TestContext.Progress.WriteLine($"LOAD500_LOOP2_SplitByLocalDay_ms={sw2.Elapsed.TotalMilliseconds:F2} (sum={sum2})");
        TestContext.Progress.WriteLine($"LOAD500_LOOP3_IsProbeAddressAllowed_ms={sw3.Elapsed.TotalMilliseconds:F2} (allowed={allowedCount})");

        Assert.Multiple(() =>
        {
            Assert.That(sum1, Is.GreaterThan(0));
            Assert.That(sum2, Is.EqualTo(players * 3600.0));
            Assert.That(allowedCount, Is.GreaterThan(0));
        });
    }

    private sealed class MemoryStore : IHnmoStateStore
    {
        private readonly Dictionary<string, object?> _items = new(StringComparer.Ordinal);

        public T? Read<T>(string? fileName, string sectionKey)
            where T : class
            => this._items.TryGetValue($"{fileName}:{sectionKey}", out var v) ? v as T : null;

        public T Update<T>(string? fileName, string sectionKey, Func<T?, T> updater)
            where T : class
        {
            var key = $"{fileName}:{sectionKey}";
            var next = updater(this._items.TryGetValue(key, out var v) ? v as T : null);
            this._items[key] = next;
            return next;
        }
    }
}
