// <copyright file="MapChangeDuringCraftingTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlayerActions.MiniGames;
using HNMO.GameLogic.PlayerActions.Skills;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.World;
using HNMO.Persistence;
using HNMO.PlugIns;
using Moq;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// Tests that a map change ends the crafting dialog, whatever caused it: the items in it go back into the bag, and
/// nothing which happens afterwards is undone when the player leaves.
/// </summary>
[TestFixture]
public class MapChangeDuringCraftingTest
{
    private const int StartMoney = 100_000;

    /// <summary>The ways to another map.</summary>
    public enum Way
    {
        /// <summary>The warp by the map list.</summary>
        MapList,

        /// <summary>A gate on the map.</summary>
        Gate,

        /// <summary>The command of a game master.</summary>
        GameMaster,

        /// <summary>The summon of the party by a Dark Lord.</summary>
        PartySummon,

        /// <summary>The move by an event or the server.</summary>
        Event,

        /// <summary>A living player who is moved like at a respawn, e.g. in the castle siege.</summary>
        MoveOfLivingPlayer,

        /// <summary>The death, with the respawn on another map.</summary>
        Death,
    }

    /// <summary>What is in the crafting dialog and in the bag.</summary>
    public enum Box
    {
        /// <summary>The dialog is empty.</summary>
        Empty,

        /// <summary>The dialog has an item, and the bag has space for it.</summary>
        WithItem,

        /// <summary>The dialog has an item, and the bag got full in the meantime.</summary>
        WithItemAndFullBag,
    }

