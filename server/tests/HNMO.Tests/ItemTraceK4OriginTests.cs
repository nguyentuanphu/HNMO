// <copyright file="ItemTraceK4OriginTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.Reflection;
using System.Threading;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlugIns.Arena;
using HNMO.GameLogic.PlugIns.GiftCodes;
using HNMO.GameLogic.PlugIns.ItemStacks;
using HNMO.GameLogic.PlugIns.Missions;
using HNMO.GameLogic.PlugIns.Qol;
using HNMO.GameLogic.PlugIns.SeasonNineSystems;
using HNMO.Interfaces;
using HNMO.Persistence;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>
/// K4 origins of the remaining sources (owner rule of 12 Dec 2026: every item gets an origin): missions, mining, stack
/// splits and jewel stacks, Muun system, arena template gear, bot potions, and the gift code coins claim.
/// </summary>
[TestFixture]
[NonParallelizable]
public class ItemTraceK4OriginTests
{
    /// <summary>Starts every test with an empty registry.</summary>
    [SetUp]
    public void SetUp()
    {
        ItemTraceRegistry.ResetForTests();
        GiftCodeClaimAudit.Sink = null;
    }

    /// <summary>Leaves an empty registry.</summary>
    [TearDown]
    public void TearDown()
    {
        ItemTraceRegistry.ResetForTests();
        GiftCodeClaimAudit.Sink = null;
    }

    /// <summary>A mission reward item gets a Mission origin with the reward's reference.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AMissionRewardGetsAnOriginAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.GameContext.Configuration.Items.Add(new HNMO.Persistence.BasicModel.ItemDefinition { Group = 14, Number = 13, Name = "Jewel of Bless", Width = 1, Height = 1, Durability = 1 });
        var reward = new MissionReward { Items = [new MissionItemReward { Group = 14, Number = 13, Level = 0 }] };
        var plugIn = new MissionsPlugIn { CommitForTests = (_, _) => ValueTask.FromResult<HNMO.Persistence.AssetCommitStatus?>(HNMO.Persistence.AssetCommitStatus.Committed) };
        var give = typeof(MissionsPlugIn).GetMethod("GiveRewardOnceAsync", BindingFlags.NonPublic | BindingFlags.Instance)!;

        var (result, _) = await ((ValueTask<(MissionClaimResult Result, bool KeepClaimed)>)give.Invoke(plugIn, [player, "k4login", reward, "daily:k4", "test", DateTime.UtcNow])!).ConfigureAwait(false);

