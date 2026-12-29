// <copyright file="Batch18MultiVaultTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Text.Json;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.MultiVault;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Players;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Verifies real per-page item storage, option/durability fidelity, reload persistence, and safety guards in <see cref="MultiVaultPlugIn"/>.</summary>
[TestFixture]
internal sealed class Batch18MultiVaultTests
{
    /// <summary>Switching 0 -> 1 -> 0 -> 1 isolates items per page, preserves full options/durability/level/skill/expiry, and survives plugin reload.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MultiVaultSwitchesAndPersistsPagesWithFullItemFidelityAsync()
    {
        var world = new PlayerWorld();
        var luckType = ModelBuilder.Option(ItemOptionTypes.Luck);
        var swordDef = new Model.ItemDefinition
        {
            Id = Guid.NewGuid(),
            Group = 0,
            Number = 5,
            Name = "Blade",
            Width = 1,
            Height = 3,
            Durability = 39,
            IsActive = true,
        };
        var optDef = new Model.ItemOptionDefinition { Id = Guid.NewGuid() };
        optDef.PossibleOptions.Add(luckType);
        swordDef.PossibleItemOptions.Add(optDef);
        world.Configuration.Items.Add(swordDef);

        var store = new MemoryStateStore();
        var cfg = new MultiVaultConfiguration { Enabled = true, DefaultVaultCount = 2, MaxVaultsPerAccount = 5, PurchaseExtraVaultCost = 0 };
        var plugIn = new MultiVaultPlugIn { Configuration = cfg, StateStore = store };
        world.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(plugIn);

        var (player, _) = await world.EnterAsync().ConfigureAwait(false);
        try
        {
            player.OpenVault();
            var page0Item = player.PersistenceContext.CreateNew<Item>();
            page0Item.Definition = swordDef;
            page0Item.ItemSlot = 0;
            page0Item.Level = 1;
            page0Item.Durability = 30;
            player.Account!.Vault!.Items.Add(page0Item);

            // Switch 0 -> 1: page 0 item is stored away and page 1 starts empty.
            await plugIn.HandleCommandAsync(player, "2").ConfigureAwait(false);
            Assert.That(player.Account.Vault.Items, Is.Empty);

            // Place a rich item on page 1.
            var expiry = world.Clock.UtcNow.AddHours(6);
            var page1Item = player.PersistenceContext.CreateNew<Item>();
            page1Item.Definition = swordDef;
            page1Item.ItemSlot = 4;
            page1Item.Level = 9;
            page1Item.Durability = 27;
            page1Item.HasSkill = true;
            page1Item.ExpiresAtUtc = expiry;
            var link = player.PersistenceContext.CreateNew<ItemOptionLink>();
            link.ItemOption = luckType;
            link.Level = 1;
            page1Item.ItemOptions.Add(link);
            player.Account.Vault.Items.Add(page1Item);

            // Switch 1 -> 0: page 1 item is hidden, page 0 item returns.
            await plugIn.HandleCommandAsync(player, "1").ConfigureAwait(false);
            Assert.That(player.Account.Vault.Items.Select(x => x.Level), Is.EqualTo(new byte[] { 1 }));

            // Simulate plugin reload backed by the same state store, then switch 0 -> 1.
            var reloaded = new MultiVaultPlugIn { Configuration = cfg, StateStore = store };
            await reloaded.HandleCommandAsync(player, "2").ConfigureAwait(false);
            var restored = player.Account.Vault.Items.Single();
            Assert.Multiple(() =>
            {
                Assert.That(restored.ItemSlot, Is.EqualTo((byte)4));
                Assert.That(restored.Level, Is.EqualTo((byte)9));
                Assert.That(restored.Durability, Is.EqualTo(27));
                Assert.That(restored.HasSkill, Is.True);
                Assert.That(restored.ExpiresAtUtc, Is.EqualTo(expiry));
                Assert.That(restored.ItemOptions.Any(x => x.ItemOption?.OptionType?.Id == ItemOptionTypes.Luck.Id), Is.True);
            });

            // Offered items block switching pages.
            player.BackupInventory = new BackupItemStorage(player.Inventory!);
            try
            {
                await reloaded.HandleCommandAsync(player, "1").ConfigureAwait(false);
                Assert.That(player.Account.Vault.Items.Single().Level, Is.EqualTo((byte)9));
            }
            finally
            {
                player.BackupInventory = null;
            }
        }
        finally
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    private sealed class MemoryStateStore : IHnmoStateStore
    {
        private readonly Dictionary<string, string> _data = new(StringComparer.OrdinalIgnoreCase);

        public T? Read<T>(string? fileName, string sectionKey)
            where T : class
            => this._data.TryGetValue($"{fileName}::{sectionKey}", out var json)
                ? JsonSerializer.Deserialize<T>(json)
                : null;

        public T Update<T>(string? fileName, string sectionKey, Func<T?, T> mutator)
            where T : class
        {
            var current = this.Read<T>(fileName, sectionKey);
            var next = mutator(current);
            this._data[$"{fileName}::{sectionKey}"] = JsonSerializer.Serialize(next);
            return next;
        }
    }
}
