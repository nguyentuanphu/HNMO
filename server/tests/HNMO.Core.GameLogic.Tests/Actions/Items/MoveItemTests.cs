// <copyright file="MoveItemTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Actions.Items;

using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Threading;
using HNMO.AttributeSystem;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlayerActions.Trade;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Views.Trade;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for moving items. The names in brackets are those of the vectors.</summary>
[TestFixture]
internal class MoveItemTests : ActionTestBase
{
    /// <summary>Forgets the plug-in.</summary>
    [SetUp]
    public void SetUp() => MovePlugIn.OnMoving = null;

    /// <summary>An item gets another slot of the bag.</summary>
    [Test]
    public async Task InsideOfTheBagAsync()
    {
        var item = await this.AddAsync(Bag).ConfigureAwait(false);
        await this.MoveAsync(Bag, 20).ConfigureAwait(false);
        this.AssertLog("moved to Inventory 20");
        Assert.That((item.ItemSlot, this.Player.Inventory!.GetItem(20), this.Player.Inventory.GetItem(Bag)), Is.EqualTo(((byte)20, (Item)item, (Item?)null)));
        await this.MoveAsync(Bag, 21).ConfigureAwait(false);
        this.AssertLog("not moved, nothing there");
    }

    /// <summary>An item which covers its own target can be moved by one slot, but not over the border or onto something else.</summary>
    /// <param name="target">The new slot.</param>
    /// <param name="isMoved">Whether it's possible.</param>
    [TestCase(13, true)]
    [TestCase(20, true)]
    [TestCase(19, false)]
    [TestCase(24, false)]
    [TestCase(200, false)]
    public async Task PlaceAsync(byte target, bool isMoved)
    {
        var big = this.Kind();
        (big.Width, big.Height) = (2, 2);
        var item = await this.AddAsync(Bag, big).ConfigureAwait(false);
        await this.AddAsync(33).ConfigureAwait(false);
        await this.MoveAsync(Bag, target).ConfigureAwait(false);
        this.AssertLog(isMoved ? $"moved to Inventory {target}" : "not moved");
        Assert.That((item.ItemSlot, this.Player.Inventory!.GetItem(item.ItemSlot)), Is.EqualTo((isMoved ? target : Bag, (Item)item)));
    }

    /// <summary>A weapon for both hands can't be taken while there's a shield in the other hand (ITEM-MOVE-001).</summary>
    [Test]
    public async Task TwoHandsAsync()
    {
        var weapon = this.Kind(0, 1);
        (weapon.Width, weapon.Height) = (2, 4);
        var item = await this.AddAsync(Bag, weapon).ConfigureAwait(false);
        await this.AddAsync(1, this.Kind(1)).ConfigureAwait(false);
        await this.MoveAsync(Bag, 0).ConfigureAwait(false);
        this.AssertLog("not moved");
        Assert.That(item.ItemSlot, Is.EqualTo(Bag));
    }

    /// <summary>The map needs wings, so they can't be taken off (ITEM-MOVE-002).</summary>
    /// <param name="isNeeded">Whether the map needs them.</param>
    [Test]
    public async Task MapRequirementAsync([Values] bool isNeeded)
    {
        var wings = this.Kind(7);
        wings.BasePowerUpAttributes.Add(ModelBuilder.BaseValue(Stats.CanFly, 1));
        var item = await this.AddAsync(7, wings).ConfigureAwait(false);
        if (isNeeded)
        {
            this.World.FirstMap.Definition.MapRequirements.Add(ModelBuilder.Requirement(Stats.CanFly, 1));
        }

        await this.MoveAsync(7, 20).ConfigureAwait(false);
        this.AssertLog(isNeeded ? "not moved" : "moved to Inventory 20");
        Assert.That((item.ItemSlot, this.Player.Attributes![Stats.CanFly]), Is.EqualTo(isNeeded ? ((byte)7, 1f) : ((byte)20, 0f)));
    }

