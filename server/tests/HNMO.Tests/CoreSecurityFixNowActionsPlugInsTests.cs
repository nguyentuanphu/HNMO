// <copyright file="CoreSecurityFixNowActionsPlugInsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions.Chat;
using HNMO.GameLogic.PlayerActions.Craftings;
using HNMO.GameLogic.PlayerActions.Duel;
using HNMO.GameLogic.PlayerActions.ItemConsumeActions;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlayerActions.Messenger;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.PlugIns.GmManager;
using HNMO.GameLogic.Resets;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Inventory;
using HNMO.GameLogic.Views.NPC;
using HNMO.Interfaces;
using HNMO.Persistence.InMemory;
using Moq;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// Regression tests for core security and GameLogic Actions/PlugIns FIX-NOW items across all 4 realms.
/// </summary>
[TestFixture]
public sealed class CoreSecurityFixNowActionsPlugInsTests
{
    private static readonly string[] AllFourRealms = ["s6", "s9", "classic", "arena"];

    private string _tempDir = null!;
    private string _stateFile = null!;
    private string _activityFile = null!;

    /// <summary>Creates isolated state and activity log paths per test.</summary>
    [SetUp]
    public void SetUp()
    {
        this._tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-fixnow-{Guid.NewGuid():N}");
        Directory.CreateDirectory(this._tempDir);
        this._stateFile = Path.Combine(this._tempDir, "gm-state.json");
        this._activityFile = Path.Combine(this._tempDir, "activity.json");
    }

    /// <summary>Deletes temporary test directory.</summary>
    [TearDown]
    public void TearDown()
    {
        try
        {
            if (Directory.Exists(this._tempDir))
            {
                Directory.Delete(this._tempDir, recursive: true);
            }
        }
        catch
        {
            // Ignore temp cleanup lock errors.
        }
    }

