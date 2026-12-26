// <copyright file="VaultAndChaosTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.Text.Json;
using Moq;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.GameplayRules;
using HNMO.GameLogic.Views.NPC;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.PlugIns;

/// <summary>
/// Unit and game-context tests for Chaos Machine Rates (14.4) and Multi-Vault (14.5).
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class VaultAndChaosTests
{
    private string _file = null!;

    /// <summary>Sets up an isolated row store path per test.</summary>
    [SetUp]
    public void SetUp()
    {
        HnmoPlayerStateRowStoreRegistry.ResetForTests();
        this._file = Path.Combine(Path.GetTempPath(), $"hnmo-mv-{Guid.NewGuid():N}.json");
    }

    /// <summary>Cleans up temporary state.</summary>
    [TearDown]
    public void TearDown()
    {
        HnmoPlayerStateRowStoreRegistry.ResetForTests();
        if (File.Exists(this._file))
        {
            File.Delete(this._file);
        }
    }

    /// <summary>Verifies global multiplier, recipe override, and live player crafting preview percentage.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async ValueTask ChaosRatesScaleAndOverrideBothRollAndPlayerPreviewAsync()
    {
        var chaosCfg = new PlugInConfiguration
        {
            TypeId = typeof(ChaosRatesPlugIn).GUID,
            IsActive = true,
            CustomConfiguration = JsonSerializer.Serialize(new ChaosRatesConfiguration
            {
                Enabled = true,
                ServerWideMultiplier = 1.5,
                RecipeOverrides =
                [
                    new ChaosRecipeOverride
                    {
                        RecipeNumber = 3,
                        RecipeName = "Mix Wings",
                        SuccessRateOverridePercent = 60,
                        RateMultiplier = 1.0,
                    },
                ],
            }),
        };

        var context = GameContextTestHelper.CreateGameContext([chaosCfg]);
        var player = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        player.Account = new HNMO.Persistence.BasicModel.Account { LoginName = "crafter" };

        // Base rate 40 with no override -> 40 * 1.5 = 60%
        Assert.That(ChaosRatesPlugIn.AdjustSuccessRate(player, 1, 40), Is.EqualTo(60));
        // Override 60 with server-wide multiplier 1.5 -> 90%
        Assert.That(ChaosRatesPlugIn.AdjustSuccessRate(player, 3, 25), Is.EqualTo(90));

        // Verify live ItemCraftAction crafting preview shows the overridden rate
        var jewelDef = new HNMO.Persistence.BasicModel.ItemDefinition { Number = 15, Group = 12, Name = "Jewel of Chaos", Width = 1, Height = 1, Durability = 1 };
        var required = new HNMO.Persistence.BasicModel.ItemCraftingRequiredItem
        {
            MinimumAmount = 1,
            MaximumAmount = 1,
            MinimumItemLevel = 0,
            MaximumItemLevel = 15,
            NpcPriceDivisor = 0,
            Reference = 0,
        };
        required.PossibleItems.Add(jewelDef);

        var simple = new HNMO.Persistence.BasicModel.SimpleCraftingSettings
        {
            SuccessPercent = 25,
            Money = 10000,
        };
        simple.RequiredItems.Add(required);

        var crafting = new HNMO.Persistence.BasicModel.ItemCrafting
        {
            Number = 3,
            Name = "Mix Wings",
            SimpleCraftingSettings = simple,
        };

        var npcDef = new HNMO.Persistence.BasicModel.MonsterDefinition { NpcWindow = NpcWindow.ChaosMachine };
        npcDef.ItemCraftings.Add(crafting);
        var spawnArea = new HNMO.Persistence.BasicModel.MonsterSpawnArea { MonsterDefinition = npcDef };
        player.OpenedNpc = new NonPlayerCharacter(spawnArea, npcDef, player.CurrentMap!);

        var jewel = new HNMO.Persistence.BasicModel.Item { Definition = jewelDef, Durability = 1 };
        await player.TemporaryStorage!.AddItemAsync(0, jewel).ConfigureAwait(false);

        await new ItemCraftAction().ShowCraftingPreviewAsync(player).ConfigureAwait(false);
        Mock.Get(player.ViewPlugIns.GetPlugIn<IShowItemCraftingPreviewPlugIn>()!)
            .Verify(v => v.ShowCraftingPreviewAsync(crafting, 90, 10000), Times.Once);
    }

    /// <summary>Verifies multi-vault unlocks (default + VIP + coin buy), item isolation across vaults, and row persistence.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async ValueTask MultiVaultSwitchesPersistsItemsAndSupportsVipAndCoinPurchaseAsync()
    {
        var vaultCfg = new PlugInConfiguration
        {
            TypeId = typeof(MultiVaultPlugIn).GUID,
            IsActive = true,
            CustomConfiguration = JsonSerializer.Serialize(new MultiVaultConfiguration
            {
                Enabled = true,
                DefaultVaultCount = 2,
                MaxVaultsPerAccount = 5,
                VipExtraVaults = 1,
                PurchaseExtraVaultCost = 50,
                PurchaseCoinType = CashShopCoinType.WCoinC,
                FileName = this._file,
            }),
        };

        var context = GameContextTestHelper.CreateGameContext([vaultCfg]);
        var swordDef = new HNMO.Persistence.BasicModel.ItemDefinition { Number = 0, Group = 0, Name = "Kris", Width = 1, Height = 2, Durability = 20 };
        context.Configuration.Items.Add(swordDef);

        var player = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        player.Account = new HNMO.Persistence.BasicModel.Account
        {
            LoginName = "vaultuser",
            WCoinC = 120,
        };
        player.Account.Vault = player.PersistenceContext.CreateNew<ItemStorage>();
        player.Account.Vault.Money = 5000;

        var sword = player.PersistenceContext.CreateNew<Item>();
        sword.Definition = swordDef;
        sword.Level = 7;
        sword.Durability = 20;
        sword.ItemSlot = 0;
        sword.PetExperience = 1234;
        player.Account.Vault!.Items.Add(sword);
        var firstVault = player.Account.Vault;

        var plugIn = MultiVaultPlugIn.Get(context)!;
        Assert.That(plugIn.GetUnlockedVaultCount(player), Is.EqualTo(2));

        // VIP gives +1 extra vault (total 3)
        player.Attributes!.AddElement(new SimpleElement(1, AggregateType.AddRaw), Stats.IsVip);
        Assert.That(plugIn.GetUnlockedVaultCount(player), Is.EqualTo(3));

        // Switch from Vault #0 -> Vault #1 (saves sword in #0, loads empty #1)
        var (ok1, _) = await plugIn.SwitchVaultAsync(player, 1).ConfigureAwait(false);
        Assert.That(ok1, Is.True);
        Assert.That(player.Account.Vault.Items, Is.Empty);
        Assert.That(player.Account.Vault.Money, Is.EqualTo(0));

        // Switch back to Vault #0 -> restores Kris +7 and 5000 zen
        var (ok0, _) = await plugIn.SwitchVaultAsync(player, 0).ConfigureAwait(false);
        Assert.That(ok0, Is.True);
        Assert.That(player.Account.Vault.Money, Is.EqualTo(5000));
        Assert.That(player.Account.Vault.Items.Single().Level, Is.EqualTo(7));

        // The vault itself comes back, not a copy: every detail of its items is kept.
        Assert.That(player.Account.Vault, Is.SameAs(firstVault));
        Assert.That(player.Account.Vault.Items.Single(), Is.SameAs(sword));
        Assert.That(player.Account.Vault.Items.Single().PetExperience, Is.EqualTo(1234));

        // Attempting locked vault #3 fails before buying
        var (lockedOk, _) = await plugIn.SwitchVaultAsync(player, 3).ConfigureAwait(false);
        Assert.That(lockedOk, Is.False);

        // Buy extra vault (costs 50 WCoinC -> 70 left, unlocked becomes 4)
        var (bought, _) = await plugIn.BuyExtraVaultAsync(player).ConfigureAwait(false);
        Assert.That(bought, Is.True);
        Assert.That(player.Account.WCoinC, Is.EqualTo(70));
        Assert.That(plugIn.GetUnlockedVaultCount(player), Is.EqualTo(4));

        var (ok3, _) = await plugIn.SwitchVaultAsync(player, 3).ConfigureAwait(false);
        Assert.That(ok3, Is.True);
    }

    /// <summary>A pre-commit conflict during payment save takes nothing: the coins come back, no receipt is kept, no page is added.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async ValueTask ExtraVaultPurchaseWithAFailedSaveTakesNothingAsync()
    {
        var (plugIn, player) = await this.CreateVaultBuyerAsync("failbuyer", 120).ConfigureAwait(false);
        var fails = true;
        CoinConcurrencyD5BatchATests.SaveOutcomeProxy.Install(
            player,
            onSave: () => fails ? ValueTask.FromException<bool>(new PersistenceConflictException(new InvalidOperationException("conflict"))) : null);

        var (bought, _) = await plugIn.BuyExtraVaultAsync(player).ConfigureAwait(false);
        fails = false;
        await player.SaveProgressAsync().ConfigureAwait(false); // a later save must not write the purchase's receipt

        Assert.Multiple(async () =>
        {
            Assert.That(bought, Is.False);
            Assert.That(player.Account!.WCoinC, Is.EqualTo(120));
            Assert.That(plugIn.GetUnlockedVaultCount(player), Is.EqualTo(2));
            var history = await player.PersistenceContext.GetCashShopCoinHistoryAsync(player.Account.GetId(), 0, 10).ConfigureAwait(false);
            Assert.That(history.Where(h => h.Reference?.StartsWith("hnmo-extra-vault:", StringComparison.Ordinal) == true), Is.Empty);
        });
    }

    /// <summary>
    /// A stop after the payment was saved and before the page was added: the next look at the account adds the page
    /// once, and the coins are taken once.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async ValueTask ExtraVaultPaidBeforeAStopIsAddedOnceAfterwardsAsync()
    {
        var (plugIn, player) = await this.CreateVaultBuyerAsync("stopbuyer", 120).ConfigureAwait(false);
        plugIn.StopAfterPaymentSaved = () => true;
        Assert.ThrowsAsync<InvalidOperationException>(async () => await plugIn.BuyExtraVaultAsync(player).ConfigureAwait(false));
        Assert.That(plugIn.GetUnlockedVaultCount(player), Is.EqualTo(2), "the page is not added before the stop");

        plugIn.StopAfterPaymentSaved = null;
        await plugIn.FinishPendingPurchasesAsync(player, "stopbuyer").ConfigureAwait(false);
        await plugIn.FinishPendingPurchasesAsync(player, "stopbuyer").ConfigureAwait(false);

        Assert.That(plugIn.GetUnlockedVaultCount(player), Is.EqualTo(3), "paid: one page, once");
        Assert.That(player.Account!.WCoinC, Is.EqualTo(70), "50 taken once");
    }

    /// <summary>H2: an unknown-outcome exception during payment save propagates without restoring coins or queueing a refund grant.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async ValueTask ExtraVaultStoppedBeforeThePaymentAddsNothingAsync()
    {
        var (plugIn, player) = await this.CreateVaultBuyerAsync("earlystop", 120).ConfigureAwait(false);
        CoinConcurrencyD5BatchATests.SaveOutcomeProxy.Install(
            player,
            onSave: () => ValueTask.FromException<bool>(new InvalidOperationException("stop")));

        Assert.ThrowsAsync<InvalidOperationException>(async () => await plugIn.BuyExtraVaultAsync(player).ConfigureAwait(false));
        Assert.That(player.Account!.WCoinC, Is.EqualTo(70), "unknown commit outcome must not restore coins");
        Assert.That(await player.PersistenceContext.GetPendingCashShopCoinGrantsAsync(player.Account.GetId()).ConfigureAwait(false), Is.Empty);

        await plugIn.FinishPendingPurchasesAsync(player, "earlystop").ConfigureAwait(false);

        Assert.That(plugIn.GetUnlockedVaultCount(player), Is.EqualTo(3), "reconciles against receipt retained in context");
    }

    /// <summary>
    /// If saving fails or throws during a vault switch, the active vault, items, and zen remain intact.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async ValueTask SwitchVaultSaveFailureOrStopPreservesAllPagesAsync()
    {
        var (plugIn, player) = await this.CreateVaultBuyerAsync("switchsafe", 0).ConfigureAwait(false);
        player.Account = new HNMO.Persistence.BasicModel.Account { LoginName = "switchsafe" };
        var page0 = player.PersistenceContext.CreateNew<ItemStorage>();
        page0.Money = 5000;
        player.Account.Vault = page0;

        plugIn.StopAfterVaultPageIdSaved = () => true;
        Assert.ThrowsAsync<InvalidOperationException>(async () => await plugIn.SwitchVaultAsync(player, 1).ConfigureAwait(false));
        plugIn.StopAfterVaultPageIdSaved = null;

        var (ok, message) = await plugIn.SwitchVaultAsync(player, 1).ConfigureAwait(false);
        Assert.That(ok, Is.True, message);
        Assert.That(player.Account.Vault, Is.Not.SameAs(page0));
        var page1 = player.Account.Vault!;
        page1.Money = 12000;

        CoinConcurrencyD5BatchATests.SaveOutcomeProxy.Install(
            player,
            onSave: () => ValueTask.FromException<bool>(new InvalidOperationException("save error")));
        Assert.ThrowsAsync<InvalidOperationException>(async () => await plugIn.SwitchVaultAsync(player, 0).ConfigureAwait(false));
        Assert.That(player.Account.Vault, Is.SameAs(page1));
        Assert.That(page0.Money, Is.EqualTo(5000));
        Assert.That(page1.Money, Is.EqualTo(12000));
    }

    private async ValueTask<(MultiVaultPlugIn PlugIn, Player Player)> CreateVaultBuyerAsync(string login, int coins)
    {
        var vaultCfg = new PlugInConfiguration
        {
            TypeId = typeof(MultiVaultPlugIn).GUID,
            IsActive = true,
            CustomConfiguration = JsonSerializer.Serialize(new MultiVaultConfiguration
            {
                Enabled = true,
                DefaultVaultCount = 2,
                MaxVaultsPerAccount = 5,
                PurchaseExtraVaultCost = 50,
                PurchaseCoinType = CashShopCoinType.WCoinC,
                FileName = this._file,
            }),
        };
        var context = GameContextTestHelper.CreateGameContext([vaultCfg]);
        var player = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        player.Account!.LoginName = login;
        player.Account.WCoinC = coins;
        return (MultiVaultPlugIn.Get(context)!, player);
    }

    /// <summary>
    /// Verifies that a vault kept by the earlier version of the feature (a list of item values in a state row) becomes a
    /// real storage when it's first opened, and that its row is then removed, so it can't come back a second time.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async ValueTask MultiVaultMovesAnOldSnapshotIntoAStorageOnceAsync()
    {
        var vaultCfg = new PlugInConfiguration
        {
            TypeId = typeof(MultiVaultPlugIn).GUID,
            IsActive = true,
            CustomConfiguration = JsonSerializer.Serialize(new MultiVaultConfiguration
            {
                Enabled = true,
                DefaultVaultCount = 2,
                MaxVaultsPerAccount = 5,
                FileName = this._file,
            }),
        };

        var context = GameContextTestHelper.CreateGameContext([vaultCfg]);
        var swordDef = new HNMO.Persistence.BasicModel.ItemDefinition { Number = 0, Group = 0, Name = "Kris", Width = 1, Height = 2, Durability = 20 };
        context.Configuration.Items.Add(swordDef);

        var player = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        player.Account = new HNMO.Persistence.BasicModel.Account { LoginName = "olduser" };
        player.Account.Vault = player.PersistenceContext.CreateNew<ItemStorage>();

        var backend = HnmoPlayerStateRowStoreRegistry.GetBackend(HnmoStateStore.ResolveStateFilePath(this._file) ?? this._file);
        backend.EnsureSchema();
        var legacy = new MultiVaultStorageSnapshot { Money = 777 };
        legacy.Items.Add(new MultiVaultItemSnapshot { Group = 0, Number = 0, Level = 9, Durability = 20, Slot = 3 });
        var options = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
        backend.UpsertBatch([new HnmoFeatureRow(MultiVaultPlugIn.StorageFeatureKey, "olduser:1", JsonSerializer.Serialize(legacy, options), DateTime.UtcNow)], []);

        HNMO.Interfaces.ItemTraceRegistry.ResetForTests();
        var plugIn = MultiVaultPlugIn.Get(context)!;
        var (ok1, _) = await plugIn.SwitchVaultAsync(player, 1).ConfigureAwait(false);
        Assert.That(ok1, Is.True);
        Assert.That(player.Account.Vault.Money, Is.EqualTo(777));
        Assert.That(player.Account.Vault.Items.Single().Level, Is.EqualTo(9));

        // K4: the restored item gets an Import origin (pages switched later move nothing, so they write no move).
        var restoredOrigin = await K4Trace.OriginAsync(player.Account.Vault.Items.Single()).ConfigureAwait(false);
        Assert.That(restoredOrigin?.SourceKind, Is.EqualTo(HNMO.Interfaces.ItemOriginKinds.Import));
        Assert.That((restoredOrigin!.OwnerAccount, restoredOrigin.OwnerCharacter), Is.EqualTo((player.Account.LoginName, (string?)null)), "the vault is the account's");
        HNMO.Interfaces.ItemTraceRegistry.ResetForTests();
        var movedVault = player.Account.Vault;
        Assert.That(backend.LoadAll(MultiVaultPlugIn.StorageFeatureKey).Any(r => r.ScopeId == "olduser:1"), Is.False);

        var (ok0, _) = await plugIn.SwitchVaultAsync(player, 0).ConfigureAwait(false);
        Assert.That(ok0, Is.True);
        Assert.That(player.Account.Vault.Items, Is.Empty);

        var (back, _) = await plugIn.SwitchVaultAsync(player, 1).ConfigureAwait(false);
        Assert.That(back, Is.True);
        Assert.That(player.Account.Vault, Is.SameAs(movedVault));
        Assert.That(player.Account.Vault.Items, Has.Count.EqualTo(1));
    }
}