    /// <summary>Items are put on where they belong, by whom they are made for.</summary>
    /// <param name="problem">What is wrong.</param>
    /// <param name="isMoved">Whether it's put on.</param>
    /// <param name="isTold">Whether the player is told why not.</param>
    [TestCase("nothing", true, false)]
    [TestCase("slot", false, false)]
    [TestCase("occupied", false, false)]
    [TestCase("class", false, true)]
    [TestCase("strength", false, true)]
    [TestCase("health", false, true)]
    public async Task PutOnAsync(string problem, bool isMoved, bool isTold)
    {
        var helm = this.Kind(problem == "slot" ? 3 : 2);
        if (problem == "strength")
        {
            helm.Requirements.Add(ModelBuilder.Requirement(Stats.TotalStrength, 1));
        }

        // The character has exactly 50.
        helm.Requirements.Add(ModelBuilder.Requirement(Stats.CurrentHealth, problem == "health" ? 51 : 50));

        if (problem == "class")
        {
            helm.QualifiedCharacters.Clear();
        }

        var item = await this.AddAsync(Bag, helm).ConfigureAwait(false);
        if (problem == "occupied")
        {
            await this.AddAsync(2, this.Kind(2)).ConfigureAwait(false);
        }

        await this.MoveAsync(Bag, 2).ConfigureAwait(false);
        this.AssertLog(isMoved ? ["moved to Inventory 2"] : isTold ? ["not moved", $"BlueNormal: {PlayerMessage.YouCantWearThisItem}"] : ["not moved"]);
        Assert.That(item.ItemSlot, Is.EqualTo(isMoved ? 2 : Bag));
    }

    /// <summary>An item names the stat or the value for its calculation. Both are compared with the whole stat of the character.</summary>
    /// <remarks>The item needs 20 + 100 * 10 * 3 / 100, for energy with 4 instead of 3.</remarks>
    /// <param name="stat">The stat.</param>
    /// <param name="isOwnValue">Whether the item names the value for the calculation.</param>
    /// <param name="missing">How much the character is short of it.</param>
    [Test]
    public async Task StatRequirementAsync([Values(0, 1, 2, 3, 4)] int stat, [Values] bool isOwnValue, [Values(0, 1)] int missing)
    {
        var (whole, own, needed) = new[]
        {
            (Stats.TotalStrength, Stats.TotalStrengthRequirementValue, 50),
            (Stats.TotalAgility, Stats.TotalAgilityRequirementValue, 50),
            (Stats.TotalVitality, Stats.TotalVitalityRequirementValue, 50),
            (Stats.TotalEnergy, Stats.TotalEnergyRequirementValue, 60),
            (Stats.TotalLeadership, Stats.TotalLeadershipRequirementValue, 50),
        }[stat];
        var helm = this.Kind(2);
        helm.DropLevel = 10;
        helm.Requirements.Add(ModelBuilder.Requirement(isOwnValue ? own : whole, 100));
        this.Player.Attributes!.AddElement(new SimpleElement(needed - missing, AggregateType.AddRaw), whole);
        Assert.That(this.Player.Attributes[whole], Is.EqualTo(needed - missing));
        var item = await this.AddAsync(Bag, helm).ConfigureAwait(false);
        await this.MoveAsync(Bag, 2).ConfigureAwait(false);
        this.AssertLog(missing == 0 ? ["moved to Inventory 2"] : ["not moved", $"BlueNormal: {PlayerMessage.YouCantWearThisItem}"]);
        Assert.That(item.ItemSlot, Is.EqualTo(missing == 0 ? 2 : Bag));
    }

