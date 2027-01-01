// <copyright file="Batch65EventBagTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Text.Json;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.EventBag;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.ItemMarket;
using HNMO.GameLogic.Seasons;
using HNMO.GameLogic.Tests.Actions;

/// <summary>Tests for Topic 1 of Batch #65: 32-slot event bag storage.</summary>
[TestFixture]
internal sealed class Batch65EventBagTests : ActionTestBase
{
    /// <summary>Default off, Season 9 only by default, and host can lift the Season 9 restriction.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DefaultsOffAndSeasonNineOnlyUntilHostLiftsAsync()
    {
        var store = new MemoryStateStore();
        var service = new EventBagService(store);
        var def = this.CreateGem();
        await this.AddAsync(Bag, def, 1).ConfigureAwait(false);
        var now = this.World.Clock.UtcNow;

        Assert.That(service.Configuration.Enabled, Is.False);
        Assert.That(service.Configuration.RestrictToSeasonNine, Is.True);
        Assert.That((await service.DepositAsync(this.Player, Bag, null, "drop", now).ConfigureAwait(false)).ErrorCode, Is.EqualTo("disabled"));

        service.Configuration.Enabled = true;
        this.World.Realm = RealmKind.SeasonSix;
        Assert.That((await service.DepositAsync(this.Player, Bag, null, "drop", now).ConfigureAwait(false)).ErrorCode, Is.EqualTo("seasonRestricted"));

        service.Configuration.RestrictToSeasonNine = false;
        Assert.That((await service.DepositAsync(this.Player, Bag, 5, "drop", now).ConfigureAwait(false)).Ok, Is.True);
    }

