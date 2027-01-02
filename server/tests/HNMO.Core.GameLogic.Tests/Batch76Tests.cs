// <copyright file="Batch76Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Text.Json;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Arena;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Arena;
using HNMO.GameLogic.PlugIns.ExtraEventPrizes;
using HNMO.GameLogic.PlugIns.LuckyNumber;
using HNMO.GameLogic.PlugIns.TopRaces;
using HNMO.GameLogic.PlugIns.WorldBosses;
using HNMO.GameLogic.Tests.Actions;
using HNMO.Persistence;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests Batch #76: reward save-failure fixes and concurrent double-request protection (gift code, buying, event prize, reset/claim).</summary>
[TestFixture]
internal sealed class Batch76Tests : ActionTestBase
{
    /// <summary>Batch 76 #1: GuildsPlugIn treats AlreadyGranted as claimed and saves Zen-only owed rewards before clearing.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task GuildsPlugInTreatsAlreadyGrantedAsClaimedAndSavesZenAsync()
    {
        var store = new MemoryStore();
        var fileName = $"b76-guild-{Guid.NewGuid():N}.json";
        var login = "guild-u";
        this.Player.Account!.LoginName = login;
        this.World.Configuration.MaximumInventoryMoney = 2_000_000_000;

        var existingGrant = this.Player.PersistenceContext.CreateNew<HNMO.DataModel.Entities.CashShopCoinGrant>();
        existingGrant.AccountId = this.Player.Account.GetId();
        existingGrant.CoinType = CashShopCoinType.WCoinC;
        existingGrant.Amount = 50;
        existingGrant.Reference = $"guild:owed:{login}:g-1";
        existingGrant.AppliedAt = this.World.Clock.UtcNow;

        store.SeedRaw(fileName, "guilds", JsonSerializer.Serialize(new
        {
            OwedByAccount = new Dictionary<string, object[]>
            {
                [login] =
                [
                    new { Id = "g-1", Zen = 0L, Coins = 50, CoinType = (int)CashShopCoinType.WCoinC, Reason = "war" },
                    new { Id = "g-2", Zen = 1_000L, Coins = 0, CoinType = (int)CashShopCoinType.WCoinC, Reason = "zen" },
                ],
            },
        }));

        var plugIn = new GuildsPlugIn
        {
            StateStore = store,
            Configuration = new GuildsConfiguration { FileName = fileName },
        };
        var startMoney = this.Player.Money;

        var claimed = await plugIn.ClaimRewardsAsync(this.Player).ConfigureAwait(false);
        var raw = store.ReadRaw(fileName, "guilds");
        Assert.Multiple(() =>
        {
            Assert.That(claimed, Is.EqualTo(2));
            Assert.That(this.Player.Money, Is.EqualTo(startMoney + 1_000));
            Assert.That(raw, Does.Not.Contain("g-1"));
            Assert.That(raw, Does.Not.Contain("g-2"));
        });
    }

    /// <summary>Batch 76 #1: LuckyNumberPlugIn saves owed item delivery before clearing from OwedByAccount.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LuckyNumberSavesItemBeforeClearingOwedAsync()
    {
        var store = new MemoryStore();
        var fileName = $"b76-ln-{Guid.NewGuid():N}.json";
        var login = "ln-u";
        this.Player.Account!.LoginName = login;
        this.World.Configuration.Items.Add(new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 13, Width = 1, Height = 1, Durability = 1 });

        store.SeedRaw(fileName, LuckyNumberPlugIn.SectionKey, JsonSerializer.Serialize(new
        {
            OwedByAccount = new Dictionary<string, object[]>
            {
                [login] = [new { Id = "ln-1", Group = (byte)14, Number = (short)13, Count = 1 }],
            },
        }));

        var plugIn = new LuckyNumberPlugIn
        {
            StateStore = store,
            Configuration = new LuckyNumberConfiguration { FileName = fileName },
        };

