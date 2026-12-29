// <copyright file="CashShopDeliveryTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.CashShop;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.CashShop;
using HNMO.Interfaces;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for taking products out of the storage.</summary>
[TestFixture]
internal class CashShopDeliveryTests : CashShopTestBase
{
    /// <summary>The item comes into the bag, and the entry is gone.</summary>
    [Test]
    public async Task ItemAsync()
    {
        var product = Product(10, this.Thing());
        product.ItemLevel = 3;
        var log = await this.BuyAndUseAsync(product).ConfigureAwait(false);
        Assert.That(log[^1], Is.EqualTo("use Success"));
        var item = this.Player.Inventory!.Items.Single();
        Assert.That((item.Definition, item.Level, item.Durability, item.ItemSlot), Is.EqualTo((product.ItemDefinition, (byte)3, 1d, Bag)));
        Assert.That(await this.StoredAsync().ConfigureAwait(false), Is.Empty);
        await this.Actions.UseStorageItemAsync(this.Player, 0, 10).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { "use ItemNotFound" }));
    }

    /// <summary>The pieces are put on stacks; other items are delivered one by one.</summary>
    /// <param name="stack">The size of a stack.</param>
    /// <param name="quantity">The quantity.</param>
    /// <param name="expected">The pieces of each item.</param>
    [TestCase(1, 3, "1 1 1")]
    [TestCase(10, 25, "10 10 5")]
    [TestCase(10, 10, "10")]
    [TestCase(10, 0, "1")]
    public void Quantity(byte stack, int quantity, string expected)
        => Assert.That(string.Join(' ', Product(1, this.Thing(stack: stack), quantity: quantity).CreateItems().Select(x => x.Durability)), Is.EqualTo(expected));

    /// <summary>What is worn is new, and not a stack.</summary>
    [Test]
    public void WearableQuantity()
    {
        var kind = this.Kind(0);
        kind.Durability = 40;
        Assert.That(Product(1, kind, quantity: 2).CreateItems().Select(x => x.Durability), Is.EqualTo(new[] { 40d, 40d }));
    }

    /// <summary>If the bag has too little space for all items, none is delivered.</summary>
    [Test]
    public async Task InventoryFullAsync()
    {
        var product = Product(10, this.Thing(), quantity: 65);
        Assert.That(await this.BuyAndUseAsync(product).ConfigureAwait(false), Is.EqualTo(new[] { "use InventoryFull" }));
        Assert.That(this.Player.Inventory!.Items, Is.Empty);
        Assert.That(await this.StoredAsync().ConfigureAwait(false), Has.Count.EqualTo(1));
        // Mutating the catalog quantity after purchase must not alter the immutable snapshot (still 65 -> InventoryFull).
        product.Quantity = 64;
        await this.Actions.UseStorageItemAsync(this.Player, 0, 10).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog()[^1], Is.EqualTo("use InventoryFull"));
        Assert.That(await this.StoredAsync().ConfigureAwait(false), Has.Count.EqualTo(1));

        // A new purchase at quantity 64 fits and succeeds.
        this.World.Clock.Advance(1000);
        this.Package(2, Product(11, this.Thing(number: 2), quantity: 64));
        await this.Actions.BuyAsync(this.Player, 2, 11, CashShopCoinType.WCoinC).ConfigureAwait(false);
        this.Views.TakeLog();
        await this.Actions.UseStorageItemAsync(this.Player, 1, 11).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog()[^1], Is.EqualTo("use Success"));
        Assert.That(this.Player.Inventory.Items.Count(), Is.EqualTo(64));
    }

    /// <summary>CASHSHOP-CONCURRENCY-001: two requests at the same time get one item.</summary>
    [Test]
    public async Task ConcurrencyAsync()
    {
        this.Package(1, Product(10, this.Thing()));
        await this.OpenAsync().ConfigureAwait(false);
        await this.Actions.BuyAsync(this.Player, 1, 10, CashShopCoinType.WCoinC).ConfigureAwait(false);
        this.Views.TakeLog();
        await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => Task.Run(() => this.Actions.UseStorageItemAsync(this.Player, 0, 10).AsTask()))).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog().Where(x => x.StartsWith("use", StringComparison.Ordinal)), Is.EquivalentTo(new[] { "use Success", "use ItemNotFound" }));
        Assert.That(this.Player.Inventory!.Items.Count(), Is.EqualTo(1));
    }

    /// <summary>The place counts for the whole storage, and the price has to belong to it.</summary>
    [Test]
    public async Task PlaceAsync()
    {
        this.Package(1, Product(10, this.Thing()), Product(11, this.Thing()));
        await this.OpenAsync().ConfigureAwait(false);
        await this.Actions.BuyAsync(this.Player, 1, 10, CashShopCoinType.WCoinC).ConfigureAwait(false);
        this.World.Clock.Advance(1000);
        await this.Actions.BuyAsync(this.Player, 1, 11, CashShopCoinType.WCoinC).ConfigureAwait(false);
        this.Views.TakeLog();
        foreach (var (place, price, result) in new[] { (-1, 10, "ItemNotFound"), (2, 11, "ItemNotFound"), (0, 11, "ItemNotFound"), (1, 11, "Success"), (0, 10, "Success") })
        {
            await this.Actions.UseStorageItemAsync(this.Player, place, price).ConfigureAwait(false);
            Assert.That(this.Views.TakeLog()[^1], Is.EqualTo($"use {result}"));
        }
    }

    /// <summary>A product which the shop doesn't have any more stays in the storage, and so does everything during a dialog.</summary>
    [Test]
    public async Task ImpossibleAsync()
    {
        this.Package(1, Product(10, this.Thing()));
        await this.OpenAsync().ConfigureAwait(false);
        await this.Actions.BuyAsync(this.Player, 1, 10, CashShopCoinType.WCoinC).ConfigureAwait(false);
        await this.TalkAsync(NpcWindow.NpcDialog).ConfigureAwait(false);
        await this.Actions.UseStorageItemAsync(this.Player, 0, 10).ConfigureAwait(false);
        await this.Actions.BuyAsync(this.Player, 1, 10, CashShopCoinType.WCoinC).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.Empty);
        await new PlayerActions.CloseNpcDialogAction().CloseNpcDialogAsync(this.Player).ConfigureAwait(false);
        this.Shop.Packages.Clear();
        this.Views.TakeLog();
        await this.Actions.UseStorageItemAsync(this.Player, 0, 10).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog()[^1], Is.EqualTo("use Success"));
        Assert.That(await this.StoredAsync().ConfigureAwait(false), Is.Empty);
    }

    /// <summary>Without a save the item is taken back, and can be used later. If nobody knows it, the player leaves.</summary>
    /// <param name="isKnown">Whether the database says that nothing was saved.</param>
    [TestCase(true)]
    [TestCase(false)]
    public async Task NotSavedAsync(bool isKnown)
    {
        this.Package(1, Product(10, this.Thing()));
        var provider = await this.ReplacePlayerAsync().ConfigureAwait(false);
        FillPurse(this.Player);
        this.BeSafe();
        await this.OpenAsync().ConfigureAwait(false);
        await this.Actions.BuyAsync(this.Player, 1, 10, CashShopCoinType.WCoinC).ConfigureAwait(false);
        this.Views.TakeLog();
        provider.IsFailing = isKnown;
        provider.Saving = isKnown ? null : () => throw new TimeoutException();
        await this.Actions.UseStorageItemAsync(this.Player, 0, 10).ConfigureAwait(false);
        this.World.Logger.Errors.Clear();
        Assert.That(this.Player.SavesDisabled, Is.EqualTo(!isKnown));
        if (isKnown)
        {
            // The item and the removal of the entry are stored by the next save.
            Assert.That(this.Views.TakeLog()[^1], Is.EqualTo("use Success"));
            Assert.That(this.Player.Inventory!.Items.Count(), Is.EqualTo(1));
            provider.IsFailing = false;
            await this.Actions.UseStorageItemAsync(this.Player, 0, 10).ConfigureAwait(false);
            await this.Actions.ShowStorageAsync(this.Player, 1, false).ConfigureAwait(false);
            Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { "use ItemNotFound", "storage 1 False: " }));
        }
        else
        {
            Assert.That(this.Views.TakeLog(), Has.None.StartsWith("use"));
        }
    }

    /// <summary>A timed item is delivered with its UTC expiration time; negative duration is refused.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TimedAsync()
    {
        var timed = Product(10, this.Thing());
        timed.Duration = TimeSpan.FromDays(7);
        var before = this.World.Clock.UtcNow;
        var log = await this.BuyAndUseAsync(timed).ConfigureAwait(false);
        Assert.That(log[^1], Is.EqualTo("use Success"));
        Assert.That(this.Player.Inventory!.Items.Single().ExpiresAtUtc, Is.EqualTo(before + TimeSpan.FromDays(7)));

        // Mutating catalog duration after purchase does not affect the immutable snapshot; buying a negative-duration product is rejected.
        var invalid = Product(11, this.Thing(number: 5));
        this.Package(2, invalid);
        await this.Actions.BuyAsync(this.Player, 2, 11, CashShopCoinType.WCoinC).ConfigureAwait(false);
        this.Views.TakeLog();
        invalid.Duration = TimeSpan.FromMinutes(-5);
        await this.Actions.UseStorageItemAsync(this.Player, 0, 11).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog()[^1], Is.EqualTo("use Success"));
        Assert.That(await this.StoredAsync().ConfigureAwait(false), Is.Empty);
        await this.Actions.BuyAsync(this.Player, 2, 11, CashShopCoinType.WCoinC).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { "buy NotForSale" }));
    }

    /// <summary>The plug-in of the item comes before the one of its group. If the only ones are switched off, nothing is delivered.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ChoiceOfPlugInAsync()
    {
        this.Register<VaultExtensionDeliveryPlugIn>();
        this.Register<GroupPlugIn>();
        this.Package(1, Product(10, this.Thing(14, 163)), Product(11, this.Thing(14, 5)), Product(12, this.Thing(13, 5)));
        await this.OpenAsync().ConfigureAwait(false);
        foreach (var (price, result) in new[] { (10, $"BlueNormal: {PlayerMessage.CashShopVaultExtended}"), (11, "BlueNormal: Group 5"), (12, null) })
        {
            await this.Actions.BuyAsync(this.Player, 1, price, CashShopCoinType.WCoinC).ConfigureAwait(false);
            this.Views.TakeLog();
            await this.Actions.UseStorageItemAsync(this.Player, 0, price).ConfigureAwait(false);
            var log = this.Views.TakeLog();
            Assert.That(log, Has.Member("use Success"));
            Assert.That(log.SingleOrDefault(x => x.StartsWith("Blue", StringComparison.Ordinal)), Is.EqualTo(result));
        }

        // The active one of the group comes before the switched off one of the item.
        this.World.PlugInManager.DeactivatePlugIn<VaultExtensionDeliveryPlugIn>();
        Assert.That(await TryAsync(10).ConfigureAwait(false), Is.EqualTo("buy Success"));
        this.Views.TakeLog();
        await this.Actions.UseStorageItemAsync(this.Player, 0, 10).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Has.Member("BlueNormal: Group 163"));
        await this.Actions.BuyAsync(this.Player, 1, 11, CashShopCoinType.WCoinC).ConfigureAwait(false);
        this.Views.TakeLog();
        this.World.PlugInManager.DeactivatePlugIn<GroupPlugIn>();
        await this.Actions.UseStorageItemAsync(this.Player, 0, 11).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { "use CannotUse" }));
        Assert.That(await TryAsync(10).ConfigureAwait(false), Is.EqualTo("buy NotForSale"));
        Assert.That(await TryAsync(11).ConfigureAwait(false), Is.EqualTo("buy NotForSale"));
        this.World.PlugInManager.ActivatePlugIn<VaultExtensionDeliveryPlugIn>();
        Assert.That(await TryAsync(10).ConfigureAwait(false), Is.EqualTo("buy Success"));

        async Task<string> TryAsync(int price)
        {
            await this.Actions.BuyAsync(this.Player, 1, price, CashShopCoinType.WCoinC).ConfigureAwait(false);
            return this.Views.TakeLog()[0];
        }
    }

    /// <summary>The Magic Backpack gives up to two extensions.</summary>
    /// <param name="before">The extensions before.</param>
    /// <param name="after">The extensions afterwards.</param>
    [TestCase(0, 1)]
    [TestCase(3, 4)]
    [TestCase(4, 4)]
    public async Task InventoryExtensionAsync(int before, int after)
    {
        this.Register<InventoryExtensionDeliveryPlugIn>();
        this.Player.SelectedCharacter!.InventoryExtensions = before;
        var log = await this.BuyAndUseAsync(Product(10, this.Thing(14, 162))).ConfigureAwait(false);
        Assert.That(log, Is.EqualTo(before < after ? [$"BlueNormal: {PlayerMessage.CashShopInventoryExtended}", "use Success"] : new[] { "use CannotUse" }));
        Assert.That(this.Player.SelectedCharacter.InventoryExtensions, Is.EqualTo(after));
        Assert.That(await this.StoredAsync().ConfigureAwait(false), Has.Count.EqualTo(before < after ? 0 : 1));
    }

    /// <summary>The certificate makes the vault bigger, once.</summary>
    /// <param name="isExtended">Whether it's already big.</param>
    [TestCase(false)]
    [TestCase(true)]
    public async Task VaultExtensionAsync(bool isExtended)
    {
        this.Register<VaultExtensionDeliveryPlugIn>();
        this.Player.Account!.IsVaultExtended = isExtended;
        var log = await this.BuyAndUseAsync(Product(10, this.Thing(14, 163))).ConfigureAwait(false);
        Assert.That(log, Is.EqualTo(isExtended ? ["use CannotUse"] : new[] { $"BlueNormal: {PlayerMessage.CashShopVaultExtended}", "use Success" }));
        Assert.That(this.Player.Account.IsVaultExtended, Is.True);
    }

    /// <summary>The cards unlock their class, once.</summary>
    /// <param name="name">The name of the card.</param>
    /// <param name="number">The number of the class.</param>
    [TestCase(91, 20)]
    [TestCase(169, 24)]
    public async Task CharacterCardAsync(short card, byte number)
    {
        this.Register<SummonerCharacterCardDeliveryPlugIn>();
        this.Register<RageFighterCharacterCardDeliveryPlugIn>();
        foreach (var other in new byte[] { 20, 24 })
        {
            this.World.Configuration.CharacterClasses.Add(new Model.CharacterClass { Id = Guid.NewGuid(), Number = other, Name = $"Class {other}" });
        }

        var product = Product(10, this.Thing(14, card));
        var log = await this.BuyAndUseAsync(product).ConfigureAwait(false);
        Assert.That(log, Is.EqualTo(new[] { $"BlueNormal: You can now create a character of the class Class {number}.", "use Success" }));
        Assert.That(this.Player.Account!.UnlockedCharacterClasses.Single().Number, Is.EqualTo(number));
        await this.Actions.BuyAsync(this.Player, 77, 10, CashShopCoinType.WCoinC).ConfigureAwait(false);
        await this.Actions.UseStorageItemAsync(this.Player, 0, 10).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog()[^1], Is.EqualTo("use CannotUse"));
    }

    /// <summary>The maximum of the settings counts, but there are never more than four.</summary>
    /// <param name="maximum">The maximum.</param>
    /// <param name="before">The extensions before.</param>
    /// <param name="isExtended">If there is one more afterwards.</param>
    /// <returns>The task.</returns>
    [TestCase(1, 1, false)]
    [TestCase(1, 0, true)]
    [TestCase(9, 4, false)]
    public async Task MaximumExtensionsAsync(int maximum, int before, bool isExtended)
    {
        this.Player.SelectedCharacter!.InventoryExtensions = before;
        var plugIn = new InventoryExtensionDeliveryPlugIn { Configuration = new() { MaximumExtensions = maximum } };
        var result = await plugIn.DeliverAsync(this.Player, Product(1, null)).ConfigureAwait(false);
        Assert.That((result == CashShopUseResult.Success, this.Player.SelectedCharacter.InventoryExtensions), Is.EqualTo((isExtended, before + (isExtended ? 1 : 0))));
    }

    private void Register<T>()
        where T : class, ICashShopProductDeliveryPlugIn, new() => this.World.PlugInManager.RegisterPlugIn<ICashShopProductDeliveryPlugIn, T>();

    [System.Runtime.InteropServices.Guid("0B2E0B4E-3B0B-4B7E-9D3B-5F6E1B4A7C11")]
    private sealed class GroupPlugIn : ICashShopProductDeliveryPlugIn
    {
        public ItemIdentifier Key => new(null, 14);

        public ValueTask<CashShopUseResult> DeliverAsync(Player player, CashShopProduct product) => new(CashShopUseResult.Success);

        public ValueTask DeliveredAsync(Player player, CashShopProduct product)
        {
            ((IShowMessagePlugIn)player.ViewPlugIns).ShowMessageAsync($"Group {product.ItemDefinition!.Number}", MessageType.BlueNormal);
            return default;
        }
    }
}
