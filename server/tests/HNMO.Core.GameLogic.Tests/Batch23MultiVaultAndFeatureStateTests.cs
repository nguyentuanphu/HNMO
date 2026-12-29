// <copyright file="Batch23MultiVaultAndFeatureStateTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.IO;
using System.Text.Json;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.MultiVault;
using HNMO.GameLogic.Tests.Players;
using HNMO.Persistence;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Regression tests for Batch #23 P0 fixes: active page resolution by <see cref="ItemStorage"/> ID, unreadable page refusal, and 1.0.9 <c>multiVault.account</c> feature-state compatibility.</summary>
[TestFixture]
internal sealed class Batch23MultiVaultAndFeatureStateTests
{
    /// <summary>When ONLY the post-commit metadata write throws IOException, ResolveActivePage uses account.Vault.Id and subsequent 2 -> 1 -> 2 switches lose or orphan zero items/storages.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SecondWriteFailurePreservesExactStorageIdsAndItemsAcrossSwitchesAsync()
    {
        var world = new PlayerWorld();
        var itemDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 0, Number = 1, Name = "Short Sword", Width = 1, Height = 2, Durability = 20, IsActive = true };
        world.Configuration.Items.Add(itemDef);

        var store = new ControlledStateStore();
        var cfg = new MultiVaultConfiguration { Enabled = true, DefaultVaultCount = 2, MaxVaultsPerAccount = 5 };
        var plugIn = new MultiVaultPlugIn { Configuration = cfg, StateStore = store };
        world.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(plugIn);