    /// <summary>Players nearby see what is put on and taken off.</summary>
    [Test]
    public async Task AppearanceAsync()
    {
        var (other, views) = await this.EnterAsync("B").ConfigureAwait(false);
        Thread.Sleep(30);
        views.TakeLog();
        await this.AddAsync(Bag, this.Kind(2)).ConfigureAwait(false);
        await this.MoveAsync(Bag, 2).ConfigureAwait(false);
        await this.MoveAsync(2, Bag).ConfigureAwait(false);
        await this.MoveAsync(Bag, 20).ConfigureAwait(false);
        var seen = new List<string>();
        Assert.That(() => Collect(views, seen).Count, Is.GreaterThanOrEqualTo(2).After(2000, 10));
        Assert.That(seen.Select(x => x[(x.IndexOf(' ', StringComparison.Ordinal) + 1)..]), Is.EqualTo(new[] { "wears thing 2", "takes off thing 2" }));
        await other.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>Twenty potions on 240 others leave five (ITEM-MOVE-STACK-001).</summary>
    [Test]
    public async Task PartialStackAsync()
    {
        var potion = this.Potion();
        var (source, target) = (await this.AddAsync(15, potion, 20).ConfigureAwait(false), await this.AddAsync(16, potion, 240).ConfigureAwait(false));
        await this.MoveAsync(15, 16).ConfigureAwait(false);
        this.AssertLog("not moved", "durability 5", "durability 255");
        Assert.That((source.Durability, target.Durability, source.ItemSlot), Is.EqualTo((5.0, 255.0, (byte)15)));
    }

    /// <summary>If all of them have space, the item is gone, also from the database.</summary>
    [Test]
    public async Task FullStackAsync()
    {
        var potion = this.Potion();
        var source = this.Player.PersistenceContext.CreateNew<Item>();
        (source.Definition, source.Durability) = (potion, 20);
        Assert.That(await this.Player.Inventory!.AddItemAsync(15, source).ConfigureAwait(false), Is.True);
        var target = await this.AddAsync(16, potion, 235).ConfigureAwait(false);
        await this.MoveAsync(15, 16).ConfigureAwait(false);
        this.AssertLog("removed 15", "durability 255");
        Assert.That((target.Durability, this.Player.Inventory.GetItem(15), this.Player.Inventory.Items.Count()), Is.EqualTo((255.0, (Item?)null, 1)));
        Assert.That(await this.Player.PersistenceContext.GetByIdAsync<Item>(((Model.Item)source).Id).ConfigureAwait(false), Is.Null);
    }

    /// <summary>Different items aren't put on each other.</summary>
    /// <param name="difference">The difference.</param>
    [TestCase("kind")]
    [TestCase("level")]
    [TestCase("option")]
    [TestCase("bound")]
    [TestCase("full")]
    [TestCase("single")]
    public async Task NoStackAsync(string difference)
    {
        var potion = this.Potion(difference == "single" ? (byte)1 : (byte)255);
        var source = await this.AddAsync(15, difference == "kind" ? this.Potion() : potion).ConfigureAwait(false);
        var target = await this.AddAsync(16, potion, difference == "full" ? 255 : 1).ConfigureAwait(false);
        switch (difference)
        {
            case "level":
                source.Level = 1;
                break;
            case "option":
                source.ItemOptions.Add(new Model.ItemOptionLink { Id = Guid.NewGuid(), ItemOption = ModelBuilder.Option(ItemOptionTypes.Option) });
                break;
            case "bound":
                this.Restrictions.Bound.Add(target);
                break;
        }

        await this.MoveAsync(15, 16).ConfigureAwait(false);
        this.AssertLog("not moved");
        Assert.That((source.Durability, this.Player.Inventory!.Items.Count()), Is.EqualTo((1.0, 2)));
    }

    /// <summary>Bound items, those with a harmony option and those which aren't made for it aren't sold in a store (ITEM-MOVE-BOUND-001).</summary>
    /// <param name="reason">Why not.</param>
    /// <param name="isMoved">Whether it's possible.</param>
    [TestCase("nothing", true)]
    [TestCase("bound", false)]
    [TestCase("harmony", false)]
    [TestCase("kind", false)]
    [TestCase("character", false)]
    public async Task PersonalStoreAsync(string reason, bool isMoved)
    {
        var kind = this.Kind();
        (kind.IsPersonalStoreSellable, kind.IsTradable, kind.IsBoundToCharacter) = (reason != "kind", false, reason == "character");
        var item = await this.AddAsync(Bag, kind).ConfigureAwait(false);
        if (reason == "harmony")
        {
            item.ItemOptions.Add(new Model.ItemOptionLink { Id = Guid.NewGuid(), ItemOption = ModelBuilder.Option(ItemOptionTypes.HarmonyOption) });
        }

        if (reason == "bound")
        {
            this.Restrictions.Bound.Add(item);
        }

        await this.MoveAsync(Bag, 20).ConfigureAwait(false);
        this.AssertLog("moved to Inventory 20");
        await this.MoveAsync(20, 204, to: Storages.PersonalStore).ConfigureAwait(false);
        var text = reason == "character" ? PlayerMessage.ItemIsBoundToInventoryOfCharacter : PlayerMessage.ItemCannotBeSoldInPersonalStore;
        this.AssertLog(isMoved ? ["moved to PersonalStore 204"] : ["not moved", $"BlueNormal: {text}"]);
        Assert.That(this.Player.ShopStorage!.Items.Count(), Is.EqualTo(isMoved ? 1 : 0));
        Assert.That(this.Player.SelectedCharacter!.Inventory!.Items, Has.Count.EqualTo(1));
    }

    /// <summary>Nothing changes in an open store, during a sale, or where the realm or a lock forbids it.</summary>
    /// <param name="reason">The reason.</param>
    /// <param name="expected">What is shown after the failure.</param>
    [TestCase("open", null)]
    [TestCase("sale", null)]
    [TestCase("realm", "BlueNormal: realm")]
    [TestCase("locked", "BlueNormal: locked")]
    public async Task ClosedStoreAsync(string reason, string? expected)
    {
        var kind = this.Kind();
        kind.IsPersonalStoreSellable = true;
        await this.AddAsync(Bag, kind).ConfigureAwait(false);
        await this.AddAsync(210, kind, storage: this.Player.ShopStorage).ConfigureAwait(false);
        switch (reason)
        {
            case "open":
                this.Player.ShopStorage!.StoreOpen = true;
                break;
            case "sale":
                this.Restrictions.Sales.UnionWith([204, 210]);
                break;
            case "realm":
                this.Restrictions.Refused.Add(RestrictedAction.Store);
                break;
            default:
                this.Restrictions.Locked.Add(RestrictedAction.Store);
                break;
        }

        string[] failure = expected is null ? ["not moved"] : ["not moved", expected];
        await this.MoveAsync(Bag, 204, to: Storages.PersonalStore).ConfigureAwait(false);
        this.AssertLog(failure);
        await this.MoveAsync(210, 20, Storages.PersonalStore).ConfigureAwait(false);
        this.AssertLog(reason == "locked" ? ["moved to Inventory 20"] : failure);
    }

    /// <summary>The vault is used at its keeper, and with its number.</summary>
    [Test]
    public async Task VaultAsync()
    {
        var item = await this.AddAsync(Bag, this.Storable()).ConfigureAwait(false);
        await this.MoveAsync(Bag, 5, to: Storages.Vault).ConfigureAwait(false);
        this.AssertLog("not moved");
        await this.TalkAsync(NpcWindow.VaultStorage).ConfigureAwait(false);
        await this.MoveAsync(Bag, 5, to: Storages.Vault).ConfigureAwait(false);
        this.AssertLog("moved to Vault 5");
        Assert.That((this.Player.Vault!.GetItem(5), this.Player.Account!.Vault!.Items.Single()), Is.EqualTo(((Item)item, (Item)item)));
        Assert.That(this.Player.SelectedCharacter!.Inventory!.Items, Is.Empty);
        this.Player.Account.VaultPassword = "x";
        await this.MoveAsync(5, Bag, Storages.Vault).ConfigureAwait(false);
        this.AssertLog("not moved", $"BlueNormal: {PlayerMessage.TheVaultIsLocked}");
        this.Player.Account.VaultPassword = string.Empty;
        await this.MoveAsync(5, Bag, Storages.Vault).ConfigureAwait(false);
        this.AssertLog("moved to Inventory 12");
    }

    /// <summary>Without its extension the vault has 15 rows, over whose border nothing goes (VAULT-EXTENDED-001, VAULT-HEIGHT-GUARD-001).</summary>
    /// <param name="slot">The slot.</param>
    /// <param name="size">The width and the height of the item.</param>
    /// <param name="isExtended">Whether the vault is extended.</param>
    /// <param name="isMoved">Whether it's possible.</param>
    [TestCase(119, 1, false, true)]
    [TestCase(120, 1, false, false)]
    [TestCase(112, 2, false, false)]
    [TestCase(104, 2, false, true)]
    [TestCase(120, 1, true, true)]
    [TestCase(239, 1, true, true)]
    [TestCase(240, 1, true, false)]
    public async Task BorderOfTheVaultAsync(byte slot, byte size, bool isExtended, bool isMoved)
    {
        this.Player.Account!.IsVaultExtended = isExtended;
        var kind = this.Storable();
        (kind.Width, kind.Height) = (size, size);
        await this.AddAsync(Bag, kind).ConfigureAwait(false);
        await this.TalkAsync(NpcWindow.VaultStorage).ConfigureAwait(false);
        await this.MoveAsync(Bag, slot, to: Storages.Vault).ConfigureAwait(false);
        this.AssertLog(isMoved ? $"moved to Vault {slot}" : "not moved");
        Assert.That(this.Player.Vault!.Items, Has.Count.EqualTo(isMoved ? 1 : 0));
    }

    /// <summary>Some items can't be stored, or not now.</summary>
    /// <param name="reason">Why not.</param>
    [TestCase("kind")]
    [TestCase("character")]
    [TestCase("realm")]
    public async Task RefusedVaultAsync(string reason)
    {
        var kind = this.Storable();
        (kind.IsStorable, kind.IsBoundToCharacter) = (reason != "kind", reason == "character");
        await this.AddAsync(Bag, kind).ConfigureAwait(false);
        await this.TalkAsync(NpcWindow.VaultStorage).ConfigureAwait(false);
        if (reason == "realm")
        {
            this.Restrictions.Refused.Add(RestrictedAction.Vault);
        }

        await this.MoveAsync(Bag, 5, to: Storages.Vault).ConfigureAwait(false);
        var text = reason switch
        {
            "kind" => PlayerMessage.ItemCannotBeStored,
            "character" => PlayerMessage.ItemIsBoundToInventoryOfCharacter,
            _ => "realm",
        };
        this.AssertLog("not moved", $"BlueNormal: {text}");
    }

    /// <summary>A lock of the account keeps what is in the vault, but more can be put into it.</summary>
    [Test]
    public async Task LockedVaultAsync()
    {
        await this.AddAsync(Bag, this.Storable()).ConfigureAwait(false);
        await this.TalkAsync(NpcWindow.VaultStorage).ConfigureAwait(false);
        this.Restrictions.Locked.Add(RestrictedAction.Vault);
        await this.MoveAsync(Bag, 5, to: Storages.Vault).ConfigureAwait(false);
        await this.MoveAsync(5, 6, Storages.Vault, Storages.Vault).ConfigureAwait(false);
        await this.MoveAsync(6, Bag, Storages.Vault).ConfigureAwait(false);
        this.AssertLog("moved to Vault 5", "moved to Vault 6", "not moved", "BlueNormal: locked");
    }

    /// <summary>While an NPC works on items, only its window is used. Without it nothing can be put there.</summary>
    [Test]
    public async Task ChaosMachineAsync()
    {
        await this.AddAsync(Bag).ConfigureAwait(false);
        await this.AddAsync(13).ConfigureAwait(false);
        await this.MoveAsync(Bag, 0, to: Storages.ChaosMachine).ConfigureAwait(false);
        this.AssertLog("not moved");
        await this.TalkAsync(NpcWindow.ChaosMachine).ConfigureAwait(false);
        await this.MoveAsync(Bag, 0, to: Storages.ChaosMachine).ConfigureAwait(false);
        await this.MoveAsync(13, 14).ConfigureAwait(false);
        await this.MoveAsync(0, 20, Storages.ChaosMachine).ConfigureAwait(false);
        await this.MoveAsync(13, 1, to: Storages.Trade).ConfigureAwait(false);
        this.AssertLog("moved to ChaosMachine 0", "not moved", "moved to Inventory 20", "not moved");
        this.Restrictions.Locked.Add(RestrictedAction.Craft);
        await this.MoveAsync(13, 1, to: Storages.ChaosMachine).ConfigureAwait(false);
        this.AssertLog("not moved", "BlueNormal: locked");
    }

    /// <summary>While the state before could come back, the last one of an item isn't put on others.</summary>
    [Test]
    public async Task StackWithBackupAsync()
    {
        var potion = this.Potion();
        await this.AddAsync(Bag, potion, 2).ConfigureAwait(false);
        await this.TalkAsync(NpcWindow.ChaosMachine).ConfigureAwait(false);
        await this.AddAsync(0, potion, 250, this.Player.TemporaryStorage).ConfigureAwait(false);
        await this.MoveAsync(Bag, 0, to: Storages.ChaosMachine).ConfigureAwait(false);
        this.AssertLog("not moved");
        Assert.That(this.Player.Inventory!.GetItem(Bag)!.Durability, Is.EqualTo(2));
    }

    /// <summary>The partner sees what is offered. Each change needs a new agreement.</summary>
    [Test]
    public async Task TradeAsync()
    {
        var (partner, views) = await this.EnterAsync("B").ConfigureAwait(false);
        var kind = this.Kind();
        kind.IsTradable = true;
        await this.AddAsync(Bag, kind).ConfigureAwait(false);
        var bound = await this.AddAsync(13, kind).ConfigureAwait(false);
        this.Restrictions.Bound.Add(bound);
        await new TradeRequestAction().RequestTradeAsync(this.Player, partner).ConfigureAwait(false);
        await new TradeAcceptAction().HandleTradeAcceptAsync(partner, true).ConfigureAwait(false);
        await new TradeButtonAction().TradeButtonChangedAsync(partner, TradeButtonState.Checked).ConfigureAwait(false);
        Thread.Sleep(50);
        this.Views.TakeLog();
        views.TakeLog();

        await this.MoveAsync(Bag, 3, to: Storages.Trade).ConfigureAwait(false);
        this.AssertLog("moved to Trade 3", "trade button Red");
        Assert.That(partner.PlayerState.CurrentState, Is.EqualTo(PlayerState.TradeOpened));
        await this.MoveAsync(3, 4, Storages.Trade, Storages.Trade).ConfigureAwait(false);
        await this.MoveAsync(4, 20, Storages.Trade).ConfigureAwait(false);
        await this.MoveAsync(13, 5, to: Storages.Trade).ConfigureAwait(false);
        this.AssertLog("moved to Trade 4", "trade button Red", "moved to Inventory 20", "trade button Red", "not moved", $"BlueNormal: {PlayerMessage.ItemCannotBeTraded}");
        Assert.That(() => views.Lines.Where(x => x.StartsWith("trade", StringComparison.Ordinal)).ToArray(), Is.EqualTo(new[] { "trade item 3 x1", "trade button Red", "trade no item 3", "trade item 4 x1", "trade button Red", "trade no item 4", "trade button Red" }).After(2000, 5));
        views.TakeLog();
        await new TradeCancelAction().CancelTradeAsync(this.Player).ConfigureAwait(false);
        await partner.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>A dead player, or one who is busy with something else, moves nothing.</summary>
    /// <param name="isDead">Whether it's dead.</param>
    [Test]
    public async Task ImpossibleAsync([Values] bool isDead)
    {
        await this.AddAsync(Bag).ConfigureAwait(false);
        if (isDead)
        {
            await this.Player.TakeHitAsync(new(new HitInfo(500, 0, default)), TestCombatant.Monster()).ConfigureAwait(false);
        }
        else
        {
            await this.Player.PlayerState.TryAdvanceToAsync(PlayerState.PartyRequest).ConfigureAwait(false);
        }

        Thread.Sleep(30);
        this.Views.TakeLog();
        await this.MoveAsync(Bag, 20).ConfigureAwait(false);
        Assert.That(() => this.Views.Lines.Where(x => x.Contains("moved", StringComparison.Ordinal)).ToArray(), Is.EqualTo(new[] { "not moved" }).After(2000, 5));
        this.Views.TakeLog();
    }

    /// <summary>A plug-in can prevent a move. Another one hears of it afterwards.</summary>
    /// <param name="isCancelled">Whether it's prevented.</param>
    [Test]
    public async Task PlugInsAsync([Values] bool isCancelled)
    {
        this.World.PlugInManager.RegisterPlugIn<IItemMovingPlugIn, MovePlugIn>();
        this.World.PlugInManager.RegisterPlugIn<IItemMovedPlugIn, MovePlugIn>();
        this.World.PlugInManager.RegisterPlugIn<IItemStackedPlugIn, MovePlugIn>();
        var calls = new List<string>();
        MovePlugIn.OnMoving = (text, args) =>
        {
            calls.Add(text);
            if (args is not null)
            {
                args.Cancel = isCancelled;
            }
        };
        var potion = this.Potion();
        await this.AddAsync(Bag, potion, 3).ConfigureAwait(false);
        await this.AddAsync(30, potion, 4).ConfigureAwait(false);
        await this.MoveAsync(Bag, 20).ConfigureAwait(false);
        this.AssertLog(isCancelled ? "not moved" : "moved to Inventory 20");
        Assert.That(calls, Is.EqualTo(isCancelled ? new[] { "moving 12 to Inventory 20" } : ["moving 12 to Inventory 20", "moved 20"]));
        calls.Clear();
        await this.MoveAsync(isCancelled ? Bag : (byte)20, 30).ConfigureAwait(false);
        Assert.That(calls, Is.EqualTo(new[] { "stacked 7" }));
    }

    /// <summary>Whatever is moved at the same time, every item is stored exactly once.</summary>
    /// <param name="seed">The seed of the moves.</param>
    [Test]
    public async Task ManyAtOnceAsync([Range(1, 10)] int seed)
    {
        var kind = this.Kind(2);
        kind.IsPersonalStoreSellable = true;
        var items = new List<Item>();
        for (byte i = 0; i < 6; i++)
        {
            items.Add(await this.AddAsync((byte)(Bag + i), kind).ConfigureAwait(false));
        }

        await Task.WhenAll(Enumerable.Range(0, 4).Select(x => Task.Run(async () =>
        {
            var random = new Random((seed * 10) + x);
            for (var i = 0; i < 100; i++)
            {
                var (from, to) = (Place(random), Place(random));
                await this.MoveAsync(from.Slot, to.Slot, from.Storage, to.Storage).ConfigureAwait(false);
            }
        }))).WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(false);
        var player = this.Player;
        Assert.That(player.SelectedCharacter!.Inventory!.Items, Is.EquivalentTo(items));
        Assert.That(player.Inventory!.Items.Concat(player.ShopStorage!.Items), Is.EquivalentTo(items));
        Assert.That(items, Has.All.Matches<Item>(x => (player.Inventory.GetItem(x.ItemSlot) ?? player.ShopStorage.GetItem(x.ItemSlot)) == x));

        static (byte Slot, Storages Storage) Place(Random random) => random.Next(4) switch
        {
            0 => (2, Storages.Inventory),
            1 => ((byte)random.Next(204, 210), Storages.PersonalStore),
            _ => ((byte)random.Next(Bag, Bag + 10), Storages.Inventory),
        };
    }

    private static List<string> Collect(PlayerViews views, List<string> seen)
    {
        seen.AddRange(views.TakeLog().Where(x => x.Contains(" thing ", StringComparison.Ordinal)));
        return seen;
    }

    private Task MoveAsync(byte fromSlot, byte toSlot, Storages from = Storages.Inventory, Storages to = Storages.Inventory)
        => new MoveItemAction().MoveItemAsync(this.Player, fromSlot, from, toSlot, to).AsTask();

    private Model.ItemDefinition Potion(byte amount = 255)
    {
        var result = this.Kind();
        result.Durability = amount;
        return result;
    }

    private Model.ItemDefinition Storable()
    {
        var result = this.Kind();
        result.IsStorable = true;
        return result;
    }

    private void AssertLog(params string[] expected)
    {
        var log = new List<string>();
        Assert.That(
            () =>
            {
                log.AddRange(this.Views.TakeLog());
                return log.Count;
            },
            Is.GreaterThanOrEqualTo(expected.Length).After(2000, 5));
        Assert.That(log, Is.EqualTo(expected));
    }

    [Guid("4E1F9C1B-7C0E-4C5B-8C53-0B2E5B8F6F13")]
    [PlugIn]
    private sealed class MovePlugIn : IItemMovingPlugIn, IItemMovedPlugIn, IItemStackedPlugIn
    {
        public static Action<string, CancelEventArgs?>? OnMoving { get; set; }

        public ValueTask ItemMovingAsync(Player player, Item item, Storages toStorage, byte toSlot, CancelEventArgs args)
        {
            OnMoving?.Invoke($"moving {item.ItemSlot} to {toStorage} {toSlot}", args);
            return default;
        }

        public ValueTask ItemMovedAsync(Player player, Item item)
        {
            OnMoving?.Invoke($"moved {item.ItemSlot}", null);
            return default;
        }

        public ValueTask ItemStackedAsync(Player player, Item source, Item target)
        {
            OnMoving?.Invoke($"stacked {target.Durability}", null);
            return default;
        }
    }
}
