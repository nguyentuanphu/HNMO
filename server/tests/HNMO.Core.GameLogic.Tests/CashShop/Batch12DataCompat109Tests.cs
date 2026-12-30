// <copyright file="Batch12DataCompat109Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.CashShop;

using System.Text.Json;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.AccountSafety;
using HNMO.GameLogic.Views.CashShop;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for Batch #12 1.0.9 data compatibility across Cash Shop snapshots, GiftMessage sanitization, Muun config, and AccountLocks.</summary>
[TestFixture]
internal sealed class Batch12DataCompat109Tests : CashShopTestBase
{
    /// <summary>Legacy GiftMessage JSON snapshot delivers the original product even after catalog edits/removal, and ShowStorageAsync never leaks raw JSON.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LegacyGiftMessageSnapshotDeliversAndDoesNotLeakRawJsonAsync()
    {
        var originalDef = this.Thing(14, 21);
        var mutatedDef = this.Thing(14, 22);
        var product = Product(10, mutatedDef, price: 100, quantity: 1);
        this.Package(1, product);
        await this.OpenAsync().ConfigureAwait(false);

        var legacy = this.Player.PersistenceContext.CreateNew<CashShopStorageItem>();
        legacy.AccountId = ((Model.Account)this.Player.Account!).Id;
        legacy.ProductSequence = product.ProductSequence;
        legacy.PriceSequence = product.PriceSequence;
        legacy.IsGift = true;
        legacy.GiftSenderName = "OldPal";
        legacy.GiftMessage = $$$"""{"Kind":"cash-shop-bought-product-v1","StorageItemId":"{{{legacy.Id}}}","itemGroup":14,"itemNumber":21,"itemLevel":6,"quantity":1,"duration":"02:00:00","message":"Enjoy!"}""";
        legacy.AddedAt = this.World.Clock.UtcNow;

        var expectedExpiry = this.World.Clock.UtcNow + TimeSpan.FromHours(2);
        this.Views.TakeLog();
        await this.Actions.ShowStorageAsync(this.Player, 1, isGiftStorage: true).ConfigureAwait(false);
        var storageLog = string.Join(" | ", this.Views.TakeLog());
        var verifiedNoMessage = $$$"""{"Kind":"cash-shop-bought-product-v1","StorageItemId":"{{{legacy.Id}}}","group":14,"number":21,"duration":60}""";
        const string forgedJson = """{"group":14,"number":21,"duration":60}""";
        Assert.Multiple(() =>
        {
            Assert.That(storageLog, Does.Not.Contain("itemGroup"));
            Assert.That(storageLog, Does.Not.Contain("itemNumber"));
            Assert.That(CashShopBoughtProduct.SanitizeGiftMessage(legacy.GiftMessage, legacy.Id), Is.EqualTo("Enjoy!"));
            Assert.That(CashShopBoughtProduct.SanitizeGiftMessage(verifiedNoMessage, legacy.Id), Is.Empty);
            Assert.That(CashShopBoughtProduct.SanitizeGiftMessage(forgedJson, legacy.Id), Is.EqualTo(forgedJson));
            Assert.That(CashShopBoughtProduct.SanitizeGiftMessage("Happy birthday!", legacy.Id), Is.EqualTo("Happy birthday!"));
        });

        // Catalog removed after purchase; legacy GiftMessage snapshot still delivers originalDef + level 6 + 2h duration.
        this.Shop.Packages.Clear();
        this.Views.TakeLog();
        await this.Actions.UseStorageItemAsync(this.Player, 0, 10).ConfigureAwait(false);
        var delivered = this.Player.Inventory!.Items.Single();
        Assert.Multiple(() =>
        {
            Assert.That(this.Views.TakeLog()[^1], Is.EqualTo("use Success"));
            Assert.That(delivered.Definition, Is.SameAs(originalDef));
            Assert.That(delivered.Level, Is.EqualTo((byte)6));
            Assert.That(delivered.ExpiresAtUtc, Is.EqualTo(expectedExpiry));
        });
    }