        Assert.That(result, Is.EqualTo(MissionClaimResult.Ok));
        var origin = await K4Trace.OriginAsync(player.Inventory!.Items.Single()).ConfigureAwait(false);
        Assert.That(origin?.SourceKind, Is.EqualTo(ItemOriginKinds.Mission));
        Assert.That(origin!.SourceDetail, Does.Contain("daily:k4"));
    }

    /// <summary>An item mined with /mine gets a Qol origin.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AMinedItemGetsAnOriginAsync()
    {
        var state = Path.Combine(Path.GetTempPath(), $"hnmo-k4-qol-{Guid.NewGuid():N}.json");
        try
        {
            var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
            player.GameContext.Configuration.Items.Add(new HNMO.Persistence.BasicModel.ItemDefinition { Group = 14, Number = 22, Name = "Jewel of Creation", Width = 1, Height = 1, Durability = 1 });
            var pick = player.PersistenceContext.CreateNew<Item>();
            pick.Definition = new HNMO.Persistence.BasicModel.ItemDefinition { Group = 14, Number = 199, Durability = 10, Width = 1, Height = 2 };
            pick.Durability = 10;
            await player.Inventory!.AddItemAsync(12, pick).ConfigureAwait(false);
            var qol = new QolPlugIn(TimeProvider.System)
            {
                Configuration = new QolConfiguration
                {
                    Enabled = true,
                    FileName = state,
                    MiningEnabled = true,
                    MiningCooldownSeconds = 10,
                    MiningAllowedMapNumbers = [0],
                    MiningRequiredItemGroup = 14,
                    MiningRequiredItemNumber = 199,
                    MiningRewards = [new MiningRewardEntry { Weight = 100, NameEn = "Creation", NameVi = "Creation", ItemGroup = 14, ItemNumber = 22 }],
                },
            };

            Assert.That(await qol.HandleMineCommandAsync(player).ConfigureAwait(false), Is.True);

            var mined = player.Inventory.Items.Single(i => i.Definition!.Number == 22);
            Assert.That((await K4Trace.OriginAsync(mined).ConfigureAwait(false))?.SourceKind, Is.EqualTo(ItemOriginKinds.Qol));
        }
        finally
        {
            File.Delete(state);
        }
    }

    /// <summary>A stack split gets a Split origin naming the parent stack's serial, so the trace links them.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AStackSplitNamesItsParentAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var stack = player.PersistenceContext.CreateNew<Item>();
        stack.Definition = new HNMO.Persistence.BasicModel.ItemDefinition { Group = 14, Number = 3, Name = "Large Healing Potion", Width = 1, Height = 1, Durability = 255 };
        stack.Durability = 5;
        await player.Inventory!.AddItemAsync(20, stack).ConfigureAwait(false);
        Guid? partSerialAtSave = null;
        K4Trace.SaveNotDoneContext.Install(player, () =>
        {
            partSerialAtSave = player.Inventory.Items.FirstOrDefault(i => i != stack)?.Serial;
            return false;
        });

        var (success, _) = await new ItemStackPlugIn().SplitAsync(player, inVault: false, 20, 2).ConfigureAwait(false);

        Assert.That(success, Is.True);
        var part = player.Inventory.Items.Single(i => i != stack);
        Assert.That(partSerialAtSave, Is.Not.Null.And.EqualTo(part.Serial), "the part's serial is saved with it");
        var origin = await K4Trace.OriginAsync(part).ConfigureAwait(false);
        Assert.That(origin?.SourceKind, Is.EqualTo(ItemOriginKinds.Split));
        Assert.That(stack.Serial, Is.Not.Null);
        Assert.That(origin!.SourceDetail, Does.Contain(stack.Serial!.Value.ToString("N")));
    }

    /// <summary>A split which isn't saved, or finds no free slot, gives no item and writes no origin.</summary>
    /// <param name="fullBag">Whether the bag is full (else the save isn't done).</param>
    /// <returns>The task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task ASplitWhichDoesNotHappenWritesNoOriginAsync(bool fullBag)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var stack = player.PersistenceContext.CreateNew<Item>();
        stack.Definition = new HNMO.Persistence.BasicModel.ItemDefinition { Group = 14, Number = 3, Name = "Large Healing Potion", Width = 1, Height = 1, Durability = 255 };
        stack.Durability = 5;
        await player.Inventory!.AddItemAsync(20, stack).ConfigureAwait(false);
        if (fullBag)
        {
            await K4Trace.FillBagAsync(player).ConfigureAwait(false);
        }
        else
        {
            K4Trace.SaveNotDoneContext.Install(player, () => true);
        }

        var (success, _) = await new ItemStackPlugIn().SplitAsync(player, inVault: false, 20, 2).ConfigureAwait(false);

        Assert.That(success, Is.False);
        Assert.That(stack.Durability, Is.EqualTo(5), "the stack is unchanged");
        Assert.That(await K4Trace.QueuedAsync().ConfigureAwait(false), Is.Zero, "no origin");
    }

    /// <summary>A mission reward that doesn't fit (bag or zen full) gives nothing and writes no origin.</summary>
    /// <param name="zenFull">Whether the zen is full (else the bag is).</param>
    /// <returns>The task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task AMissionRewardWhichDoesNotFitWritesNoOriginAsync(bool zenFull)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.GameContext.Configuration.Items.Add(new HNMO.Persistence.BasicModel.ItemDefinition { Group = 14, Number = 13, Name = "Jewel of Bless", Width = 1, Height = 1, Durability = 1 });
        var reward = new MissionReward { Items = [new MissionItemReward { Group = 14, Number = 13, Level = 0 }] };
        if (zenFull)
        {
            player.GameContext.Configuration.MaximumInventoryMoney = 100;
            player.Money = 100;
            reward.Zen = 50;
        }
        else
        {
            await K4Trace.FillBagAsync(player).ConfigureAwait(false);
        }

        var plugIn = new MissionsPlugIn { CommitForTests = (_, _) => ValueTask.FromResult<HNMO.Persistence.AssetCommitStatus?>(HNMO.Persistence.AssetCommitStatus.Committed) };
        var give = typeof(MissionsPlugIn).GetMethod("GiveRewardOnceAsync", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var (result, _) = await ((ValueTask<(MissionClaimResult Result, bool KeepClaimed)>)give.Invoke(plugIn, [player, "k4login", reward, "daily:k4", "test", DateTime.UtcNow])!).ConfigureAwait(false);

        Assert.That(result, Is.EqualTo(zenFull ? MissionClaimResult.ZenFull : MissionClaimResult.BagFull));
        Assert.That(player.Inventory!.Items.Any(i => i.Definition!.Number == 13), Is.False, "no reward item");
        Assert.That(await K4Trace.QueuedAsync().ConfigureAwait(false), Is.Zero, "no origin");
    }

    /// <summary>
    /// The starting items of a new character get their origin only once the character is saved. A save that fails
    /// (like a taken name, IX_Character_Name) gives no character and writes no origin; the item still has its serial.
    /// </summary>
    /// <param name="saveFails">Whether the save fails.</param>
    /// <returns>The task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task StartingItemsGetAnOriginOnlyOnceTheCharacterIsSavedAsync(bool saveFails)
    {
        var context = GameContextTestHelper.CreateGameContext();
        var characterClass = new HNMO.Persistence.BasicModel.CharacterClass { Number = 1, CanGetCreated = true, IsActive = true, HomeMap = context.Configuration.Maps.Single() };
        context.Configuration.CharacterClasses.Add(characterClass);
        context.Configuration.MaximumCharactersPerAccount = 5;
        context.Configuration.Items.Add(new HNMO.Persistence.BasicModel.ItemDefinition { Group = 4, Number = 15, Name = "Arrows", Width = 1, Height = 1, Durability = 255 });
        var starting = new StartingArrowsPlugIn();
        context.PlugInManager.RegisterPlugInAtPlugInPoint<HNMO.GameLogic.PlugIns.ICharacterCreatedPlugIn>(starting);
        var player = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        await player.SetSelectedCharacterAsync(null).ConfigureAwait(false);
        var characters = new List<Character>();
        Mock.Get(player.Account!).Setup(a => a.Characters).Returns(characters);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false);
        CashShopActionsTest.SaveFailingContext.Install(player, () => saveFails);

        await new HNMO.GameLogic.PlayerActions.Character.CreateCharacterAction().CreateCharacterAsync(player, "Arrowhero", characterClass.Number).ConfigureAwait(false);

        Assert.That(starting.Created?.Serial, Is.Not.Null, "the plug-in gave the item its serial");
        var origin = await K4Trace.OriginAsync(starting.Created).ConfigureAwait(false);
        if (saveFails)
        {
            Assert.That(characters, Is.Empty, "no character");
            Assert.That(origin, Is.Null, "a failed save writes no origin");
            Assert.That(await K4Trace.QueuedAsync().ConfigureAwait(false), Is.Zero);
        }
        else
        {
            Assert.That(characters.Single().Name, Is.EqualTo("Arrowhero"));
            Assert.That(origin?.SourceKind, Is.EqualTo(ItemOriginKinds.Starting));
            Assert.That((origin!.OwnerAccount, origin.OwnerCharacter), Is.EqualTo((player.Account!.LoginName, "Arrowhero")));
        }
    }

    /// <summary>
    /// Ten jewels stacked into a bundle: each jewel gets a Delete move, the bundle a Stack origin naming them; unstacking
    /// deletes the bundle and gives each jewel a Split origin naming the bundle.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AJewelStackAndUnstackAreLinkedAsync()
    {
        var context = GameContextTestHelper.CreateGameContext([]);
        var player = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        var single = new HNMO.Persistence.BasicModel.ItemDefinition { Group = 14, Number = 13, Name = "Jewel of Bless", Width = 1, Height = 1, Durability = 1 };
        var mixed = new HNMO.Persistence.BasicModel.ItemDefinition { Group = 12, Number = 30, Name = "Bundle of Bless", Width = 1, Height = 1, Durability = 1 };
        context.Configuration.Items.Add(single);
        context.Configuration.Items.Add(mixed);
        context.Configuration.JewelMixes.Add(new HNMO.Persistence.BasicModel.JewelMix { Number = 0, SingleJewel = single, MixedJewel = mixed });
        var lahap = new HNMO.Persistence.BasicModel.MonsterDefinition { Number = 256, Designation = "Lahap", NpcWindow = HNMO.DataModel.Configuration.NpcWindow.Lahap };
        player.OpenedNpc = new NonPlayerCharacter(new HNMO.Persistence.BasicModel.MonsterSpawnArea { X1 = 10, X2 = 10, Y1 = 10, Y2 = 10 }, lahap, player.CurrentMap!);
        player.TryAddMoney(10_000_000);
        var jewels = new List<Item>();
        for (byte i = 0; i < 10; i++)
        {
            var jewel = player.PersistenceContext.CreateNew<Item>();
            jewel.Definition = single;
            jewel.Durability = 1;
            await player.Inventory!.AddItemAsync((byte)(InventoryConstants.EquippableSlotsCount + i), jewel).ConfigureAwait(false);
            jewels.Add(jewel);
        }

        await new ItemStackAction().StackItemsAsync(player, 0, 10).ConfigureAwait(false);

        var bundle = player.Inventory!.Items.Single(i => i.Definition == mixed);
        var bundleOrigin = await K4Trace.OriginAsync(bundle).ConfigureAwait(false);
        Assert.That(bundleOrigin?.SourceKind, Is.EqualTo(ItemOriginKinds.Stack));
        Assert.That(bundleOrigin!.SourceDetail, Does.Contain("bundle"));
        Assert.That(bundleOrigin!.SourceDetail, Does.Contain(jewels[0].Serial!.Value.ToString("N")));
        Assert.That(await K4Trace.MovesAsync(jewels[0].Serial!.Value).ConfigureAwait(false), Is.EqualTo(new[] { ItemMoveKinds.Delete }));

        await new ItemStackAction().UnstackItemsAsync(player, 0, bundle.ItemSlot).ConfigureAwait(false);

        var back = player.Inventory.Items.Where(i => i.Definition == single).ToList();
        Assert.That(back, Has.Count.EqualTo(10));
        var backOrigin = await K4Trace.OriginAsync(back[0]).ConfigureAwait(false);
        Assert.That(backOrigin?.SourceKind, Is.EqualTo(ItemOriginKinds.Split));
        Assert.That(backOrigin!.SourceDetail, Does.Contain(bundle.Serial!.Value.ToString("N")));
        Assert.That(await K4Trace.MovesAsync(bundle.Serial!.Value).ConfigureAwait(false), Is.EqualTo(new[] { ItemMoveKinds.Delete }));
    }

    /// <summary>An item the Muun system gives (not the exchange) gets a Muun origin.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AMuunSystemItemGetsAnOriginAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var definition = new HNMO.Persistence.BasicModel.ItemDefinition { Group = 16, Number = 2, Name = "Muun", Width = 1, Height = 1, Durability = 1 };
        var add = typeof(MuunCompanion).GetMethod("AddAsync", BindingFlags.NonPublic | BindingFlags.Static)!;

        var item = await ((ValueTask<Item?>)add.Invoke(null, [player, definition, (byte)0, (byte)20, false])!).ConfigureAwait(false);

        var origin = await K4Trace.OriginAsync(item).ConfigureAwait(false);
        Assert.That(origin?.SourceKind, Is.EqualTo(ItemOriginKinds.Muun));
        Assert.That(origin!.SourceDetail, Is.EqualTo("Muun system"));
    }

    /// <summary>The gear of an arena character template gets an Arena origin.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ArenaTemplateGearGetsAnOriginAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.GameContext.Configuration.Items.Add(new HNMO.Persistence.BasicModel.ItemDefinition { Group = 14, Number = 3, Name = "Large Healing Potion", Width = 1, Height = 1, Durability = 255 });
        var inventory = new HNMO.Persistence.BasicModel.ItemStorage();
        var addItem = typeof(ArenaPlugIn).GetMethod("AddItem", BindingFlags.NonPublic | BindingFlags.Instance)!;

        addItem.Invoke(new ArenaPlugIn(), [player, inventory, player.GameContext.Configuration, new ArenaTemplateItem { Slot = 12, Group = 14, Number = 3, Durability = 20 }]);

        Assert.That((await K4Trace.OriginAsync(inventory.Items.Single()).ConfigureAwait(false))?.SourceKind, Is.EqualTo(ItemOriginKinds.Arena));
    }

    /// <summary>The emergency potions a bot conjures get a Bot origin.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task BotEmergencyPotionsGetAnOriginAsync()
    {
        var context = GameContextTestHelper.CreateGameContext();
        context.Configuration.Items.Add(new HNMO.Persistence.BasicModel.ItemDefinition { Group = 14, Number = 3, Name = "Large Healing Potion", Width = 1, Height = 1, Durability = 255 });
        var bot = await PlayerTestHelper.CreateOfflineLevelingPlayerAsync(context).ConfigureAwait(false);
        await using var navigator = new BotNavigator(bot);
        var ensure = typeof(BotNavigator).GetMethod("EnsurePotionStackAsync", BindingFlags.NonPublic | BindingFlags.Instance)!;

        await ((ValueTask)ensure.Invoke(navigator, [3])!).ConfigureAwait(false);

        var potion = bot.Inventory!.Items.First(i => i.Definition is { Group: 14, Number: 3 });
        var origin = await K4Trace.OriginAsync(potion).ConfigureAwait(false);
        Assert.That(origin?.SourceKind, Is.EqualTo(ItemOriginKinds.Bot));
        Assert.That(origin!.SourceDetail, Is.EqualTo("Bot emergency potions"));
    }

    /// <summary>
    /// The coins of a gift code, once given, are handed to the claim audit with the code's admin and the amount; coins
    /// that were already given (control) are not handed over again.
    /// </summary>
    /// <param name="alreadyGiven">Whether the coins were given before.</param>
    /// <returns>The task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task GiftCodeCoinsAreHandedToTheClaimAuditAsync(bool alreadyGiven)
    {
        var claims = new List<GiftCodeClaim>();
        GiftCodeClaimAudit.Sink = (claim, _) =>
        {
            lock (claims)
            {
                claims.Add(claim);
            }

            return ValueTask.CompletedTask;
        };
        var playerContext = new Mock<IPlayerContext>();
        playerContext.Setup(c => c.GetCashShopCoinGrantByReferenceAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(alreadyGiven ? new CashShopCoinGrant() : null);
        playerContext.Setup(c => c.GetAccountIdByLoginNameAsync("k4coins", It.IsAny<CancellationToken>())).ReturnsAsync(Guid.NewGuid());
        playerContext.Setup(c => c.CreateNew<CashShopCoinGrant>(It.IsAny<object?[]>())).Returns(new CashShopCoinGrant());
        playerContext.Setup(c => c.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);
        var persistence = new Mock<IPersistenceContextProvider>();
        persistence.Setup(p => p.CreateNewPlayerContext(It.IsAny<GameConfiguration>())).Returns(playerContext.Object);
        var gameContext = new Mock<IGameContext>();
        gameContext.Setup(g => g.PersistenceContextProvider).Returns(persistence.Object);
        gameContext.Setup(g => g.Configuration).Returns(new HNMO.Persistence.BasicModel.GameConfiguration());
        gameContext.Setup(g => g.LoggerFactory).Returns(NullLoggerFactory.Instance);
        gameContext.Setup(g => g.GetPlayersAsync()).Returns(ValueTask.FromResult<IList<Player>>(new List<Player>()));
        var store = Path.Combine(Path.GetTempPath(), $"hnmo-k4-giftcodes-{Guid.NewGuid():N}.json");
        try
        {
            var plugIn = new GiftCodesPlugIn { Configuration = new GiftCodesConfiguration { FileName = store } };
            var coins = new GiftCodePendingCoins { Reference = "r9", Login = "k4coins", CoinType = CashShopCoinType.WCoinC, Amount = 250, Reason = "Gift code LAUNCH", Code = "LAUNCH", GrantedBy = "host-admin" };

            await plugIn.GiveCoinsAsync(gameContext.Object, coins).ConfigureAwait(false);
            await GiftCodeClaimAudit.FlushAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);

            if (alreadyGiven)
            {
                Assert.That(claims, Is.Empty);
            }
            else
            {
                var claim = claims.Single();
                Assert.That((claim.GrantedBy, claim.CoinCount, claim.ItemCount, claim.Code), Is.EqualTo(("host-admin", 250L, 0L, "LAUNCH")));
            }
        }
        finally
        {
            File.Delete(store);
        }
    }

    /// <summary>
    /// Bulk origin queuing respects cancellation and a max-wait deadline when the trace writer is stalled.
    /// </summary>
    /// <param name="cancel">Whether to cancel the token (else hit the deadline).</param>
    /// <returns>The task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task RecordOriginsAsyncHonorsCancellationAndDeadlineWhenQueueIsFullAsync(bool cancel)
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var store = new Mock<IItemTraceStore>();
        store.Setup(s => s.WriteBatchAsync(
                It.IsAny<IReadOnlyList<ItemOriginRecord>>(),
                It.IsAny<IReadOnlyList<ItemTraceEvent>>(),
                It.IsAny<CancellationToken>()))
            .Returns(gate.Task);
        ItemTraceRegistry.Configure(store.Object);

        string? problem = null;
        ItemTraceRegistry.OnWriteProblem = (msg, _) => problem = msg;
        try
        {
            var fillCount = ItemTraceRegistry.QueueCapacity - ItemTraceRegistry.BulkChunkSize + 100;
            for (var i = 0; i < fillCount; i++)
            {
                ItemTraceRegistry.RecordOrigin(new ItemOriginRecord(Guid.NewGuid(), ItemOriginKinds.Import, "fill", null, null, null, null, DateTime.UtcNow, 14, 3, 0, "Potion", null, null, null));
            }

            var extra = new[]
            {
                new ItemOriginRecord(Guid.NewGuid(), ItemOriginKinds.Import, "extra", null, null, null, null, DateTime.UtcNow, 14, 3, 0, "Potion", null, null, null),
            };

            if (cancel)
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));
                Assert.CatchAsync<OperationCanceledException>(async () =>
                    await ItemTraceRegistry.RecordOriginsAsync(extra, cts.Token, TimeSpan.FromSeconds(10)).ConfigureAwait(false));
            }
            else
            {
                await ItemTraceRegistry.RecordOriginsAsync(extra, CancellationToken.None, TimeSpan.FromMilliseconds(50)).ConfigureAwait(false);
                Assert.That(problem, Does.Contain("timed out"));
            }
        }
        finally
        {
            ItemTraceRegistry.OnWriteProblem = null;
            gate.TrySetResult();
        }
    }

    /// <summary>
    /// Pending origins on account vault items are committed when <see cref="Player.SaveProgressAsync"/> succeeds,
    /// and kept uncommitted when it returns <see langword="false"/>.
    /// </summary>
    /// <param name="saveSucceeds">Whether the save succeeds.</param>
    /// <returns>The task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task SaveProgressCommitsPendingVaultOriginsOnlyOnSuccessAsync(bool saveSucceeds)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var vault = player.PersistenceContext.CreateNew<ItemStorage>();
        Mock.Get(player.Account!).Setup(a => a.Vault).Returns(vault);
        var vaultItem = player.PersistenceContext.CreateNew<Item>();
        vaultItem.Definition = new HNMO.Persistence.BasicModel.ItemDefinition { Group = 14, Number = 13, Name = "Jewel of Bless", Width = 1, Height = 1, Durability = 1 };
        vaultItem.ItemSlot = 0;
        vault.Items.Add(vaultItem);
        ItemTraceHelper.RecordOriginAfterSave(vaultItem, ItemOriginKinds.Starting, "Vault starter", player.Account!.LoginName, null);

        K4Trace.SaveNotDoneContext.Install(player, () => !saveSucceeds);
        var saved = await player.SaveProgressAsync().ConfigureAwait(false);

        Assert.That(saved, Is.EqualTo(saveSucceeds));
        var origin = await K4Trace.OriginAsync(vaultItem).ConfigureAwait(false);
        if (saveSucceeds)
        {
            Assert.That(origin?.SourceKind, Is.EqualTo(ItemOriginKinds.Starting));
        }
        else
        {
            Assert.That(origin, Is.Null);
        }
    }

    /// <summary>
    /// When <see cref="Player.SaveProgressAsync"/> returns <see langword="false"/> during character creation,
    /// the character is discarded and its pending starting-item origins are never committed on a later save.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CreateCharacterDiscardsPendingOriginsWhenSaveReturnsFalseAsync()
    {
        var context = GameContextTestHelper.CreateGameContext();
        var characterClass = new HNMO.Persistence.BasicModel.CharacterClass { Number = 1, CanGetCreated = true, IsActive = true, HomeMap = context.Configuration.Maps.Single() };
        context.Configuration.CharacterClasses.Add(characterClass);
        context.Configuration.MaximumCharactersPerAccount = 5;
        context.Configuration.Items.Add(new HNMO.Persistence.BasicModel.ItemDefinition { Group = 4, Number = 15, Name = "Arrows", Width = 1, Height = 1, Durability = 255 });
        var starting = new StartingArrowsPlugIn();
        context.PlugInManager.RegisterPlugInAtPlugInPoint<HNMO.GameLogic.PlugIns.ICharacterCreatedPlugIn>(starting);
        var player = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        await player.SetSelectedCharacterAsync(null).ConfigureAwait(false);
        var characters = new List<Character>();
        Mock.Get(player.Account!).Setup(a => a.Characters).Returns(characters);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false);
        K4Trace.SaveNotDoneContext.Install(player, () => true);

        await new HNMO.GameLogic.PlayerActions.Character.CreateCharacterAction().CreateCharacterAsync(player, "UnsavedHero", characterClass.Number).ConfigureAwait(false);

        Assert.That(characters, Is.Empty);
        Assert.That(starting.Created, Is.Not.Null);
        Assert.That(await K4Trace.OriginAsync(starting.Created).ConfigureAwait(false), Is.Null);
        Assert.That(await K4Trace.QueuedAsync().ConfigureAwait(false), Is.Zero);
    }

    /// <summary>Gives every new character arrows (any class) and keeps the item it made.</summary>
    [System.Runtime.InteropServices.Guid("6E1B7C1A-4D2F-4F0B-9B5E-2B7D4C3A9E11")]
    private sealed class StartingArrowsPlugIn : HNMO.Persistence.Initialization.PlugIns.CharacterCreated.AddInitialItemPlugInBase
    {
        public StartingArrowsPlugIn()
            : base(null, 4, 15, 0)
        {
        }

        /// <summary>Gets the item made for the last character.</summary>
        public Item? Created { get; private set; }

        /// <inheritdoc />
        protected override Item? CreateItem(IContext persistenceContext, GameConfiguration gameConfiguration, Microsoft.Extensions.Logging.ILogger logger)
            => this.Created = base.CreateItem(persistenceContext, gameConfiguration, logger);
    }
}