        var delivered = await plugIn.DeliverOwedJewelsAsync(this.Player).ConfigureAwait(false);
        var raw = store.ReadRaw(fileName, LuckyNumberPlugIn.SectionKey);
        Assert.Multiple(() =>
        {
            Assert.That(delivered, Is.EqualTo(1));
            Assert.That(raw, Does.Not.Contain("ln-1"));
        });
    }

    /// <summary>Batch 76 #1: TopRacesPlugIn and WorldBossesPlugIn save owed Zen before clearing.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TopRacesAndWorldBossesSaveZenBeforeClearingOwedAsync()
    {
        var store = new MemoryStore();
        var login = "race-u";
        this.Player.Account!.LoginName = login;
        this.World.Configuration.MaximumInventoryMoney = 2_000_000_000;
        var startMoney = this.Player.Money;

        var trFile = $"b76-tr-{Guid.NewGuid():N}.json";
        store.SeedRaw(trFile, "topRaces", JsonSerializer.Serialize(new
        {
            OwedByAccount = new Dictionary<string, object[]>
            {
                [login] = [new { Id = "tr-1", Zen = 700L, ItemSpec = string.Empty }],
            },
        }));
        var tr = new TopRacesPlugIn
        {
            StateStore = store,
            Configuration = new TopRacesConfiguration { FileName = trFile },
        };

        var wbFile = $"b76-wb-{Guid.NewGuid():N}.json";
        store.SeedRaw(wbFile, "worldBosses", JsonSerializer.Serialize(new
        {
            OwedByAccount = new Dictionary<string, object[]>
            {
                [login] = [new { Id = "wb-1", Zen = 800L, ItemSpec = string.Empty }],
            },
        }));
        var wb = new WorldBossesPlugIn
        {
            StateStore = store,
            Configuration = new WorldBossesConfiguration { FileName = wbFile },
        };

        var trClaimed = await tr.ClaimAsync(this.Player).ConfigureAwait(false);
        var wbClaimed = await wb.ClaimOwedAsync(this.Player).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(trClaimed, Is.EqualTo(1));
            Assert.That(wbClaimed, Is.EqualTo(1));
            Assert.That(this.Player.Money, Is.EqualTo(startMoney + 1_500));
            Assert.That(store.ReadRaw(trFile, "topRaces"), Does.Not.Contain("tr-1"));
            Assert.That(store.ReadRaw(wbFile, "worldBosses"), Does.Not.Contain("wb-1"));
        });
    }

    /// <summary>Batch 76 #3 (gift code): two simultaneous owed-claim requests from one account deliver only once.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DoubleClickGiftCodeClaimDeliversOnlyOnceAsync()
    {
        var store = new MemoryStore();
        var fileName = $"b76-gc-{Guid.NewGuid():N}.json";
        var login = "dbl-gc";
        this.Player.Account!.LoginName = login;
        this.World.Configuration.MaximumInventoryMoney = 2_000_000_000;

        store.SeedRaw(fileName, GiftCodesPlugIn.SectionKey, JsonSerializer.Serialize(new
        {
            OwedByAccount = new Dictionary<string, object[]>
            {
                [login] = [new { Id = "dbl-1", Code = "DBL", Zen = 1_200, Items = Array.Empty<object>() }],
            },
        }));

        var plugIn = new GiftCodesPlugIn
        {
            StateStore = store,
            Configuration = new GiftCodesConfiguration { FileName = fileName },
        };
        var startMoney = this.Player.Money;

        var results = await Task.WhenAll(
            plugIn.ClaimOwedAsync(this.Player).AsTask(),
            plugIn.ClaimOwedAsync(this.Player).AsTask()).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(results.Count(r => r.Success), Is.EqualTo(1));
            Assert.That(this.Player.Money, Is.EqualTo(startMoney + 1_200));
        });
    }

    /// <summary>Batch 76 #3 (buying): two simultaneous Arena shop reservations with balance for only one item succeed once.</summary>
    [Test]
    public void DoubleClickArenaShopPurchaseReservesOnlyOnce()
    {
        var store = new MemoryStore();
        var fileName = $"b76-arena-{Guid.NewGuid():N}.json";
        var ranking = new ArenaRankingStore(store, fileName);
        var now = this.World.Clock.UtcNow;

        ranking.AddPoints("dbl-buy", "Hero", 100, "test", default, "m-1", now);

        var ok1 = false;
        var ok2 = false;
        Parallel.Invoke(
            () => ok1 = ranking.TryReservePurchase("dbl-buy", 100, "item-a", now, out _),
            () => ok2 = ranking.TryReservePurchase("dbl-buy", 100, "item-a", now, out _));

        Assert.That((ok1 ? 1 : 0) + (ok2 ? 1 : 0), Is.EqualTo(1));
    }

    /// <summary>Batch 76 #3 (event prize / double award): two simultaneous awards for the same grant reference pay only once.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DoubleClickEventPrizeAwardPaysOnlyOnceAsync()
    {
        var store = new MemoryStore();
        var fileName = $"b76-ep-{Guid.NewGuid():N}.json";
        this.Player.Account!.LoginName = "dbl-ep";
        this.World.Configuration.MaximumInventoryMoney = 2_000_000_000;

        var plugIn = new ExtraEventPrizesPlugIn
        {
            Configuration = new ExtraEventPrizesConfiguration
            {
                Enabled = true,
                BloodCastle = new HnmoRewardConfig { Zen = 900 },
            },
            StateStore = store,
            StateFileName = fileName,
        };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(plugIn);
        ExtraEventPrizesPlugIn.ConfigureForContext(this.World, store, fileName);

        var grantRef = $"extraprize:b76-dbl:{Guid.NewGuid():N}";
        var startMoney = this.Player.Money;

        var results = await Task.WhenAll(
            ExtraEventPrizesPlugIn.TryAwardAsync(this.Player, ExtraEventPrizeKind.BloodCastle, grantRef).AsTask(),
            ExtraEventPrizesPlugIn.TryAwardAsync(this.Player, ExtraEventPrizeKind.BloodCastle, grantRef).AsTask()).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(results.Count(r => r), Is.EqualTo(1));
            Assert.That(this.Player.Money, Is.EqualTo(startMoney + 900));
        });
    }

    /// <summary>Batch 76 #3 (reset / concurrent save gate): RunPersistenceExclusiveAsync serializes two concurrent requests from one account.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DoubleClickAccountExclusiveOperationRunsSequentiallyAsync()
    {
        var active = 0;
        var maxActive = 0;
        var completed = 0;

        async Task<int> RunOneAsync() => await this.Player.RunPersistenceExclusiveAsync(async () =>
        {
            var cur = Interlocked.Increment(ref active);
            maxActive = Math.Max(maxActive, cur);
            await Task.Delay(25).ConfigureAwait(false);
            Interlocked.Increment(ref completed);
            Interlocked.Decrement(ref active);
            return 1;
        }).ConfigureAwait(false);

        await Task.WhenAll(RunOneAsync(), RunOneAsync()).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(maxActive, Is.EqualTo(1));
            Assert.That(completed, Is.EqualTo(2));
        });
    }

    private sealed class MemoryStore : IHnmoStateStore
    {
        private readonly object _gate = new();
        private readonly Dictionary<string, string> _json = new(StringComparer.Ordinal);

        public void SeedRaw(string? fileName, string sectionKey, string rawJson)
        {
            lock (this._gate)
            {
                this._json[$"{fileName}:{sectionKey}"] = rawJson;
            }
        }

        public string ReadRaw(string? fileName, string sectionKey)
        {
            lock (this._gate)
            {
                return this._json.TryGetValue($"{fileName}:{sectionKey}", out var v) ? v : string.Empty;
            }
        }

        public T? Read<T>(string? fileName, string sectionKey)
            where T : class
        {
            lock (this._gate)
            {
                return this._json.TryGetValue($"{fileName}:{sectionKey}", out var v)
                    ? JsonSerializer.Deserialize<T>(v)
                    : null;
            }
        }

        public T Update<T>(string? fileName, string sectionKey, Func<T?, T> updater)
            where T : class
        {
            lock (this._gate)
            {
                var key = $"{fileName}:{sectionKey}";
                var current = this._json.TryGetValue(key, out var raw) ? JsonSerializer.Deserialize<T>(raw) : null;
                var next = updater(current);
                this._json[key] = JsonSerializer.Serialize(next);
                return next;
            }
        }
    }
}