    /// <summary>DB snapshot columns take precedence over legacy GiftMessage JSON; missing item in legacy snapshot does not fall back to mutable catalog.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SnapshotPriorityOrderAndCorruptGiftMessageSafetyAsync()
    {
        var dbDef = this.Thing(14, 31);
        var legacyDef = this.Thing(14, 32);
        var catalogDef = this.Thing(14, 33);
        var product = Product(10, catalogDef, price: 100);
        this.Package(1, product);
        await this.OpenAsync().ConfigureAwait(false);

        // Both DB columns and legacy GiftMessage populated -> DB columns win.
        var both = this.Player.PersistenceContext.CreateNew<CashShopStorageItem>();
        both.AccountId = ((Model.Account)this.Player.Account!).Id;
        both.ProductSequence = product.ProductSequence;
        both.PriceSequence = product.PriceSequence;
        both.ItemGroup = 14;
        both.ItemNumber = 31;
        both.ItemLevel = 9;
        both.Quantity = 1;
        both.Duration = TimeSpan.Zero;
        both.GiftMessage = """{"group":14,"number":32,"level":1,"quantity":1,"duration":"01:00:00"}""";
        both.AddedAt = this.World.Clock.UtcNow;

        this.Views.TakeLog();
        await this.Actions.UseStorageItemAsync(this.Player, 0, 10).ConfigureAwait(false);
        Assert.That(this.Player.Inventory!.Items.Single().Definition, Is.SameAs(dbDef));

        // Legacy GiftMessage referencing removed item definition does not fall back to catalogDef.
        var missing = this.Player.PersistenceContext.CreateNew<CashShopStorageItem>();
        missing.AccountId = ((Model.Account)this.Player.Account!).Id;
        missing.ProductSequence = product.ProductSequence;
        missing.PriceSequence = product.PriceSequence;
        missing.GiftMessage = $$$"""{"Kind":"cash-shop-bought-product-v1","StorageItemId":"{{{missing.Id}}}","group":14,"number":999,"level":0,"quantity":1}""";
        missing.AddedAt = this.World.Clock.UtcNow.AddSeconds(1);

        this.Views.TakeLog();
        await this.Actions.UseStorageItemAsync(this.Player, 0, 10).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { "use ItemNotFound" }));
        await this.Player.PersistenceContext.DeleteAsync(missing).ConfigureAwait(false);

        // Corrupt JSON in GiftMessage never throws and falls back to live catalog.
        var corrupt = this.Player.PersistenceContext.CreateNew<CashShopStorageItem>();
        corrupt.AccountId = ((Model.Account)this.Player.Account!).Id;
        corrupt.ProductSequence = product.ProductSequence;
        corrupt.PriceSequence = product.PriceSequence;
        corrupt.GiftMessage = "{not valid json";
        corrupt.AddedAt = this.World.Clock.UtcNow.AddSeconds(2);

        Assert.That(CashShopBoughtProduct.TryReadLegacyGiftMessage(corrupt, this.World.Configuration, out _, out var hasSnap), Is.False);
        Assert.That(hasSnap, Is.False);
        this.Views.TakeLog();
        await this.Actions.UseStorageItemAsync(this.Player, 0, 10).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(this.Views.TakeLog()[^1], Is.EqualTo("use Success"));
            Assert.That(this.Player.Inventory!.Items.Any(i => i.Definition == catalogDef && legacyDef != catalogDef), Is.True);
        });
    }

    /// <summary>MuunEvoPointMultiplier accepts decimal, integer, and stringified decimal values without JsonException.</summary>
    /// <param name="json">Raw configuration JSON.</param>
    /// <param name="expected">Expected parsed multiplier.</param>
    [TestCase("""{"muunEvoPointMultiplier":1.5,"legacyKey":"keep"}""", 1.5)]
    [TestCase("""{"MuunEvoPointMultiplier":2}""", 2.0)]
    [TestCase("""{"muunEvoPointMultiplier":"1.75"}""", 1.75)]
    [TestCase("""{"muunEvoPointMultiplier":0.25}""", 0.25)]
    public void MuunEvoPointMultiplierDeserializesAll109Shapes(string json, double expected)
    {
        var opts = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        var cfg = JsonSerializer.Deserialize<SeasonNineSystemsConfiguration>(json, opts)!;
        Assert.That(cfg.MuunEvoPointMultiplier, Is.EqualTo(expected));
        if (json.Contains("legacyKey", StringComparison.Ordinal))
        {
            Assert.That(cfg.ExtensionData?.ContainsKey("legacyKey"), Is.True);
        }
    }

    /// <summary>AccountSafetyPlugIn parses flat, wrapped, mixed-case, stringified-slot, and corrupt 1.0.9 feature-state payloads without throwing.</summary>
    [Test]
    public void AccountLocksParseAllLegacyShapesAndSurviveCorruptJson()
    {
        var serial = Guid.NewGuid();
        var itemId = Guid.NewGuid();

        var flat = AccountSafetyPlugIn.ParseFeatureStateLocks(
            $$$"""{"Locks":[{"serial":"{{{serial}}}","slot":12,"description":"Sword +9","extraTag":"keep"}]}""");
        var wrapped = AccountSafetyPlugIn.ParseFeatureStateLocks(
            $$$"""{"payload":{"LockedItems":[{"ItemId":"{{{itemId}}}","Storage":"vault","Slot":"5"}]}}""");
        var accountLocks = AccountSafetyPlugIn.ParseFeatureStateLocks(
            """{"data":{"AccountLocks":[{"storage":"inventory","slot":20,"name":"Ring"},null,42]}}""");
        var corrupt = AccountSafetyPlugIn.ParseFeatureStateLocks("{broken-json");
        var empty = AccountSafetyPlugIn.ParseFeatureStateLocks(string.Empty);
        var arrayRoot = AccountSafetyPlugIn.ParseFeatureStateLocks("[]");

        Assert.Multiple(() =>
        {
            Assert.That(flat, Has.Count.EqualTo(1));
            Assert.That(flat[0].Serial, Is.EqualTo(serial));
            Assert.That(flat[0].Slot, Is.EqualTo((byte)12));
            Assert.That(flat[0].Name, Is.EqualTo("Sword +9"));
            Assert.That(flat[0].ExtensionData?.ContainsKey("extraTag"), Is.True);

            Assert.That(wrapped, Has.Count.EqualTo(1));
            Assert.That(wrapped[0].ItemId, Is.EqualTo(itemId));
            Assert.That(wrapped[0].Storage, Is.EqualTo("vault"));
            Assert.That(wrapped[0].Slot, Is.EqualTo((byte)5));

            Assert.That(accountLocks, Has.Count.EqualTo(1));
            Assert.That(accountLocks[0].Slot, Is.EqualTo((byte)20));
            Assert.That(accountLocks[0].Name, Is.EqualTo("Ring"));

            Assert.That(corrupt, Is.Empty);
            Assert.That(empty, Is.Empty);
            Assert.That(arrayRoot, Is.Empty);
        });
    }
}