    /// <summary>Deposit/withdraw preserves exact serial even after host turns switch off; missing options/definition and corrupt rows fail closed.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RoundTripPreservesSerialEvenWhenDisabledAndFailsClosedAsync()
    {
        var store = new MemoryStateStore();
        var service = new EventBagService(store, new EventBagConfiguration { Enabled = true, RestrictToSeasonNine = false });
        var def = this.CreateGem();
        var originalSerial = Guid.NewGuid();
        var item = await this.AddAsync(Bag, def, 2).ConfigureAwait(false);
        item.Serial = originalSerial;
        var now = this.World.Clock.UtcNow;

        var dep = await service.DepositAsync(this.Player, Bag, 0, "event", now).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(dep.Ok, Is.True);
            Assert.That(dep.Entries, Has.Count.EqualTo(1));
            Assert.That(this.Player.Inventory!.GetItem(Bag), Is.Null);
        });

        // Turn switch off — withdraw MUST still succeed so items are never stranded.
        service.Configuration.Enabled = false;
        var wd = await service.WithdrawAsync(this.Player, 0, now).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(wd.Ok, Is.True);
            Assert.That(wd.Entries, Is.Empty);
            Assert.That(this.Player.Inventory!.Items.Single(i => i.Definition == def).Serial, Is.EqualTo(originalSerial));
        });

        // Corrupt row blocks deposit fail-closed.
        var key = $"{SeasonRegistry.ToFeatureSeasonKey(this.World.Realm)}:{this.Player.SelectedCharacter!.Id:N}";
        store.Update<EventBagState>(service.Configuration.FileName, EventBagService.SectionKey, _ => new EventBagState
        {
            BagsByCharacter =
            {
                [key] = [new EventBagEntry { Slot = 3, ItemJson = "{broken", IsCorrupt = false }],
            },
        });
        service.Configuration.Enabled = true;
        Assert.That((await service.DepositAsync(this.Player, Bag, null, "drop", now).ConfigureAwait(false)).ErrorCode, Is.EqualTo("corruptRow"));

        // Missing option part fails closed on withdraw without touching the stored entry.
        var withMissingOpt = new MarketItemSnapshot
        {
            Group = def.Group,
            Number = def.Number,
            Durability = 1,
            Options = [new MarketItemSnapshot.MarketItemOptionSnapshot { OptionId = Guid.NewGuid(), OptionTypeId = Guid.NewGuid(), Number = 99 }],
        };
        store.Update<EventBagState>(service.Configuration.FileName, EventBagService.SectionKey, _ => new EventBagState
        {
            BagsByCharacter =
            {
                [key] = [new EventBagEntry { Slot = 4, ItemJson = JsonSerializer.Serialize(withMissingOpt), OperationId = Guid.NewGuid() }],
            },
        });
        var miss = await service.WithdrawAsync(this.Player, 4, now).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(miss.Ok, Is.False);
            Assert.That(miss.ErrorCode, Is.EqualTo("missingOptions"));
            Assert.That(miss.Entries, Has.Count.EqualTo(1));
        });
    }

    /// <summary>Uncertain save re-checks receipt: confirmed absent on withdraw rolls back, still unknown disconnects without saving.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task UncertainSaveRechecksReceiptAndDisconnectsWhenUnknownAsync()
    {
        var store = new MemoryStateStore();
        var service = new EventBagService(store, new EventBagConfiguration { Enabled = true, RestrictToSeasonNine = false });
        var def = this.CreateGem();
        var key = $"{SeasonRegistry.ToFeatureSeasonKey(this.World.Realm)}:{this.Player.SelectedCharacter!.Id:N}";
        var snap = new MarketItemSnapshot { Group = def.Group, Number = def.Number, Durability = 1, Serial = Guid.NewGuid() };
        store.Update<EventBagState>(service.Configuration.FileName, EventBagService.SectionKey, _ => new EventBagState
        {
            BagsByCharacter =
            {
                [key] = [new EventBagEntry { Slot = 1, ItemJson = JsonSerializer.Serialize(snap), OperationId = Guid.NewGuid() }],
            },
        });

        // Confirmed absent on withdraw rolls back cleanly without removing stored entry.
        service.SaveWithReceipt = (_, _) => new(EventBagSaveOutcome.Unknown);
        service.VerifyReceiptFromFreshRead = (_, _) => new(EventBagSaveOutcome.Failed);
        var rolled = await service.WithdrawAsync(this.Player, 1, this.World.Clock.UtcNow).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(rolled.Ok, Is.False);
            Assert.That(rolled.ErrorCode, Is.EqualTo("saveFailed"));
            Assert.That(rolled.Entries, Has.Count.EqualTo(1));
            Assert.That(this.Player.Inventory!.Items.Any(i => i.Definition == def), Is.False);
        });

        // Still unknown disconnects without saving.
        service.VerifyReceiptFromFreshRead = (_, _) => new(EventBagSaveOutcome.Unknown);
        var unknown = await service.WithdrawAsync(this.Player, 1, this.World.Clock.UtcNow).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(unknown.Ok, Is.False);
            Assert.That(unknown.ErrorCode, Is.EqualTo("saveUnknown"));
            Assert.That(this.Player.SavesDisabled, Is.True);
        });
    }

    private ItemDefinition CreateGem()
    {
        var def = this.Kind();
        def.Group = 14;
        def.Number = 13;
        def.Name = "Jewel of Bless";
        def.Durability = 1;
        def.IsActive = true;
        this.World.Configuration.Items.Add(def);
        return def;
    }

    private sealed class MemoryStateStore : IHnmoStateStore
    {
        private readonly Dictionary<string, string> _sections = new(StringComparer.OrdinalIgnoreCase);

        public T? Read<T>(string? fileName, string sectionKey)
            where T : class
            => this._sections.TryGetValue($"{fileName}|{sectionKey}", out var json) ? JsonSerializer.Deserialize<T>(json) : null;

        public T Update<T>(string? fileName, string sectionKey, Func<T?, T> update)
            where T : class
        {
            var next = update(this.Read<T>(fileName, sectionKey));
            this._sections[$"{fileName}|{sectionKey}"] = JsonSerializer.Serialize(next);
            return next;
        }
    }
}