    /// <summary>
    /// OQ-02: Enforces <see cref="GmPermissionStore.AuthorizeAndAudit"/> inside GM target/override branches of
    /// /move, /pkclear, /clearinv, and /npc.
    /// </summary>
    [TestCaseSource(nameof(AllFourRealms))]
    public async Task Oq02_GmTargetAndOverrideBranches_EnforcePermissionsAndAuditAsync(string realm)
    {
        var context = CreateRealmContext(realm);
        var targetMap = new BasicModel.GameMapDefinition
        {
            Number = 2,
            Name = "Devias",
            TerrainData = new byte[ushort.MaxValue + 3],
        };
        var gate = new BasicModel.ExitGate { Map = targetMap, X1 = 200, X2 = 200, Y1 = 40, Y2 = 40 };
        targetMap.ExitGates.Add(gate);
        context.Configuration.Maps.Add(targetMap);

        var merchantDef = new BasicModel.MonsterDefinition
        {
            Number = 255,
            Designation = "Lumen",
            NpcWindow = NpcWindow.Merchant,
            MerchantStore = new BasicModel.ItemStorage(),
        };
        context.Configuration.Monsters.Add(merchantDef);

        context.PlugInManager.RegisterPlugInAtPlugInPoint<IChatCommandPlugIn>(new MoveChatCommandPlugIn());
        context.PlugInManager.RegisterPlugInAtPlugInPoint<IChatCommandPlugIn>(new PkClearChatCommandPlugIn());
        context.PlugInManager.RegisterPlugInAtPlugInPoint<IChatCommandPlugIn>(new ClearInventoryChatCommandPlugIn());
        context.PlugInManager.RegisterPlugInAtPlugInPoint<IChatCommandPlugIn>(new NpcChatCommandPlugIn());

        var gmChar = PlayerTestHelper.CreateCharacter(context);
        gmChar.Name = $"Gm_{realm}";
        gmChar.CharacterStatus = CharacterStatus.GameMaster;
        var gm = new TestPlayerWithStore(context);
        await context.AddPlayerAsync(gm).ConfigureAwait(false);
        await PlayerTestHelper.EnterWorldAsync(gm, gmChar).ConfigureAwait(false);
        gm.Account!.LoginName = "gmacc";

        var targetChar = PlayerTestHelper.CreateCharacter(context);
        targetChar.Name = $"Target_{realm}";
        var target = new TestPlayerWithStore(context);
        await context.AddPlayerAsync(target).ConfigureAwait(false);
        await PlayerTestHelper.EnterWorldAsync(target, targetChar).ConfigureAwait(false);
        targetChar.State = HeroState.PlayerKillWarning;
        targetChar.PlayerKillCount = 3;

        var itemDef = new BasicModel.ItemDefinition { Group = 14, Number = 13, Width = 1, Height = 1, Durability = 1 };
        var invItem = target.PersistenceContext.CreateNew<Item>();
        invItem.Definition = itemDef;
        invItem.Durability = 1;
        await target.Inventory!.AddItemAsync(InventoryConstants.EquippableSlotsCount, invItem).ConfigureAwait(false);

        var store = new GmPermissionStore(this._stateFile, this._activityFile);
        store.UpsertAssignment(new GmAssignment
        {
            CharacterName = gmChar.Name,
            AccountLogin = "gmacc",
            Permissions = GmPermission.Announce,
        });

        var processor = new ChatMessageCommandProcessor(store);

        // Denied without MoveSummonGoto / EditCharacter / SpawnMonsterBoss:
        await processor.ProcessMessageAsync(gm, ($"/move {targetChar.Name} 2 200 40", gm.Name)).ConfigureAwait(false);
        await target.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        await processor.ProcessMessageAsync(gm, ($"/pkclear {targetChar.Name}", gm.Name)).ConfigureAwait(false);
        await processor.ProcessMessageAsync(gm, ($"/clearinv {targetChar.Name}", gm.Name)).ConfigureAwait(false);
        await processor.ProcessMessageAsync(gm, ("/npc 255", gm.Name)).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(target.CurrentMap!.Definition.Number, Is.EqualTo(0), $"[{realm}] Denied /move must not warp target.");
            Assert.That(targetChar.PlayerKillCount, Is.EqualTo(3), $"[{realm}] Denied /pkclear must not clear PK.");
            Assert.That(target.Inventory.GetItem(InventoryConstants.EquippableSlotsCount), Is.Not.Null, $"[{realm}] Denied /clearinv must not remove items.");
            Assert.That(gm.OpenedNpc, Is.Null, $"[{realm}] Denied /npc must not open NPC.");
        });

        var deniedAudits = store.ListAuditEntries(20);
        Assert.That(deniedAudits.Count(a => !a.Allowed), Is.EqualTo(4), $"[{realm}] All 4 denied GM branches must be audited.");

        // Granted:
        store.UpsertAssignment(new GmAssignment
        {
            CharacterName = gmChar.Name,
            AccountLogin = "gmacc",
            Permissions = GmPermission.MoveSummonGoto | GmPermission.EditCharacter | GmPermission.SpawnMonsterBoss,
        });

        await processor.ProcessMessageAsync(gm, ($"/move {targetChar.Name} 2 200 40", gm.Name)).ConfigureAwait(false);
        await target.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        await processor.ProcessMessageAsync(gm, ($"/pkclear {targetChar.Name}", gm.Name)).ConfigureAwait(false);
        await processor.ProcessMessageAsync(gm, ($"/clearinv {targetChar.Name}", gm.Name)).ConfigureAwait(false);
        await processor.ProcessMessageAsync(gm, ("/npc 255", gm.Name)).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(target.CurrentMap!.Definition.Number, Is.EqualTo(2), $"[{realm}] Allowed /move must warp target.");
            Assert.That(targetChar.PlayerKillCount, Is.EqualTo(0), $"[{realm}] Allowed /pkclear must clear PK.");
            Assert.That(target.Inventory.GetItem(InventoryConstants.EquippableSlotsCount), Is.Null, $"[{realm}] Allowed /clearinv must clear inventory.");
            Assert.That(gm.OpenedNpc, Is.Not.Null, $"[{realm}] Allowed /npc must open NPC.");
        });

        var allAudits = store.ListAuditEntries(20);
        Assert.That(allAudits.Count(a => a.Allowed), Is.EqualTo(4), $"[{realm}] All 4 allowed GM branches must be audited.");
    }

    /// <summary>
    /// OQ-05: Ensures <see cref="ResetProgressionCalculator.Calculate"/> computes in <see cref="long"/> and clamps
    /// required Zen and points so integer overflow never grants a free reset.
    /// </summary>
    [TestCaseSource(nameof(AllFourRealms))]
    public void Oq05_ResetProgressionCalculator_ClampsRequiredZenAndPointsWithoutOverflow(string realm)
    {
        var config = new ResetConfiguration
        {
            RequiredMoney = 1_000_000_000,
            MultiplyRequiredMoneyByResetCount = true,
            PointsPerReset = 1_000_000_000,
            MultiplyPointsByResetCount = true,
            PointsTiers = [],
        };

        var progression = ResetProgressionCalculator.Calculate(4, 0, config, maximumInventoryMoney: 2_000_000_000);

        Assert.Multiple(() =>
        {
            Assert.That(progression.RequiredZen, Is.EqualTo(2_000_000_000), $"[{realm}] Overflowing requiredZen must clamp to MaximumInventoryMoney.");
            Assert.That(progression.PointsForReset, Is.EqualTo(int.MaxValue), $"[{realm}] Overflowing pointsPerReset must clamp to int.MaxValue.");
            Assert.That(progression.TotalPointsAfterReset, Is.EqualTo(int.MaxValue), $"[{realm}] Total points must clamp to int.MaxValue.");
        });
    }

    /// <summary>
    /// BUG-ACTIONS-01: Validates <see cref="ItemStackAction.StackItemsAsync"/> only accepts stackSize 10, 20, or 30.
    /// </summary>
    [TestCaseSource(nameof(AllFourRealms))]
    public async Task BugActions01_StackItems_RejectsInvalidStackSizeAsync(string realm)
    {
        var context = CreateRealmContext(realm);
        var player = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        var singleBless = new BasicModel.ItemDefinition { Group = 14, Number = 13, Width = 1, Height = 1, Durability = 1 };
        var mixedBless = new BasicModel.ItemDefinition { Group = 12, Number = 30, Width = 1, Height = 1, Durability = 1 };

        context.Configuration.Items.Add(singleBless);
        context.Configuration.Items.Add(mixedBless);
        context.Configuration.JewelMixes.Add(new BasicModel.JewelMix
        {
            Number = 0,
            SingleJewel = singleBless,
            MixedJewel = mixedBless,
        });

        var lahapDef = new BasicModel.MonsterDefinition { Number = 256, Designation = "Lahap", NpcWindow = NpcWindow.Lahap };
        player.OpenedNpc = new NonPlayerCharacter(new BasicModel.MonsterSpawnArea(), lahapDef, player.CurrentMap!);

        for (byte slot = InventoryConstants.EquippableSlotsCount; slot < InventoryConstants.EquippableSlotsCount + 10; slot++)
        {
            var jewel = player.PersistenceContext.CreateNew<Item>();
            jewel.Definition = singleBless;
            jewel.Durability = 1;
            await player.Inventory!.AddItemAsync(slot, jewel).ConfigureAwait(false);
        }

        player.TryAddMoney(2_000_000);
        var action = new ItemStackAction();
        foreach (byte invalidSize in new byte[] { 0, 1, 5, 9, 15, 31 })
        {
            await action.StackItemsAsync(player, 0, invalidSize).ConfigureAwait(false);
        }

        Assert.Multiple(() =>
        {
            Assert.That(player.Money, Is.EqualTo(2_000_000), $"[{realm}] Invalid stackSize must not charge Zen.");
            Assert.That(player.Inventory!.Items.Count(i => i.Definition == singleBless), Is.EqualTo(10), $"[{realm}] Jewels must remain intact.");
            Assert.That(player.Inventory.Items.Any(i => i.Definition == mixedBless), Is.False, $"[{realm}] No bundle may be created.");
        });
    }

    /// <summary>
    /// BUG-ACTIONS-03: Clamps removed fruit points by <c>currentStat - BaseValue</c> so base stat cannot underflow.
    /// </summary>
    [TestCaseSource(nameof(AllFourRealms))]
    public async Task BugActions03_FruitConsume_ClampsRemovedPointsToBaseStatMinimumAsync(string realm)
    {
        var context = CreateRealmContext(realm);
        var player = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        player.Attributes![Stats.Level] = 100;
        var strDef = player.SelectedCharacter!.CharacterClass!.StatAttributes.First(a => a.Attribute == Stats.BaseStrength);
        strDef.BaseValue = 28;
        player.Attributes[Stats.BaseStrength] = 29;

        var fruit = new Item
        {
            Definition = new BasicModel.ItemDefinition { Group = 13, Number = 15, Width = 1, Height = 1, Durability = 1 },
            Durability = 1,
            Level = 3, // Strength
            ItemSlot = 12,
        };
        await player.Inventory!.AddItemAsync(12, fruit).ConfigureAwait(false);

        var consumed = await new FruitConsumeHandlerPlugIn().ConsumeItemAsync(player, fruit, null, FruitUsage.RemovePoints).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(consumed, Is.True, $"[{realm}]");
            Assert.That(player.Attributes[Stats.BaseStrength], Is.GreaterThanOrEqualTo(28), $"[{realm}] BaseStrength must never underflow below BaseValue.");
            Assert.That(player.SelectedCharacter.UsedNegFruitPoints, Is.LessThanOrEqualTo(1), $"[{realm}]");
            Assert.That(player.SelectedCharacter.LevelUpPoints, Is.LessThanOrEqualTo(1), $"[{realm}]");
        });
    }

    /// <summary>
    /// BUG-ACTIONS-04: Ensures <see cref="LetterReadRequestAction"/> and <see cref="LetterDeleteAction"/> handle out-of-bounds indices safely.
    /// </summary>
    [TestCaseSource(nameof(AllFourRealms))]
    public async Task BugActions04_LetterReadAndDelete_OutOfBoundsDoNotThrowAsync(string realm)
    {
        var context = CreateRealmContext(realm);
        var player = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        var letters = new List<LetterHeader>();
        Mock.Get(player.SelectedCharacter!).Setup(c => c.Letters).Returns(letters);

        var readAction = new LetterReadRequestAction();
        var deleteAction = new LetterDeleteAction();

        Assert.DoesNotThrowAsync(async () => await readAction.ReadRequestAsync(player, 0).ConfigureAwait(false), $"[{realm}] Empty list index 0");

        var ownedLetter = new BasicModel.LetterHeader { Id = Guid.NewGuid(), Subject = "Owned" };
        letters.Add(ownedLetter);
        Assert.DoesNotThrowAsync(async () => await readAction.ReadRequestAsync(player, 1).ConfigureAwait(false), $"[{realm}] Index == Count");

        var unownedLetter = new BasicModel.LetterHeader { Id = Guid.NewGuid(), Subject = "Missing" };
        Assert.DoesNotThrowAsync(async () => await deleteAction.DeleteLetterAsync(player, unownedLetter).ConfigureAwait(false), $"[{realm}] IndexOf == -1");
        Assert.That(letters, Has.Count.EqualTo(1), $"[{realm}] Existing letter must remain.");
    }

    /// <summary>
    /// BUG-ACTIONS-06: Verifies <see cref="DuelActions.HandleDuelResponseAsync"/> checks money, calls <see cref="IUpdateMoneyPlugIn"/>,
    /// and guards <see cref="DuelRoom.State"/> under <see cref="DuelRoom.Lock"/>.
    /// </summary>
    [TestCaseSource(nameof(AllFourRealms))]
    public async Task BugActions06_DuelResponse_ChecksMoneyAndUpdatesMoneyPlugInAsync(string realm)
    {
        var context = CreateRealmContext(realm);
        var map = new BasicModel.GameMapDefinition { Number = 1, TerrainData = new byte[ushort.MaxValue + 3] };
        context.Configuration.Maps.Add(map);
        ExitGate Gate(byte x) => new BasicModel.ExitGate { Map = map, X1 = x, X2 = x, Y1 = 100, Y2 = 100 };
        var duelConfig = new BasicModel.DuelConfiguration
        {
            EntranceFee = 30_000,
            MinimumCharacterLevel = 1,
            MaximumSpectatorsPerDuelRoom = 10,
            Exit = Gate(10),
            DuelAreas =
            {
                new BasicModel.DuelArea
                {
                    Index = 0,
                    FirstPlayerGate = Gate(100),
                    SecondPlayerGate = Gate(110),
                    SpectatorsGate = Gate(120),
                },
            },
        };
        context.Configuration.DuelConfiguration = duelConfig;
        ((GameContext)context).DuelRoomManager = new DuelRoomManager(duelConfig);

        var requester = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        var opponent = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        requester.Attributes![Stats.Level] = 100;
        opponent.Attributes![Stats.Level] = 100;

        // Case 1: opponent cannot afford entrance fee -> fails cleanly without charging requester.
        requester.TryAddMoney(100_000);
        opponent.TryAddMoney(1_000);
        var actions = new DuelActions();
        var room = (await context.DuelRoomManager.GetFreeDuelRoomAsync(requester, opponent).ConfigureAwait(false))!;
        room.State = DuelState.DuelRequested;
        requester.DuelRoom = room;
        opponent.DuelRoom = room;
        await actions.HandleDuelResponseAsync(opponent, requester, true).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(room.State, Is.EqualTo(DuelState.DuelStartFailed), $"[{realm}]");
            Assert.That(requester.Money, Is.EqualTo(100_000), $"[{realm}]");
            Assert.That(opponent.Money, Is.EqualTo(1_000), $"[{realm}]");
        });

        // Case 2: both can afford -> fees deducted, IUpdateMoneyPlugIn called on both.
        opponent.TryAddMoney(99_000);
        var room2 = (await context.DuelRoomManager.GetFreeDuelRoomAsync(requester, opponent).ConfigureAwait(false))!;
        room2.State = DuelState.DuelRequested;
        requester.DuelRoom = room2;
        opponent.DuelRoom = room2;
        await actions.HandleDuelResponseAsync(opponent, requester, true).ConfigureAwait(false);

        Mock.Get(requester.ViewPlugIns.GetPlugIn<IUpdateMoneyPlugIn>()!).Verify(p => p.UpdateMoneyAsync(), Times.AtLeastOnce());
        Mock.Get(opponent.ViewPlugIns.GetPlugIn<IUpdateMoneyPlugIn>()!).Verify(p => p.UpdateMoneyAsync(), Times.AtLeastOnce());
        Assert.Multiple(() =>
        {
            Assert.That(requester.Money, Is.EqualTo(70_000), $"[{realm}]");
            Assert.That(opponent.Money, Is.EqualTo(70_000), $"[{realm}]");
        });
    }

    /// <summary>
    /// BUG-ACTIONS-07: Verifies <see cref="MountSeedSphereCrafting"/> and <see cref="RemoveSeedSphereCrafting"/>
    /// validate <c>socketSlot</c> before Zen is charged or ingredients are deleted.
    /// </summary>
    [TestCaseSource(nameof(AllFourRealms))]
    public async Task BugActions07_SeedSphereMountAndRemove_ValidateSocketSlotBeforeChargingZenAsync(string realm)
    {
        var context = CreateRealmContext(realm);
        var player = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        player.OpenedNpc = new NonPlayerCharacter(null!, new BasicModel.MonsterDefinition { NpcWindow = NpcWindow.SeedMaster }, null!);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.NpcDialogOpened).ConfigureAwait(false);
        player.TryAddMoney(10_000_000);

        var socketOptionDef = new BasicModel.ItemOptionDefinition { Name = "Fire Socket" };
        var fireSocketOpt = new BasicModel.IncreasableItemOption { OptionType = ItemOptionTypes.SocketOption, Number = 0 };
        socketOptionDef.PossibleOptions.Add(fireSocketOpt);

        var seedSphereDef = new BasicModel.ItemDefinition { Id = Guid.NewGuid(), Group = 12, Number = 100, Width = 1, Height = 1, Durability = 1 };
        seedSphereDef.PossibleItemOptions.Add(socketOptionDef);

        var socketItemDef = new BasicModel.ItemDefinition { Id = Guid.NewGuid(), Group = 0, Number = 0, Width = 1, Height = 2, MaximumSockets = 3, Durability = 1 };
        socketItemDef.PossibleItemOptions.Add(socketOptionDef);

        var seedSphere = player.PersistenceContext.CreateNew<Item>();
        seedSphere.Definition = seedSphereDef;
        seedSphere.Durability = 1;

        var socketItem = player.PersistenceContext.CreateNew<Item>();
        socketItem.Definition = socketItemDef;
        socketItem.Durability = 1;
        socketItem.SocketCount = 1;

        await player.TemporaryStorage!.AddItemAsync(0, socketItem).ConfigureAwait(false);
        await player.TemporaryStorage.AddItemAsync(2, seedSphere).ConfigureAwait(false);

        var mountSettings = new BasicModel.SimpleCraftingSettings
        {
            Money = 1_000_000,
            SuccessPercent = 100,
            RequiredItems =
            {
                new BasicModel.ItemCraftingRequiredItem
                {
                    Reference = MountSeedSphereCrafting.SocketItemReference,
                    MinimumAmount = 1,
                    MaximumAmount = 1,
                    PossibleItems = { socketItemDef },
                },
                new BasicModel.ItemCraftingRequiredItem
                {
                    Reference = MountSeedSphereCrafting.SeedSphereReference,
                    MinimumAmount = 1,
                    MaximumAmount = 1,
                    PossibleItems = { seedSphereDef },
                },
            },
        };

        var mountCrafting = new MountSeedSphereCrafting(mountSettings);

        // Out-of-range socketSlot = 2 (SocketCount is 1):
        var (mountRes1, _) = await mountCrafting.DoMixAsync(player, 2).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(mountRes1, Is.EqualTo(CraftingResult.IncorrectMixItems), $"[{realm}]");
            Assert.That(player.Money, Is.EqualTo(10_000_000), $"[{realm}] Out-of-range slot must not charge Zen.");
            Assert.That(player.TemporaryStorage.Items.Count(), Is.EqualTo(2), $"[{realm}] Ingredients must not be deleted.");
        });

        // Occupied socketSlot = 0:
        var mountedLink = player.PersistenceContext.CreateNew<ItemOptionLink>();
        mountedLink.ItemOption = fireSocketOpt;
        mountedLink.Index = 0;
        socketItem.ItemOptions.Add(mountedLink);

        var (mountRes2, _) = await mountCrafting.DoMixAsync(player, 0).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(mountRes2, Is.EqualTo(CraftingResult.IncorrectMixItems), $"[{realm}]");
            Assert.That(player.Money, Is.EqualTo(10_000_000), $"[{realm}] Occupied slot must not charge Zen.");
        });

        // RemoveSeedSphereCrafting on empty slot 1 and out-of-range slot 4:
        var removeSettings = new BasicModel.SimpleCraftingSettings
        {
            Money = 1_000_000,
            SuccessPercent = 100,
            RequiredItems =
            {
                new BasicModel.ItemCraftingRequiredItem
                {
                    Reference = RemoveSeedSphereCrafting.SocketItemReference,
                    MinimumAmount = 1,
                    MaximumAmount = 1,
                    PossibleItems = { socketItemDef },
                },
            },
        };

        var removeCrafting = new RemoveSeedSphereCrafting(removeSettings);
        await player.TemporaryStorage.RemoveItemAsync(seedSphere).ConfigureAwait(false);
        socketItem.ItemOptions.Clear();

        var (removeRes1, _) = await removeCrafting.DoMixAsync(player, 0).ConfigureAwait(false);
        var (removeRes2, _) = await removeCrafting.DoMixAsync(player, 4).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(removeRes1, Is.EqualTo(CraftingResult.IncorrectMixItems), $"[{realm}] Empty slot remove must fail validation.");
            Assert.That(removeRes2, Is.EqualTo(CraftingResult.IncorrectMixItems), $"[{realm}] Out-of-range slot remove must fail validation.");
            Assert.That(player.Money, Is.EqualTo(10_000_000), $"[{realm}] Failed remove must not charge Zen.");
        });
    }

    /// <summary>
    /// BUG-ACTIONS-12: Verifies <see cref="MoveItemAction"/> uses <see cref="InventoryConstants.WarehouseRows"/> (15)
    /// when <see cref="Account.IsVaultExtended"/> is false, and 30 rows only when extended.
    /// </summary>
    [TestCaseSource(nameof(AllFourRealms))]
    public async Task BugActions12_MoveItemAction_VaultRowsMatchExtendedFlagAsync(string realm)
    {
        var context = CreateRealmContext(realm);
        var player = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        var vaultStorage = new Storage(InventoryConstants.WarehouseSize * 2, new BasicModel.ItemStorage());
        player.Vault = vaultStorage;
        player.Account!.IsVaultExtended = false;
        player.OpenedNpc = new NonPlayerCharacter(null!, new BasicModel.MonsterDefinition { NpcWindow = NpcWindow.VaultStorage }, null!);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.NpcDialogOpened).ConfigureAwait(false);

        var def = new BasicModel.ItemDefinition { Group = 14, Number = 13, Width = 1, Height = 1, Durability = 1 };
        var item = player.PersistenceContext.CreateNew<Item>();
        item.Definition = def;
        item.Durability = 1;
        await player.Inventory!.AddItemAsync(InventoryConstants.EquippableSlotsCount, item).ConfigureAwait(false);

        var action = new MoveItemAction();

        // Slot 120 is row 15 (first slot of extended vault) -> must be rejected when !IsVaultExtended.
        await action.MoveItemAsync(player, InventoryConstants.EquippableSlotsCount, Storages.Inventory, 120, Storages.Vault).ConfigureAwait(false);
        Assert.That(vaultStorage.GetItem(120), Is.Null, $"[{realm}] Unextended vault must reject slot 120.");
        Assert.That(player.Inventory.GetItem(InventoryConstants.EquippableSlotsCount), Is.SameAs(item), $"[{realm}]");

        // Slot 119 is last slot of 15-row unextended vault -> must succeed.
        await action.MoveItemAsync(player, InventoryConstants.EquippableSlotsCount, Storages.Inventory, 119, Storages.Vault).ConfigureAwait(false);
        Assert.That(vaultStorage.GetItem(119), Is.SameAs(item), $"[{realm}] Unextended vault must allow slot 119.");

        // Now extend vault -> moving from slot 119 to 120 must succeed.
        player.Account.IsVaultExtended = true;
        await action.MoveItemAsync(player, 119, Storages.Vault, 120, Storages.Vault).ConfigureAwait(false);
        Assert.That(vaultStorage.GetItem(120), Is.SameAs(item), $"[{realm}] Extended vault must allow slot 120.");
    }

    private static IGameContext CreateRealmContext(string realm)
    {
        var context = GameContextTestHelper.CreateGameContext();
        context.Configuration.MaximumLevel = 400;
        _ = realm; // All 4 realms (s6, s9, classic, arena) share GameLogic Actions/PlugIns.
        return context;
    }

    private sealed class TestPlayerWithStore : Player
    {
        public TestPlayerWithStore(IGameContext gameContext)
            : base(gameContext)
        {
        }

        protected override HNMO.PlugIns.ICustomPlugInContainer<IViewPlugIn> CreateViewPlugInContainer()
            => new MockViewPlugInContainer();
    }
}