    /// <summary>The map change ends the dialog, and everything afterwards is kept.</summary>
    /// <param name="way">The way to the other map.</param>
    /// <param name="box">What is in the dialog.</param>
    /// <param name="olderClient">Whether the client has its own message for the respawn.</param>
    [Test]
    public async Task MapChangeEndsTheCraftingDialogAsync([Values] Way way, [Values] Box box, [Values] bool olderClient)
    {
        var (player, otherMap) = await CreatePlayerAsync(olderClient).ConfigureAwait(false);
        var npc = CreateNpc();
        var inventory = player.Inventory!;
        var item = CreateItem();
        await new TalkNpcAction().TalkToNpcAsync(player, npc).ConfigureAwait(false);
        Assert.That(player.BackupInventory, Is.Not.Null, "test setup");
        if (box != Box.Empty)
        {
            Assert.That(await player.TemporaryStorage!.AddItemAsync(item).ConfigureAwait(false), Is.True, "test setup");
        }

        if (box == Box.WithItemAndFullBag)
        {
            await FillAsync(inventory).ConfigureAwait(false);
        }

        await ChangeMapAsync(player, otherMap, way).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(player.SelectedCharacter!.CurrentMap, Is.SameAs(otherMap), "test setup");
            Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld));
            Assert.That(player.OpenedNpc, Is.Null);
            Assert.That(player.BackupInventory, Is.Null);
            Assert.That(inventory.Items.Contains(item), Is.EqualTo(box == Box.WithItem));
            Assert.That(player.Account!.Vault?.Items.Contains(item) ?? false, Is.EqualTo(box == Box.WithItemAndFullBag));
            Assert.That(player.TemporaryStorage!.Items, Is.Empty);
        });

        // What the player does now stays when the player leaves.
        Assert.That(player.TryRemoveMoney(5_000), Is.True, "test setup");
        Item? loot = null;
        if (box != Box.WithItemAndFullBag)
        {
            loot = CreateItem();
            Assert.That(await inventory.AddItemAsync(loot).ConfigureAwait(false), Is.True, "test setup");
        }

        var saved = inventory.ItemStorage;
        var count = saved.Items.Count;
        await player.RemoveFromGameAsync().ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(saved.Money, Is.EqualTo(StartMoney - 5_000));
            Assert.That(saved.Items.Count(i => ReferenceEquals(i, item)), Is.EqualTo(box == Box.WithItem ? 1 : 0));
            Assert.That(player.Account?.Vault?.Items.Count(i => ReferenceEquals(i, item)) ?? 0, Is.EqualTo(box == Box.WithItemAndFullBag ? 1 : 0));
            Assert.That(saved.Items, Has.Count.EqualTo(count));
            Assert.That(loot is null || saved.Items.Contains(loot), Is.True);
        });
    }

    /// <summary>An item which found no space in the bag is in the vault after the next login.</summary>
    [Test]
    public async Task ItemWithoutSpaceIsInTheVaultAfterTheNextLoginAsync()
    {
        var (player, otherMap) = await CreatePlayerAsync(false).ConfigureAwait(false);
        var item = CreateItem();
        await new TalkNpcAction().TalkToNpcAsync(player, CreateNpc()).ConfigureAwait(false);
        await player.TemporaryStorage!.AddItemAsync(item).ConfigureAwait(false);
        await FillAsync(player.Inventory!).ConfigureAwait(false);
        await ChangeMapAsync(player, otherMap, Way.MapList).ConfigureAwait(false);
        var character = player.SelectedCharacter!;
        var account = player.Account!;
        await player.RemoveFromGameAsync().ConfigureAwait(false);

        var next = new TestPlayer(player.GameContext, false) { Account = account };
        await next.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
        await next.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
        await next.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false);
        await next.SetSelectedCharacterAsync(character).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(account.Vault?.Items, Does.Contain(item));
            Assert.That(character.Inventory!.Items, Does.Not.Contain(item));
        });
    }

    /// <summary>When an account vault cannot be created during login overflow handling, items fall back to recovery without throwing.</summary>
    [Test]
    public async Task OverflowWithoutWritableVaultFallsBackToRecoveryWithoutThrowingAsync()
    {
        var previousRealm = StorageOverflowHandler.CurrentRealm;
        StorageOverflowHandler.CurrentRealm = () => "s6";
        StorageOverflowNoticeStore.Clear();
        StorageOverflowRecoveryStore.ClearAll();
        try
        {
            var player = await PlayerTestHelper.CreatePlayerAsync(GameContextTestHelper.CreateGameContext()).ConfigureAwait(false);
            player.Account!.LoginName = "crafter_novault";
            await FillAsync(player.Inventory!).ConfigureAwait(false);
            var overflowItem = CreateItem();
            overflowItem.ItemSlot = InventoryConstants.EquippableSlotsCount;
            player.SelectedCharacter!.Inventory!.Items.Add(overflowItem);
            var reloaded = new InventoryStorage(player, player.GameContext);
            var backend = new InMemoryHnmoPlayerStateRowBackend();

            await StorageOverflowHandler.HandleCharacterStorageOverflowAsync(player, reloaded, player.ShopStorage!, backend).ConfigureAwait(false);

            var recovered = StorageOverflowRecoveryStore.LoadOverflowItems(backend, "crafter_novault", player.SelectedCharacter.Name, "Inventory");
            Assert.That(recovered.Select(r => r.Serial), Does.Contain(overflowItem.Serial));
        }
        finally
        {
            StorageOverflowHandler.CurrentRealm = previousRealm;
            StorageOverflowNoticeStore.Clear();
            StorageOverflowRecoveryStore.ClearAll();
        }
    }

    /// <summary>An event can't be entered while a crafting dialog is open, and the dialog stays as it is.</summary>
    /// <param name="box">What is in the dialog.</param>
    [Test]
    public async Task EventIsNotEnteredWithOpenCraftingDialogAsync([Values(Box.Empty, Box.WithItem)] Box box)
    {
        var (player, otherMap) = await CreatePlayerAsync(false).ConfigureAwait(false);
        player.GameContext.Configuration.MiniGameDefinitions.Add(new BasicModel.MiniGameDefinition
        {
            Type = MiniGameType.BloodCastle,
            GameLevel = 1,
            MaximumCharacterLevel = 400,
            MaximumSpecialCharacterLevel = 400,
            Entrance = new BasicModel.ExitGate { Map = otherMap, X1 = 10, X2 = 10, Y1 = 10, Y2 = 10 },
        });
        await new TalkNpcAction().TalkToNpcAsync(player, CreateNpc()).ConfigureAwait(false);
        var item = CreateItem();
        if (box == Box.WithItem)
        {
            await player.TemporaryStorage!.AddItemAsync(item).ConfigureAwait(false);
        }

        await new EnterMiniGameAction().TryEnterMiniGameAsync(player, MiniGameType.BloodCastle, 1, 0xFF).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(player.CurrentMiniGame, Is.Null);
            Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.NpcDialogOpened));
            Assert.That(player.BackupInventory, Is.Not.Null);
            Assert.That(player.TemporaryStorage!.Items.Contains(item), Is.EqualTo(box == Box.WithItem));
        });
    }

    /// <summary>After the map change, a crafting works as before, and its result is kept.</summary>
    /// <param name="way">The way to the other map.</param>
    [Test]
    public async Task CraftingWorksAfterTheMapChangeAsync([Values] Way way)
    {
        var (player, otherMap) = await CreatePlayerAsync(false).ConfigureAwait(false);
        var npc = CreateNpc();
        var ingredient = CreateItem(npc.Definition.ItemCraftings.Single().SimpleCraftingSettings!.RequiredItems.Single().PossibleItems.Single());
        await new TalkNpcAction().TalkToNpcAsync(player, npc).ConfigureAwait(false);
        await player.TemporaryStorage!.AddItemAsync(ingredient).ConfigureAwait(false);
        await ChangeMapAsync(player, otherMap, way).ConfigureAwait(false);
        Assert.That(player.Inventory!.Items, Does.Contain(ingredient), "test setup");

        await new TalkNpcAction().TalkToNpcAsync(player, npc).ConfigureAwait(false);
        Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.NpcDialogOpened));
        await player.Inventory!.RemoveItemAsync(ingredient).ConfigureAwait(false);
        await player.TemporaryStorage!.AddItemAsync(ingredient).ConfigureAwait(false);
        await new ItemCraftAction().MixItemsAsync(player, 1, 0).ConfigureAwait(false);
        Assert.That(player.TemporaryStorage.Items.Select(i => i.Definition!.Name.ValueInNeutralLanguage), Is.EqualTo(new[] { "Result" }));
        await new CloseNpcDialogAction().CloseNpcDialogAsync(player).ConfigureAwait(false);

        var saved = player.Inventory.ItemStorage;
        await player.RemoveFromGameAsync().ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(saved.Items.Select(i => i.Definition!.Name.ValueInNeutralLanguage), Is.EqualTo(new[] { "Result" }));
            Assert.That(saved.Money, Is.EqualTo(StartMoney - 1_000));
        });
    }

    private static async Task ChangeMapAsync(Player player, GameMapDefinition otherMap, Way way)
    {
        var gate = new BasicModel.ExitGate { Map = otherMap, X1 = 120, X2 = 120, Y1 = 120, Y2 = 120 };
        switch (way)
        {
            case Way.MapList:
                await new WarpAction().WarpToAsync(player, new BasicModel.WarpInfo { Index = 1, Gate = gate }).ConfigureAwait(false);
                break;
            case Way.Gate:
                var enterGate = new BasicModel.EnterGate { X1 = player.Position.X, X2 = player.Position.X, Y1 = player.Position.Y, Y2 = player.Position.Y, TargetGate = gate };
                player.CurrentMap!.Definition.EnterGates.Add(enterGate);
                await new WarpGateAction().EnterGateAsync(player, enterGate).ConfigureAwait(false);
                break;
            case Way.GameMaster:
                var gameMaster = await CreateOnOtherMapAsync(player, otherMap).ConfigureAwait(false);
                gameMaster.SelectedCharacter!.CharacterStatus = CharacterStatus.GameMaster;
                await new TrackChatCommandPlugIn().HandleCommandAsync(gameMaster, $"/track {player.Name}").ConfigureAwait(false);
                break;
            case Way.PartySummon:
                await new SummonPartySkillPlugin().SummonTargetsAsync(await CreateOnOtherMapAsync(player, otherMap).ConfigureAwait(false), [player]).ConfigureAwait(false);
                break;
            case Way.Event:
                await player.WarpToAsync(gate).ConfigureAwait(false);
                break;
            case Way.MoveOfLivingPlayer:
                await player.RespawnAtAsync(gate).ConfigureAwait(false);
                break;
            default:
                player.RespawnDelay = TimeSpan.Zero;
                await player.KillInstantlyAsync().ConfigureAwait(false);
                Assert.That(() => player.SelectedCharacter!.CurrentMap == otherMap && player.PlayerState.CurrentState != PlayerState.Dead, Is.True.After(10_000, 20), "test setup");
                break;
        }

        if (player.PlayerState.CurrentState == PlayerState.ChangingMap)
        {
            await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        }

        Assert.That(() => player.IsAlive && player.CurrentMap is not null, Is.True.After(10_000, 20), "test setup");
    }

    private static async Task<Player> CreateOnOtherMapAsync(Player player, GameMapDefinition otherMap)
    {
        var other = new TestPlayer(player.GameContext, false);
        var character = PlayerTestHelper.CreateCharacter(player.GameContext);
        character.Name = "Other";
        await PlayerTestHelper.EnterWorldAsync(other, character).ConfigureAwait(false);
        await other.WarpToAsync(new BasicModel.ExitGate { Map = otherMap, X1 = 50, X2 = 50, Y1 = 50, Y2 = 50 }).ConfigureAwait(false);
        await other.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        return other;
    }

    private static async Task<(Player Player, GameMapDefinition OtherMap)> CreatePlayerAsync(bool olderClient)
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var firstMap = gameContext.Configuration.Maps.Single();
        var otherMap = new BasicModel.GameMapDefinition { Id = Guid.NewGuid(), Number = 1, TerrainData = new byte[ushort.MaxValue + 3] };
        gameContext.Configuration.Maps.Add(otherMap);
        firstMap.IsActive = otherMap.IsActive = true;
        firstMap.SafezoneMap = otherMap;
        otherMap.ExitGates.Add(new BasicModel.ExitGate { Map = otherMap, IsSpawnGate = true, X1 = 120, X2 = 120, Y1 = 120, Y2 = 120 });

        var player = new TestPlayer(gameContext, olderClient);
        var character = PlayerTestHelper.CreateCharacter(gameContext);
        character.Name = "Crafter";
        await PlayerTestHelper.EnterWorldAsync(player, character).ConfigureAwait(false);
        player.Account!.LoginName = "crafter";
        var vaultMock = new Mock<ItemStorage>();
        vaultMock.SetupAllProperties();
        vaultMock.Setup(v => v.Items).Returns(new List<Item>());
        Mock.Get(player.Account).SetupProperty(a => a.Vault, vaultMock.Object);
        player.Money = StartMoney;
        ((GameContext)gameContext).PlayersByCharacterName[character.Name] = player;
        return (player, otherMap);
    }

    private static async Task FillAsync(IStorage inventory)
    {
        while (await inventory.AddItemAsync(CreateItem()).ConfigureAwait(false))
        {
            // until the bag is full
        }
    }

    private static Item CreateItem(ItemDefinition? definition = null) => new BasicModel.Item
    {
        Id = Guid.NewGuid(),
        Definition = definition ?? CreateDefinition(1, "Item"),
        Durability = 1,
        Serial = Guid.NewGuid(),
    };

    private static ItemDefinition CreateDefinition(short number, string name)
        => new BasicModel.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = number, Name = name, Width = 1, Height = 1, Durability = 1, IsActive = true, IsStorable = true };

    private static NonPlayerCharacter CreateNpc()
    {
        var ingredient = new BasicModel.ItemCraftingRequiredItem { MinimumAmount = 1, MaximumAmount = 1, SuccessResult = MixResult.Disappear, FailResult = MixResult.Disappear };
        ingredient.PossibleItems.Add(CreateDefinition(2, "Ingredient"));
        var settings = new BasicModel.SimpleCraftingSettings { SuccessPercent = 100, Money = 1_000, MaximumSuccessPercent = 100 };
        settings.RequiredItems.Add(ingredient);
        settings.ResultItems.Add(new BasicModel.ItemCraftingResultItem { ItemDefinition = CreateDefinition(3, "Result"), Durability = 1 });
        var definition = new BasicModel.MonsterDefinition { NpcWindow = NpcWindow.ChaosMachine };
        definition.ItemCraftings.Add(new BasicModel.ItemCrafting { Number = 1, Name = "Test", SimpleCraftingSettings = settings });
        return new NonPlayerCharacter(null!, definition, null!);
    }

    private sealed class TestPlayer(IGameContext gameContext, bool olderClient) : Player(gameContext)
    {
        protected override ICustomPlugInContainer<IViewPlugIn> CreateViewPlugInContainer() => new ViewContainer(olderClient);

        private sealed class ViewContainer(bool olderClient) : ICustomPlugInContainer<IViewPlugIn>
        {
            private readonly MockViewPlugInContainer _mocks = new();

            public T? GetPlugIn<T>()
                where T : class, IViewPlugIn
                => !olderClient && typeof(T) == typeof(IRespawnAfterDeathPlugIn) ? null : this._mocks.GetPlugIn<T>();
        }
    }
}