        var (player, views) = await world.EnterAsync().ConfigureAwait(false);
        try
        {
            player.Account!.LoginName = "secondwrite";
            player.OpenVault();
            var page0 = player.Account.Vault!;
            var page0Id = page0.GetId();
            var itemA = player.PersistenceContext.CreateNew<Item>();
            itemA.Definition = itemDef;
            itemA.Level = 1;
            itemA.Durability = 11;
            page0.Items.Add(itemA);

            // Switch 1 -> 2: pre-commit write #1 succeeds, DB commit succeeds, post-commit write #2 throws IOException!
            store.ThrowOnCall = 2;
            await plugIn.HandleCommandAsync(player, "2").ConfigureAwait(false);

            var page1 = player.Account.Vault!;
            var page1Id = page1.GetId();
            Assert.Multiple(() =>
            {
                Assert.That(page1Id, Is.Not.EqualTo(page0Id));
                var staleMeta = store.Read<MultiVaultPlugIn.MultiVaultState>(cfg.FileName, MultiVaultPlugIn.SectionKey)!.Accounts["secondwrite"];
                Assert.That(staleMeta.ActivePage, Is.EqualTo(0), "File still has stale ActivePage = 0 because write #2 failed.");
                Assert.That(MultiVaultPlugIn.ResolveActivePage(staleMeta, player.Account.Vault), Is.EqualTo(1), "ResolveActivePage must match account.Vault.Id in StorageIds.");
            });

            // Place Item B on page 2 while metadata is still stale.
            var itemB = player.PersistenceContext.CreateNew<Item>();
            itemB.Definition = itemDef;
            itemB.Level = 2;
            itemB.Durability = 22;
            page1.Items.Add(itemB);

            // Clear fault injection and switch 2 -> 1 -> 2.
            store.Reset();
            await plugIn.HandleCommandAsync(player, "1").ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(player.Account.Vault!.GetId(), Is.EqualTo(page0Id));
                Assert.That(player.Account.Vault!.Items.Single().Level, Is.EqualTo((byte)1));
            });

            await plugIn.HandleCommandAsync(player, "2").ConfigureAwait(false);
            var finalMeta = store.Read<MultiVaultPlugIn.MultiVaultState>(cfg.FileName, MultiVaultPlugIn.SectionKey)!.Accounts["secondwrite"];
            Assert.Multiple(() =>
            {
                Assert.That(player.Account.Vault!.GetId(), Is.EqualTo(page1Id), "Exact original page 2 storage ID must be preserved.");
                Assert.That(player.Account.Vault!.Items.Single().Level, Is.EqualTo((byte)2), "Item B must not be orphaned or lost.");
                Assert.That(finalMeta.StorageIds[0], Is.EqualTo(page0Id));
                Assert.That(finalMeta.StorageIds[1], Is.EqualTo(page1Id));
                Assert.That(finalMeta.ActivePage, Is.EqualTo(1));
                Assert.That(finalMeta.UnconfirmedPages, Is.Empty);
                Assert.That(views.TakeLog(), Is.Not.Null);
            });
        }
        finally
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>A confirmed page recorded in StorageIds whose DB ItemStorage cannot be read refuses the switch instead of allocating a blank storage.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task UnreadableConfirmedPageRefusesSwitchWithoutAllocatingNewStorageAsync()
    {
        var world = new PlayerWorld();
        var itemDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 0, Number = 1, Name = "Short Sword", Width = 1, Height = 2, Durability = 20, IsActive = true };
        world.Configuration.Items.Add(itemDef);

        var store = new ControlledStateStore();
        var cfg = new MultiVaultConfiguration { Enabled = true, DefaultVaultCount = 2, MaxVaultsPerAccount = 5 };
        var plugIn = new MultiVaultPlugIn { Configuration = cfg, StateStore = store };
        world.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(plugIn);

        var (player, _) = await world.EnterAsync().ConfigureAwait(false);
        try
        {
            player.Account!.LoginName = "missingpage";
            player.OpenVault();
            var page0 = player.Account.Vault!;
            var missingId = Guid.NewGuid();

            store.Update<MultiVaultPlugIn.MultiVaultState>(cfg.FileName, MultiVaultPlugIn.SectionKey, _ =>
            {
                var state = new MultiVaultPlugIn.MultiVaultState();
                state.Accounts["missingpage"] = new MultiVaultPlugIn.AccountVaultMeta
                {
                    ActivePage = 0,
                    StorageIds =
                    {
                        [0] = page0.GetId(),
                        [1] = missingId,
                    },
                };
                return state;
            });
            store.Reset();

            await plugIn.HandleCommandAsync(player, "2").ConfigureAwait(false);

            var after = store.Read<MultiVaultPlugIn.MultiVaultState>(cfg.FileName, MultiVaultPlugIn.SectionKey)!.Accounts["missingpage"];
            Assert.Multiple(() =>
            {
                Assert.That(player.Account.Vault, Is.SameAs(page0), "Active vault must remain unchanged.");
                Assert.That(after.StorageIds[1], Is.EqualTo(missingId), "Confirmed missing storage ID must not be overwritten.");
                Assert.That(store.UpdateCount, Is.EqualTo(0), "State store must not be mutated on refused switch.");
            });
        }
        finally
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>ParseFeatureStateAccount accepts ActiveVaultIndex/ActivePage, dict/array StorageIds, wrapper objects, and preserves unknown JSON fields.</summary>
    [Test]
    public void ParseFeatureStateAccountSupports109FormatsAndPreservesExtensionData()
    {
        var g0 = Guid.NewGuid();
        var g1 = Guid.NewGuid();

        var arrayJson = $$"""
        {
          "activeVaultIndex": 1,
          "purchasedExtraVaults": 2,
          "storageIds": ["{{g0}}", "{{g1}}"],
          "unconfirmedPages": [1],
          "futureFlag": "keep-array"
        }
        """;
        var parsedArray = MultiVaultPlugIn.ParseFeatureStateAccount(arrayJson)!;
        Assert.Multiple(() =>
        {
            Assert.That(parsedArray.ActivePage, Is.EqualTo(1));
            Assert.That(parsedArray.PurchasedExtraVaults, Is.EqualTo(2));
            Assert.That(parsedArray.StorageIds[0], Is.EqualTo(g0));
            Assert.That(parsedArray.StorageIds[1], Is.EqualTo(g1));
            Assert.That(parsedArray.UnconfirmedPages, Is.EquivalentTo(new[] { 1 }));
            Assert.That(parsedArray.ExtensionData!["futureFlag"].GetString(), Is.EqualTo("keep-array"));
        });

        var wrappedDictJson = $$"""
        {
          "payload": {
            "activePage": 0,
            "extraVaults": 1,
            "storageIds": { "0": "{{g0}}", "2": "{{g1}}" },
            "custom": 42
          }
        }
        """;
        var parsedDict = MultiVaultPlugIn.ParseFeatureStateAccount(wrappedDictJson)!;
        Assert.Multiple(() =>
        {
            Assert.That(parsedDict.ActivePage, Is.EqualTo(0));
            Assert.That(parsedDict.PurchasedExtraVaults, Is.EqualTo(1));
            Assert.That(parsedDict.StorageIds[0], Is.EqualTo(g0));
            Assert.That(parsedDict.StorageIds[2], Is.EqualTo(g1));
            Assert.That(parsedDict.ExtensionData!["custom"].GetInt32(), Is.EqualTo(42));
        });

        Assert.That(MultiVaultPlugIn.ParseFeatureStateAccount("not-json"), Is.Null);
    }

    /// <summary>FeatureStatePayloadLoader imports 1.0.9 metadata idempotently with zero duplicate storage IDs and preserves unknown fields.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task FeatureStatePayloadLoaderImportsIdempotentlyAndPreservesUnknownFieldsAsync()
    {
        var world = new PlayerWorld();
        var itemDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 0, Number = 1, Name = "Short Sword", Width = 1, Height = 2, Durability = 20, IsActive = true };
        world.Configuration.Items.Add(itemDef);

        var store = new ControlledStateStore();
        var cfg = new MultiVaultConfiguration { Enabled = true, DefaultVaultCount = 2, MaxVaultsPerAccount = 5 };
        var (player, _) = await world.EnterAsync().ConfigureAwait(false);
        try
        {
            player.Account!.LoginName = "import109";
            player.OpenVault();
            var page0 = player.Account.Vault!;
            var page1 = player.PersistenceContext.CreateNew<ItemStorage>();
            var item1 = player.PersistenceContext.CreateNew<Item>();
            item1.Definition = itemDef;
            item1.Level = 8;
            page1.Items.Add(item1);

            var payloadJson = $$"""
            {
              "activeVaultIndex": 0,
              "purchasedExtraVaults": 1,
              "storageIds": ["{{page0.GetId()}}", "{{page1.GetId()}}"],
              "legacyNote": "from-109"
            }
            """;

            var plugIn = new MultiVaultPlugIn
            {
                Configuration = cfg,
                StateStore = store,
                FeatureStatePayloadLoader = login => string.Equals(login, "import109", StringComparison.OrdinalIgnoreCase) ? payloadJson : null,
            };
            world.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(plugIn);

            Assert.That(plugIn.GetUnlockedCount(player), Is.EqualTo(3));

            await plugIn.HandleCommandAsync(player, "2").ConfigureAwait(false);
            await plugIn.HandleCommandAsync(player, "1").ConfigureAwait(false);

            var saved = store.Read<MultiVaultPlugIn.MultiVaultState>(cfg.FileName, MultiVaultPlugIn.SectionKey)!.Accounts["import109"];
            Assert.Multiple(() =>
            {
                Assert.That(saved.StorageIds, Has.Count.EqualTo(2));
                Assert.That(saved.StorageIds[0], Is.EqualTo(page0.GetId()));
                Assert.That(saved.StorageIds[1], Is.EqualTo(page1.GetId()));
                Assert.That(saved.PurchasedExtraVaults, Is.EqualTo(1));
                Assert.That(saved.ExtensionData!["legacyNote"].GetString(), Is.EqualTo("from-109"));
                Assert.That(page1.Items.Single().Level, Is.EqualTo((byte)8));
            });
        }
        finally
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    private sealed class ControlledStateStore : IHnmoStateStore
    {
        private readonly Dictionary<string, string> _data = new(StringComparer.OrdinalIgnoreCase);

        public int UpdateCount { get; private set; }

        public int? ThrowOnCall { get; set; }

        public void Reset()
        {
            this.UpdateCount = 0;
            this.ThrowOnCall = null;
        }

        public T? Read<T>(string? fileName, string sectionKey)
            where T : class
            => this._data.TryGetValue($"{fileName}::{sectionKey}", out var json)
                ? JsonSerializer.Deserialize<T>(json)
                : null;

        public T Update<T>(string? fileName, string sectionKey, Func<T?, T> mutator)
            where T : class
        {
            this.UpdateCount++;
            if (this.ThrowOnCall == this.UpdateCount)
            {
                throw new IOException("Simulated state store failure.");
            }

            var current = this.Read<T>(fileName, sectionKey);
            var next = mutator(current);
            this._data[$"{fileName}::{sectionKey}"] = JsonSerializer.Serialize(next);
            return next;
        }
    }
}
