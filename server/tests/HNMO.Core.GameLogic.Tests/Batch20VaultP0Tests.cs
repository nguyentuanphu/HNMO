// <copyright file="Batch20VaultP0Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Reflection;
using System.Text.Json;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Administration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.MultiVault;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Views;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Regression tests for the 3 P0 vault page faults: un-clamped outgoing ActivePage, full item fidelity via <see cref="HNMO.GameLogic.PlugIns.ItemMarket.MarketItemSnapshot"/>, and DB-first atomic swap with rollback.</summary>
[TestFixture]
internal sealed class Batch20VaultP0Tests
{
    /// <summary>When VIP expires or DefaultVaultCount drops while page 3 is open, switching to page 1 saves Item C to page 3 and preserves Item B on page 2 and Item A on page 1.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task VipExpiryDoesNotOverwritePage2WhenSwitchingFromPage3ToPage1Async()
    {
        var world = new PlayerWorld();
        world.StoredValues.Add((Stats.IsVip, 1));
        var itemDef = CreateRichItemDefinition(world, out _, out _, out _, out _);
        var store = new TrackingStateStore();
        var cfg = new MultiVaultConfiguration
        {
            Enabled = true,
            DefaultVaultCount = 2,
            VipExtraVaults = 1,
            MaxVaultsPerAccount = 5,
            PurchaseExtraVaultCost = 0,
        };
        var plugIn = new MultiVaultPlugIn { Configuration = cfg, StateStore = store };
        world.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(plugIn);

        var (player, _) = await world.EnterAsync().ConfigureAwait(false);
        try
        {
            player.Account!.LoginName = "vaultp0";
            player.Attributes![Stats.IsVip] = 1;
            player.OpenVault();

            // Put Item A (level 1) on page 1 (index 0).
            AddSimpleItem(player, itemDef, slot: 0, level: 1, durability: 11);

            // Switch to page 2 (index 1) and put Item B (level 2).
            await plugIn.HandleCommandAsync(player, "2").ConfigureAwait(false);
            AddSimpleItem(player, itemDef, slot: 1, level: 2, durability: 22);

            // Switch to page 3 (index 2) and put Item C (level 3).
            Assert.That(plugIn.GetUnlockedCount(player), Is.EqualTo(3));
            await plugIn.HandleCommandAsync(player, "3").ConfigureAwait(false);
            AddSimpleItem(player, itemDef, slot: 2, level: 3, durability: 33);

            // Simulate VIP expiry AND lowered unlocked count (now only pages 1 and 2 are unlocked).
            player.Attributes[Stats.IsVip] = 0;
            Assert.That(plugIn.GetUnlockedCount(player), Is.EqualTo(2));

            // Attempting to target locked page 3 is rejected without touching any page.
            await plugIn.HandleCommandAsync(player, "3").ConfigureAwait(false);
            Assert.That(player.Account.Vault!.Items.Single().Level, Is.EqualTo((byte)3));

            // Switch from active page 3 (index 2) to page 1 (index 0).
            await plugIn.HandleCommandAsync(player, "1").ConfigureAwait(false);

            var meta = store.Read<MultiVaultPlugIn.MultiVaultState>(cfg.FileName, MultiVaultPlugIn.SectionKey)!.Accounts["vaultp0"];
            var page1Storage = await player.PersistenceContext.GetByIdAsync<ItemStorage>(meta.StorageIds[0]).ConfigureAwait(false);
            var page2Storage = await player.PersistenceContext.GetByIdAsync<ItemStorage>(meta.StorageIds[1]).ConfigureAwait(false);
            var page3Storage = await player.PersistenceContext.GetByIdAsync<ItemStorage>(meta.StorageIds[2]).ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(meta.ActivePage, Is.EqualTo(0));
                Assert.That(meta.Pages, Is.Empty, "No item data should ever be written to sidecar Pages.");
                Assert.That(meta.UnconfirmedPages, Is.Empty, "UnconfirmedPages must be cleared after DB commit.");
                Assert.That(meta.StorageIds.Values.Distinct().Count(), Is.EqualTo(3), "Each page must have its own distinct DB ItemStorage row.");
                Assert.That(player.Account.Vault, Is.SameAs(page1Storage));
                Assert.That(player.Account.Vault.Items.Select(i => i.Level), Is.EqualTo(new byte[] { 1 }), "Page 1 must restore Item A.");
                Assert.That(page2Storage!.Items.Select(i => i.Level), Is.EqualTo(new byte[] { 2 }), "Page 2 must still contain Item B.");
                Assert.That(page3Storage!.Items.Select(i => i.Level), Is.EqualTo(new byte[] { 3 }), "Page 3 must still contain Item C.");
            });

