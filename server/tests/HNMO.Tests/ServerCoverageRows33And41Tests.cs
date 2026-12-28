// <copyright file="ServerCoverageRows33And41Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Reflection;
using System.Text.Json;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.GremoryCase;
using HNMO.GameLogic.PlugIns.ItemAuction;
using HNMO.Interfaces;
using HNMO.Persistence;

/// <summary>
/// Unit tests covering edge cases and rollback paths for <see cref="GremoryCaseStore.StageCharacterRewardInContext"/>
/// and <see cref="ItemAuctionPlugIn"/>'s Gremory Case fallback delivery.
/// </summary>
[TestFixture]
[NonParallelizable]
internal sealed class ServerCoverageRows33And41Tests
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    private DateTime _now;

    [SetUp]
    public void SetUp()
    {
        this._now = new DateTime(2026, 12, 28, 2, 0, 0, DateTimeKind.Utc);
        GremoryCaseStore.UtcNow = () => this._now;
        GremoryCaseStore.CurrentRealm = () => HnmoSeasonInstance.SeasonNine;
        GiftItemRegistry.ResetForTests();
    }

    [TearDown]
    public void TearDown()
    {
        GremoryCaseStore.UtcNow = () => DateTime.UtcNow;
        GremoryCaseStore.CurrentRealm = () => HnmoSeasonInstance.Current;
        GiftItemRegistry.ResetForTests();
    }

    [Test]
    public async Task StageCharacterRewardInContext_ReturnsNullForInvalidInputsAsync()
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext, Guid.NewGuid()).ConfigureAwait(false);
        var item = CreateJewel(player);

        // Missing account
        var savedAccount = player.Account;
        player.Account = null;
        Assert.That(GremoryCaseStore.StageCharacterRewardInContext(player, item, GremoryCaseSource.Other, 7, out var tag), Is.Null);
        Assert.That(tag, Is.Null);
        player.Account = savedAccount;

        // Missing item definition
        var savedDef = item.Definition;
        item.Definition = null;
        Assert.That(GremoryCaseStore.StageCharacterRewardInContext(player, item, GremoryCaseSource.Other, 7, out tag), Is.Null);
        Assert.That(tag, Is.Null);
        item.Definition = savedDef;

        // Empty account ID
        player.Account = new HNMO.Persistence.BasicModel.Account { Id = Guid.Empty, LoginName = "empty_acc" };
        Assert.That(GremoryCaseStore.StageCharacterRewardInContext(player, item, GremoryCaseSource.Other, 7, out tag), Is.Null);
        Assert.That(tag, Is.Null);
    }

    [Test]
    public async Task StageCharacterRewardInContext_StagesUnboundAndNoExpiryRewardsAsync()
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext, Guid.NewGuid()).ConfigureAwait(false);
        var accountId = Guid.NewGuid();
        player.Account = new HNMO.Persistence.BasicModel.Account { Id = accountId, LoginName = "stage_user" };
        var item = CreateJewel(player);

        var stagedWithExpiry = GremoryCaseStore.StageCharacterRewardInContext(player, item, GremoryCaseSource.Other, 7, out var boundTag);
        Assert.That(stagedWithExpiry, Is.Not.Null);
        Assert.That(boundTag, Is.Null);

        var (id, op) = stagedWithExpiry!.Value;
        Assert.That(id, Is.Not.EqualTo(Guid.Empty));
        Assert.That(op.Id, Is.EqualTo(id));
        Assert.That(op.AccountId, Is.EqualTo(accountId));
        Assert.That(op.Kind, Is.EqualTo(GremoryCaseStore.Kind));
        Assert.That(op.Source, Is.EqualTo("game"));
        Assert.That(op.PendingCount, Is.EqualTo(1));
        Assert.That(op.CreatedAt, Is.EqualTo(this._now));

        var reward = JsonSerializer.Deserialize<GremoryCaseReward>(op.Detail!, JsonOptions)!;
        var expectedNowMs = new DateTimeOffset(this._now, TimeSpan.Zero).ToUnixTimeMilliseconds();
        Assert.That(reward.Realm, Is.EqualTo(HnmoSeasonInstance.SeasonNine));
        Assert.That(reward.Storage, Is.EqualTo(GremoryCaseStorage.Character));
        Assert.That(reward.ReceivedAtUnixMs, Is.EqualTo(expectedNowMs));
        Assert.That(reward.ExpiresAtUnixMs, Is.EqualTo(expectedNowMs + (7L * 24 * 3600 * 1000)));
        Assert.That(reward.IsGift, Is.False);
        Assert.That(reward.Bound, Is.False);
        Assert.That(reward.Reason, Is.Empty);

        var stagedNoExpiry = GremoryCaseStore.StageCharacterRewardInContext(player, item, GremoryCaseSource.Other, 0, out _);
        Assert.That(stagedNoExpiry, Is.Not.Null);
        var noExpiryReward = JsonSerializer.Deserialize<GremoryCaseReward>(stagedNoExpiry!.Value.Operation.Detail!, JsonOptions)!;
        Assert.That(noExpiryReward.ExpiresAtUnixMs, Is.Null);
    }

    [Test]
    public async Task StageCharacterRewardInContext_PreservesBoundGiftMetadataAndDefaultsBlankReasonAsync()
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext, Guid.NewGuid()).ConfigureAwait(false);
        player.Account = new HNMO.Persistence.BasicModel.Account { Id = Guid.NewGuid(), LoginName = "bound_user" };
        var item = CreateJewel(player);
        var serial = item.EnsureSerial();
        GiftItemRegistry.Register(new GiftItemTag(serial, IsGift: true, IsBound: true, Guid.NewGuid(), "GiftBox", "gm_host", "   ", DateTimeOffset.UtcNow));

        var staged = GremoryCaseStore.StageCharacterRewardInContext(player, item, GremoryCaseSource.Other, 3, out var boundTag);
        Assert.That(staged, Is.Not.Null);
        Assert.That(boundTag, Is.Not.Null);
        Assert.That(boundTag!.GrantedBy, Is.EqualTo("gm_host"));

        var reward = JsonSerializer.Deserialize<GremoryCaseReward>(staged!.Value.Operation.Detail!, JsonOptions)!;
        Assert.That(reward.IsGift, Is.True);
        Assert.That(reward.Bound, Is.True);
        Assert.That(reward.GrantedBy, Is.EqualTo("gm_host"));
        Assert.That(reward.Reason, Is.EqualTo("Bound item"));
    }

    [Test]
    public async Task TryDeliverToGremoryCaseInTxAsync_HandlesEmptyMissingAndRefusedRollbackAsync()
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext, Guid.NewGuid()).ConfigureAwait(false);
        var accountId = Guid.NewGuid();
        player.Account = new HNMO.Persistence.BasicModel.Account { Id = accountId, LoginName = "auc_buyer" };
        var store = new InMemoryAuctionStore();
        var plugIn = new ItemAuctionPlugIn
        {
            StoreOverride = store,
            CommitForTests = (_, _) => ValueTask.FromResult<AssetCommitStatus?>(AssetCommitStatus.Refused),
        };

        var method = typeof(ItemAuctionPlugIn).GetMethod("TryDeliverToGremoryCaseInTxAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        Task<bool> InvokeAsync(AuctionDeliveryRecord rec) =>
            ((ValueTask<bool>)method.Invoke(plugIn, [player, store, rec, "auc_buyer", accountId, 7])!).AsTask();

        // Empty StorageId
        Assert.That(await InvokeAsync(MakeDelivery(Guid.Empty)).ConfigureAwait(false), Is.False);

        // Missing held storage
        Assert.That(await InvokeAsync(MakeDelivery(Guid.NewGuid())).ConfigureAwait(false), Is.False);

        // Empty held storage (no items)
        var emptyStorage = player.PersistenceContext.CreateNew<ItemStorage>();
        await player.SaveProgressAsync().ConfigureAwait(false);
        Assert.That(await InvokeAsync(MakeDelivery(emptyStorage.GetId())).ConfigureAwait(false), Is.False);

        // Valid held storage + refused commit -> rolls back staged AssetOperation
        var heldStorage = player.PersistenceContext.CreateNew<ItemStorage>();
        heldStorage.Items.Add(CreateJewel(player));
        await player.SaveProgressAsync().ConfigureAwait(false);

        var opsBefore = (await player.PersistenceContext.GetAsync<AssetOperation>().ConfigureAwait(false)).Count();
        Assert.That(await InvokeAsync(MakeDelivery(heldStorage.GetId())).ConfigureAwait(false), Is.False);
        var opsAfter = (await player.PersistenceContext.GetAsync<AssetOperation>().ConfigureAwait(false)).Count();
        Assert.That(opsAfter, Is.EqualTo(opsBefore), "refused commit must delete staged AssetOperation");
        Assert.That(await player.PersistenceContext.GetByIdAsync<ItemStorage>(heldStorage.GetId()).ConfigureAwait(false), Is.Not.Null);
    }

    [Test]
    public async Task TryDeliverToGremoryCaseInTxAsync_CommitsAndRemovesHeldStorageAsync()
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext, Guid.NewGuid()).ConfigureAwait(false);
        var accountId = Guid.NewGuid();
        player.Account = new HNMO.Persistence.BasicModel.Account { Id = accountId, LoginName = "auc_winner" };
        var store = new InMemoryAuctionStore();
        var plugIn = new ItemAuctionPlugIn
        {
            StoreOverride = store,
            CommitForTests = (_, _) => ValueTask.FromResult<AssetCommitStatus?>(AssetCommitStatus.Committed),
        };

        var heldStorage = player.PersistenceContext.CreateNew<ItemStorage>();
        heldStorage.Items.Add(CreateJewel(player));
        await player.SaveProgressAsync().ConfigureAwait(false);

        var method = typeof(ItemAuctionPlugIn).GetMethod("TryDeliverToGremoryCaseInTxAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var delivery = MakeDelivery(heldStorage.GetId());
        var ok = await ((ValueTask<bool>)method.Invoke(plugIn, [player, store, delivery, "auc_winner", accountId, 5])!).ConfigureAwait(false);

        Assert.That(ok, Is.True);
        var remaining = await player.PersistenceContext.GetByIdAsync<ItemStorage>(heldStorage.GetId()).ConfigureAwait(false);
        Assert.That(remaining, Is.Null, "held storage must be removed after commit");
    }

    private static AuctionDeliveryRecord MakeDelivery(Guid storageId) => new()
    {
        Id = Guid.NewGuid().ToString("N"),
        AuctionId = "auc-1",
        RecipientLogin = "auc_buyer",
        Item = new AuctionItemDto { StorageId = storageId },
    };

    private static Item CreateJewel(Player player)
    {
        var def = player.GameContext.Configuration.Items.FirstOrDefault(i => i.Group == 14 && i.Number == 13);
        if (def is null)
        {
            def = player.PersistenceContext.CreateNew<ItemDefinition>();
            def.Group = 14;
            def.Number = 13;
            def.Name = "Jewel of Bless";
            def.Width = 1;
            def.Height = 1;
            player.GameContext.Configuration.Items.Add(def);
        }

        var item = player.PersistenceContext.CreateNew<Item>();
        item.Definition = def;
        item.Durability = 1;
        return item;
    }
}