            // Re-enabling VIP and returning to page 3 restores Item C cleanly with zero loss.
            player.Attributes[Stats.IsVip] = 1;
            await plugIn.HandleCommandAsync(player, "3").ConfigureAwait(false);
            Assert.That(player.Account.Vault.Items.Single().Level, Is.EqualTo((byte)3));
            Assert.That(player.Account.Vault.Items.Single().Durability, Is.EqualTo(33));
        }
        finally
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Full item fidelity (Ancient set, PetExperience, PentagramElement, PentagramErrtels, Serial, Skill, Luck, Excellent, Harmony, Sockets, Durability, ExpiresAtUtc, StorePrice, IsBound) survives vault page switches and reload.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task FullItemFidelityRoundTripsAcrossPageSwitchAndReloadAsync()
    {
        var world = new PlayerWorld();
        var itemDef = CreateRichItemDefinition(world, out var luckOpt, out var excOpt, out var harmonyOpt, out var setItem);
        var store = new TrackingStateStore();
        var cfg = new MultiVaultConfiguration { Enabled = true, DefaultVaultCount = 2, MaxVaultsPerAccount = 5 };
        var plugIn = new MultiVaultPlugIn { Configuration = cfg, StateStore = store };
        world.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(plugIn);

        var (player, _) = await world.EnterAsync().ConfigureAwait(false);
        try
        {
            player.Account!.LoginName = "fidelity";
            player.OpenVault();

            var serial = Guid.NewGuid();
            var expiry = new DateTime(2027, 6, 15, 12, 30, 0, DateTimeKind.Utc);
            var item = player.PersistenceContext.CreateNew<Item>();
            item.Definition = itemDef;
            item.ItemSlot = 5;
            item.Level = 13;
            item.Durability = 42;
            item.HasSkill = true;
            item.SocketCount = 3;
            item.PetExperience = 98765;
            item.Serial = serial;
            item.ExpiresAtUtc = expiry;
            item.PentagramElement = 4;
            item.PentagramErrtels = "errtel-1:5,errtel-2:7";
            item.StorePrice = 123456;
            item.ItemSetGroups.Add(setItem);

            AddOptionLink(player, item, luckOpt, level: 1, index: 0);
            AddOptionLink(player, item, excOpt, level: 2, index: 1);
            AddOptionLink(player, item, harmonyOpt, level: 3, index: 2);
            GiftItemRegistry.Instance.Bind(item);
            player.Account.Vault!.Items.Add(item);

            // Switch 1 -> 2 -> reload -> 1.
            await plugIn.HandleCommandAsync(player, "2").ConfigureAwait(false);
            Assert.That(player.Account.Vault.Items, Is.Empty);

            var reloaded = new MultiVaultPlugIn { Configuration = cfg, StateStore = store };
            await reloaded.HandleCommandAsync(player, "1").ConfigureAwait(false);

            var restored = player.Account.Vault.Items.Single();
            Assert.Multiple(() =>
            {
                Assert.That(restored.ItemSlot, Is.EqualTo((byte)5));
                Assert.That(restored.Level, Is.EqualTo((byte)13));
                Assert.That(restored.Durability, Is.EqualTo(42));
                Assert.That(restored.HasSkill, Is.True);
                Assert.That(restored.SocketCount, Is.EqualTo(3));
                Assert.That(restored.PetExperience, Is.EqualTo(98765));
                Assert.That(restored.Serial, Is.EqualTo(serial));
                Assert.That(restored.ExpiresAtUtc, Is.EqualTo(expiry));
                Assert.That(restored.PentagramElement, Is.EqualTo((byte)4));
                Assert.That(restored.PentagramErrtels, Is.EqualTo("errtel-1:5,errtel-2:7"));
                Assert.That(restored.StorePrice, Is.EqualTo(123456));
                Assert.That(player.GameContext.Restrictions.IsBound(restored), Is.True);
                Assert.That(restored.ItemSetGroups.Single().AncientSetDiscriminator, Is.EqualTo(2));
                Assert.That(restored.ItemOptions.Any(o => o.ItemOption?.OptionType?.Id == ItemOptionTypes.Luck.Id), Is.True);
                Assert.That(restored.ItemOptions.Any(o => o.ItemOption?.OptionType?.Id == ItemOptionTypes.Excellent.Id), Is.True);
                Assert.That(restored.ItemOptions.Any(o => o.ItemOption?.OptionType?.Id == ItemOptionTypes.HarmonyOption.Id), Is.True);
            });
        }
        finally
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Refuses vault page switches with zero mutations when <see cref="Player.SavesDisabled"/> is set.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SavesDisabledRefusesSwitchWithoutMutationAsync()
    {
        var world = new PlayerWorld();
        world.StoredValues.Add((Stats.IsVip, 1));
        var itemDef = CreateRichItemDefinition(world, out _, out _, out _, out _);
        var store = new TrackingStateStore();
        var cfg = new MultiVaultConfiguration { Enabled = true, DefaultVaultCount = 2, MaxVaultsPerAccount = 5 };
        var plugIn = new MultiVaultPlugIn { Configuration = cfg, StateStore = store };
        world.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(plugIn);

        var (player, _) = await world.EnterAsync().ConfigureAwait(false);
        try
        {
            player.Account!.LoginName = "disabledsave";
            player.OpenVault();
            AddSimpleItem(player, itemDef, slot: 0, level: 7, durability: 20);
            SetSavesDisabled(player, true);

            await plugIn.HandleCommandAsync(player, "2").ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That(store.UpdateCount, Is.EqualTo(0), "State store must not be written when SavesDisabled is true.");
                Assert.That(player.Account.Vault!.Items.Single().Level, Is.EqualTo((byte)7), "Active vault item must remain untouched.");
            });
        }
        finally
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>When DB SaveProgressAsync returns false or throws, MultiVault rolls back the in-memory vault and leaves the page store untouched (zero duplication).</summary>
    /// <param name="throwOnSave">Whether the store callback throws instead of returning <c>false</c>.</param>
    /// <returns>The task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task FailedDbSaveRollsBackVaultAndNeverWritesPageStoreAsync(bool throwOnSave)
    {
        var world = new PlayerWorld();
        world.StoredValues.Add((Stats.IsVip, 1));
        var itemDef = CreateRichItemDefinition(world, out _, out _, out _, out _);
        var store = new TrackingStateStore();
        var cfg = new MultiVaultConfiguration { Enabled = true, DefaultVaultCount = 2, MaxVaultsPerAccount = 5 };
        var plugIn = new MultiVaultPlugIn { Configuration = cfg, StateStore = store };
        world.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(plugIn);

        var (player, _) = await world.EnterAsync().ConfigureAwait(false);
        try
        {
            player.Account!.LoginName = "dbsavefail";
            player.OpenVault();

            // Seed page 2 with a distinct item (level 9) so we verify target page is untouched too.
            store.Update<MultiVaultPlugIn.MultiVaultState>(cfg.FileName, MultiVaultPlugIn.SectionKey, _ =>
            {
                var state = new MultiVaultPlugIn.MultiVaultState();
                state.Accounts["dbsavefail"] = new MultiVaultPlugIn.AccountVaultMeta
                {
                    ActivePage = 0,
                    Pages =
                    {
                        [1] =
                        [
                            new MultiVaultPlugIn.StoredVaultItem
                            {
                                ItemSlot = 1,
                                Group = itemDef.Group,
                                Number = itemDef.Number,
                                DefinitionId = itemDef.Id,
                                Level = 9,
                                Durability = 30,
                            },
                        ],
                    },
                };
                return state;
            });
            store.ResetCounts();

            var serial = Guid.NewGuid();
            var outgoing = player.PersistenceContext.CreateNew<Item>();
            outgoing.Definition = itemDef;
            outgoing.ItemSlot = 0;
            outgoing.Level = 4;
            outgoing.Durability = 18;
            outgoing.Serial = serial;
            outgoing.PetExperience = 555;
            GiftItemRegistry.Instance.Bind(outgoing);
            player.Account.Vault!.Items.Add(outgoing);

            SetPersistenceStore(player, () => throwOnSave
                ? throw new InvalidOperationException("Simulated DB failure.")
                : ValueTask.FromResult<bool?>(false));

            await plugIn.HandleCommandAsync(player, "2").ConfigureAwait(false);

            var meta = store.Read<MultiVaultPlugIn.MultiVaultState>(cfg.FileName, MultiVaultPlugIn.SectionKey)!.Accounts["dbsavefail"];
            var activeItem = player.Account.Vault.Items.Single();
            Assert.Multiple(() =>
            {
                Assert.That(meta.ActivePage, Is.EqualTo(0), "Stored ActivePage must stay at 0.");
                Assert.That(meta.UnconfirmedPages, Is.Empty, "UnconfirmedPages must be cleared after rollback.");
                Assert.That(meta.Pages.ContainsKey(0), Is.False, "Failed outgoing item must not be duplicated into page 0 file.");
                Assert.That(meta.Pages[1].Single().Level, Is.EqualTo((byte)9), "Target page 2 must remain intact.");
                Assert.That(activeItem.Level, Is.EqualTo((byte)4), "Active vault must roll back to original item.");
                Assert.That(activeItem.Serial, Is.EqualTo(serial), "Rolled-back item must retain its serial.");
                Assert.That(activeItem.PetExperience, Is.EqualTo(555), "Rolled-back item must retain pet experience.");
                Assert.That(player.GameContext.Restrictions.IsBound(activeItem), Is.True, "Rolled-back item must retain bound flag.");
            });
        }
        finally
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    private static Model.ItemDefinition CreateRichItemDefinition(
        PlayerWorld world,
        out Model.IncreasableItemOption luckOpt,
        out Model.IncreasableItemOption excOpt,
        out Model.IncreasableItemOption harmonyOpt,
        out Model.ItemOfItemSet setItem)
    {
        luckOpt = ModelBuilder.Option(ItemOptionTypes.Luck);
        excOpt = ModelBuilder.Option(ItemOptionTypes.Excellent);
        excOpt.Number = 1;
        harmonyOpt = ModelBuilder.Option(ItemOptionTypes.HarmonyOption);
        harmonyOpt.Number = 2;

        var def = new Model.ItemDefinition
        {
            Id = Guid.NewGuid(),
            Group = 0,
            Number = 19,
            Name = "Test Blade",
            Width = 1,
            Height = 3,
            Durability = 50,
            IsActive = true,
        };

        var optDef = new Model.ItemOptionDefinition { Id = Guid.NewGuid() };
        optDef.PossibleOptions.Add(luckOpt);
        optDef.PossibleOptions.Add(excOpt);
        optDef.PossibleOptions.Add(harmonyOpt);
        def.PossibleItemOptions.Add(optDef);

        var setGroup = new Model.ItemSetGroup { Id = Guid.NewGuid(), Name = "Test Ancient Set" };
        setItem = new Model.ItemOfItemSet
        {
            Id = Guid.NewGuid(),
            AncientSetDiscriminator = 2,
            ItemDefinition = def,
            ItemSetGroup = setGroup,
        };
        setGroup.Items.Add(setItem);
        def.PossibleItemSetGroups.Add(setGroup);

        world.Configuration.Items.Add(def);
        return def;
    }

    private static void AddSimpleItem(Player player, Model.ItemDefinition def, byte slot, byte level, double durability)
    {
        var item = player.PersistenceContext.CreateNew<Item>();
        item.Definition = def;
        item.ItemSlot = slot;
        item.Level = level;
        item.Durability = durability;
        player.Account!.Vault!.Items.Add(item);
    }

    private static void AddOptionLink(Player player, Item item, Model.IncreasableItemOption opt, int level, int index)
    {
        var link = player.PersistenceContext.CreateNew<ItemOptionLink>();
        link.ItemOption = opt;
        link.Level = level;
        link.Index = index;
        item.ItemOptions.Add(link);
    }

    private static void SetSavesDisabled(Player player, bool disabled)
    {
        var persistence = typeof(Player).GetField("_persistence", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(player)!;
        var blocked = typeof(PlayerPersistence).GetField("_isBlocked", BindingFlags.Instance | BindingFlags.NonPublic)!;
        blocked.SetValue(persistence, disabled ? 1 : 0);
    }

    private static void SetPersistenceStore(Player player, Func<ValueTask<bool?>> storeCallback)
    {
        var persistence = typeof(Player).GetField("_persistence", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(player)!;
        var storeProp = typeof(PlayerPersistence).GetProperty("Store", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;
        storeProp.SetValue(persistence, storeCallback);
    }

    private sealed class TrackingStateStore : IHnmoStateStore
    {
        private readonly Dictionary<string, string> _data = new(StringComparer.OrdinalIgnoreCase);

        public int UpdateCount { get; private set; }

        public void ResetCounts() => this.UpdateCount = 0;

        public T? Read<T>(string? fileName, string sectionKey)
            where T : class
            => this._data.TryGetValue($"{fileName}::{sectionKey}", out var json)
                ? JsonSerializer.Deserialize<T>(json)
                : null;

        public T Update<T>(string? fileName, string sectionKey, Func<T?, T> mutator)
            where T : class
        {
            this.UpdateCount++;
            var current = this.Read<T>(fileName, sectionKey);
            var next = mutator(current);
            this._data[$"{fileName}::{sectionKey}"] = JsonSerializer.Serialize(next);
            return next;
        }
    }
}
