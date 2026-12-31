// <copyright file="PlayerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Players;

using System.Reflection;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.Pathfinding;
using HNMO.Persistence;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests how a player comes into the world, changes the map and leaves again.</summary>
[TestFixture]
internal class PlayerTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    private PlayerWorld _world = null!;

    /// <summary>Makes a new world.</summary>
    [SetUp]
    public void SetUp() => this._world = new();

    /// <summary>The character comes to its place, and the client gets its data.</summary>
    [Test]
    public async Task EntersTheWorldAsync()
    {
        var (player, views) = await this._world.LogInAsync().ConfigureAwait(false);
        var character = this._world.Character(20, 30);
        Assert.That(await player.EnterWorldAsync(character).ConfigureAwait(false), Is.True);
        Assert.That((player.PlayerState.CurrentState, player.SelectedCharacter, player.CurrentMap, player.Position),
            Is.EqualTo((PlayerState.EnteredWorld, (Character)character, this._world.FirstMap, new Point(20, 30))));
        Assert.That(this._world.FirstMap.GetObject(player.Id), Is.SameAs(player));
        Assert.That(player.Attributes![Stats.CurrentHealth], Is.EqualTo(50));
        Assert.That(new object?[] { player.Inventory, player.ShopStorage, player.TemporaryStorage }, Has.All.Not.Null);
        Assert.That(views.TakeLog(), Is.EqualTo(new[] { "stats", "items", "skills", "me here" }));
    }

    /// <summary>It's only possible from the selection of the characters, and only once.</summary>
    [Test]
    public async Task EntersOnlyFromTheSelectionAsync()
    {
        var (player, _) = await this._world.EnterAsync().ConfigureAwait(false);
        var character = player.SelectedCharacter;
        Assert.That(await player.EnterWorldAsync(this._world.Character()).ConfigureAwait(false), Is.False);
        Assert.That(player.SelectedCharacter, Is.SameAs(character));
    }

    /// <summary>Two requests at the same time don't bring two characters into the world.</summary>
    [Test]
    public async Task EntersOnceAsync()
    {
        var (player, _) = await this._world.LogInAsync().ConfigureAwait(false);
        var goOn = new TaskCompletionSource();
        this._world.BeforeMap = () => new(goOn.Task);
        var first = player.EnterWorldAsync(this._world.Character()).AsTask();
        var second = player.EnterWorldAsync(this._world.Character()).AsTask();
        goOn.SetResult();
        Assert.That(await Task.WhenAll(first, second).WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false), Is.EquivalentTo(new[] { true, false }));
    }

    /// <summary>Without its map, the character stays out, and another one can be selected.</summary>
    [Test]
    public async Task UnknownMapAsync()
    {
        var (player, _) = await this._world.LogInAsync().ConfigureAwait(false);
        var character = this._world.Character();
        character.CurrentMap = new Model.GameMapDefinition { Id = Guid.NewGuid(), Number = 99 };
        Assert.That(await player.EnterWorldAsync(character).ConfigureAwait(false), Is.False);
        Assert.That((player.PlayerState.CurrentState, player.SelectedCharacter, player.Attributes), Is.EqualTo((PlayerState.CharacterSelection, (Character?)null, (ItemAwareAttributeSystem?)null)));
        Assert.That(await player.EnterWorldAsync(this._world.Character()).ConfigureAwait(false), Is.True);
    }

    /// <summary>If no server has the map, the character comes to the safe zone of its home. The same map isn't tried again.</summary>
    /// <param name="isSame">Whether the missing map is the home.</param>
    [TestCase(false)]
    [TestCase(true)]
    public async Task HomeAsync(bool isSame)
    {
        var (player, _) = await this._world.LogInAsync().ConfigureAwait(false);
        var character = this._world.Character();
        character.CurrentMap = new Model.GameMapDefinition { Id = Guid.NewGuid(), Number = 99 };
        var home = (Model.GameMapDefinition)this._world.SecondMap.Definition;
        this._world.Class.HomeMap = isSame ? character.CurrentMap : home;
        home.ExitGates.Add(new Model.ExitGate { Id = Guid.NewGuid(), Map = home, X1 = 20, Y1 = 21, X2 = 20, Y2 = 21, IsSpawnGate = true });
        Assert.That(await player.EnterWorldAsync(character).ConfigureAwait(false), Is.EqualTo(!isSame));
        Assert.That(player.CurrentMap, Is.EqualTo(isSame ? null : this._world.SecondMap));
        if (!isSame)
        {
            await player.DisconnectAsync().ConfigureAwait(false);
            Assert.That((character.CurrentMap, character.PositionX, character.PositionY), Is.EqualTo(((GameMapDefinition)home, (byte)20, (byte)21)));
        }
    }

    /// <summary>Players see each other come and go.</summary>
    [Test]
    public async Task SeeEachOtherAsync()
    {
        var (first, firstViews) = await this._world.EnterAsync().ConfigureAwait(false);
        var (second, secondViews) = await this._world.LogInAsync().ConfigureAwait(false);
        await second.EnterWorldAsync(this._world.Character(101)).ConfigureAwait(false);
        Assert.That(firstViews.TakeLog(), Is.EqualTo(new[] { "other here" }));
        Assert.That(secondViews.TakeLog(), Does.Contain("me,other here"));
        await second.DisconnectAsync().ConfigureAwait(false);
        Assert.That(firstViews.TakeLog(), Is.EqualTo(new[] { "1 gone" }));
        Assert.That(first.Observers, Is.EqualTo(new[] { first }));
    }

    /// <summary>A warp takes the player from the map. The new map comes when the client is ready.</summary>
    [Test]
    public async Task WarpsAsync()
    {
        var (player, views) = await this._world.EnterAsync().ConfigureAwait(false);
        Assert.That(await player.WarpToAsync(PlayerWorld.Gate(this._world.SecondMap, 20, 21, 22, 23)).ConfigureAwait(false), Is.True);
        Assert.That((player.CurrentMap, player.Id, player.PlayerState.CurrentState), Is.EqualTo(((GameMap?)null, (ushort)0, PlayerState.ChangingMap)));
        Assert.That(player.Position, Has.Property("X").InRange((byte)20, (byte)22).And.Property("Y").InRange((byte)21, (byte)23));
        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        Assert.That((player.CurrentMap, player.PlayerState.CurrentState), Is.EqualTo((this._world.SecondMap, PlayerState.EnteredWorld)));
        Assert.That(views.TakeLog(), Is.EqualTo(new[] { "map", "me here" }));
        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        Assert.That((views.TakeLog().Length, this._world.Logger.Errors.Count), Is.EqualTo((0, 0)));
    }

    /// <summary>Who walks while the map changes gets the position of the server afterwards, once.</summary>
    [Test]
    public async Task WalksBetweenTheMapsAsync()
    {
        var (player, views) = await this._world.EnterAsync().ConfigureAwait(false);
        await player.WarpToAsync(PlayerWorld.Gate(this._world.SecondMap, 20, 20, 20, 20)).ConfigureAwait(false);
        await player.WalkToAsync(new(22, 20), new WalkingStep[] { new(new(21, 20), new(22, 20), DataModel.Configuration.Direction.SouthEast) }).ConfigureAwait(false);
        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        Assert.That(views.TakeLog(), Is.EqualTo(new[] { "map", "me here", "me Instant 20/20" }));
        await player.WarpToAsync(PlayerWorld.Gate(this._world.FirstMap, 20, 20, 20, 20)).ConfigureAwait(false);
        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        Assert.That(views.TakeLog(), Is.EqualTo(new[] { "map", "me here" }));
    }

    /// <summary>What the client did before it had a character doesn't matter afterwards.</summary>
    [Test]
    public async Task WalksBeforeTheWorldAsync()
    {
        var (player, views) = await this._world.LogInAsync().ConfigureAwait(false);
        await player.WalkToAsync(new(22, 20), default).ConfigureAwait(false);
        Assert.That(await player.EnterWorldAsync(this._world.Character()).ConfigureAwait(false), Is.True);
        Assert.That(views.TakeLog(), Has.None.Contains("Instant"));
    }

    /// <summary>Whoever leaves while entering the world doesn't come to the map.</summary>
    [Test]
    public async Task LeavesWhileEnteringAsync()
    {
        var (player, views) = await this._world.LogInAsync().ConfigureAwait(false);
        views.OnStats = player.DisconnectAsync;
        Assert.That(await player.EnterWorldAsync(this._world.Character()).ConfigureAwait(false), Is.False);
        Assert.That((player.CurrentMap, player.Id), Is.EqualTo(((GameMap?)null, (ushort)0)));
    }

    /// <summary>Whoever is sent to another map while entering the world doesn't appear on the first one.</summary>
    [Test]
    public async Task SentElsewhereWhileEnteringAsync()
    {
        var (player, views) = await this._world.LogInAsync().ConfigureAwait(false);
        views.OnStats = async () => await player.WarpToAsync(PlayerWorld.Gate(this._world.SecondMap, 20, 20, 20, 20)).ConfigureAwait(false);
        Assert.That(await player.EnterWorldAsync(this._world.Character()).ConfigureAwait(false), Is.True);
        Assert.That(player.CurrentMap, Is.Null);
        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        Assert.That((player.CurrentMap, player.Position), Is.EqualTo((this._world.SecondMap, new Point(20, 20))));
    }

    /// <summary>Whoever goes back to the selection between two maps doesn't arrive any more.</summary>
    [Test]
    public async Task LeavesBetweenTheMapsAsync()
    {
        var (player, _) = await this._world.EnterAsync().ConfigureAwait(false);
        await player.WarpToAsync(PlayerWorld.Gate(this._world.SecondMap, 20, 20, 20, 20)).ConfigureAwait(false);
        await player.RemoveFromGameAsync().ConfigureAwait(false);
        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        Assert.That((player.CurrentMap, player.Id), Is.EqualTo(((GameMap?)null, (ushort)0)));
    }

    /// <summary>A gate turns the player, unless it has no direction.</summary>
    [Test]
    public async Task GateTurnsAsync()
    {
        var (player, _) = await this._world.EnterAsync().ConfigureAwait(false);
        var gate = PlayerWorld.Gate(this._world.SecondMap, 20, 20, 20, 20);
        gate.Direction = DataModel.Configuration.Direction.North;
        await player.WarpToAsync(gate).ConfigureAwait(false);
        gate.Direction = DataModel.Configuration.Direction.Undefined;
        await player.WarpToAsync(gate).ConfigureAwait(false);
        Assert.That(player.Rotation, Is.EqualTo(DataModel.Configuration.Direction.North));
    }

    /// <summary>A gate without a free tile leads nowhere.</summary>
    [Test]
    public async Task BlockedGateAsync()
    {
        var (player, views) = await this._world.EnterAsync().ConfigureAwait(false);
        Assert.That(await player.WarpToAsync(PlayerWorld.Gate(this._world.SecondMap, 50, 0, 50, 9)).ConfigureAwait(false), Is.False);
        Assert.That((player.CurrentMap, player.PlayerState.CurrentState), Is.EqualTo((this._world.FirstMap, PlayerState.EnteredWorld)));
        Assert.That(views.TakeLog(), Is.Empty);
    }

    /// <summary>Whoever leaves while the new map is loaded doesn't stay there.</summary>
    [Test]
    public async Task LeavesWhileTheMapLoadsAsync()
    {
        var (player, _) = await this._world.EnterAsync().ConfigureAwait(false);
        var goOn = new TaskCompletionSource();
        this._world.BeforeMap = () => new(goOn.Task);
        var warp = player.WarpToAsync(PlayerWorld.Gate(this._world.SecondMap, 20, 20, 20, 20)).AsTask();
        await player.DisconnectAsync().ConfigureAwait(false);
        goOn.SetResult();
        Assert.That(await warp.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false), Is.False);
        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        Assert.That((player.CurrentMap, player.Id, player.PlayerState.CurrentState), Is.EqualTo(((GameMap?)null, (ushort)0, PlayerState.Finished)));
    }

    /// <summary>The place is saved, also between two maps, together with the changes.</summary>
    [Test]
    public async Task SavesThePlaceAsync()
    {
        var (player, _) = await this._world.EnterAsync().ConfigureAwait(false);
        var character = player.SelectedCharacter!;
        await player.MoveAsync(new(70, 71)).ConfigureAwait(false);
        Assert.That(await player.SaveProgressAsync().ConfigureAwait(false), Is.True);
        Assert.That((character.CurrentMap, character.PositionX, character.PositionY), Is.EqualTo((this._world.FirstMap.Definition, (byte)70, (byte)71)));
        await player.WarpToAsync(PlayerWorld.Gate(this._world.SecondMap, 5, 6, 5, 6)).ConfigureAwait(false);
        await player.DisconnectAsync().ConfigureAwait(false);
        Assert.That((character.CurrentMap, character.PositionX, character.PositionY), Is.EqualTo((this._world.SecondMap.Definition, (byte)5, (byte)6)));
    }

    /// <summary>After going back to the selection, the player can enter the world again.</summary>
    [Test]
    public async Task ComesBackAsync()
    {
        var (player, _) = await this._world.EnterAsync().ConfigureAwait(false);
        await player.RemoveFromGameAsync().ConfigureAwait(false);
        Assert.That((player.CurrentMap, player.SelectedCharacter, player.Attributes, player.Inventory), Is.EqualTo(((GameMap?)null, (Character?)null, (ItemAwareAttributeSystem?)null, (IInventoryStorage?)null)));
        Assert.That(await player.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false), Is.True);
        Assert.That(await player.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false), Is.True);
        Assert.That(await player.EnterWorldAsync(this._world.Character()).ConfigureAwait(false), Is.True);
    }

    /// <summary>The connection is closed once, however often it's asked for.</summary>
    [Test]
    public async Task DisconnectsOnceAsync()
    {
        var (player, _) = await this._world.EnterAsync().ConfigureAwait(false);
        var count = 0;
        player.PlayerDisconnected += _ =>
        {
            Interlocked.Increment(ref count);
            return default;
        };
        await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => Task.Run(() => player.DisconnectAsync().AsTask()))).ConfigureAwait(false);
        Assert.That((count, player.PlayerState.CurrentState), Is.EqualTo((1, PlayerState.Finished)));
        await player.DisposeAsync().ConfigureAwait(false);
        Assert.That(count, Is.EqualTo(1));
    }

    /// <summary>When it's unknown what the database has kept, nothing is saved and no packet is handled any more.</summary>
    [Test]
    public async Task DisconnectsWithoutSaveAsync()
    {
        var (player, views) = await this._world.EnterAsync().ConfigureAwait(false);
        var character = player.SelectedCharacter!;
        await player.MoveAsync(new(70, 71)).ConfigureAwait(false);
        views.TakeLog();
        await player.DisconnectWithoutSaveAsync().ConfigureAwait(false);
        Assert.That((character.PositionX, player.SavesDisabled, player.IsDroppingPackets), Is.EqualTo(((byte)100, true, true)));
        Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.Finished));
        Assert.That(views.TakeLog().Single(), Does.StartWith("BlueNormal: "));
        await player.HandlePacketExclusiveAsync(() => throw new InvalidOperationException()).ConfigureAwait(false);
    }

    /// <summary>A packet which already waited isn't handled either after the saves were blocked.</summary>
    [Test]
    public async Task DropsWaitingPacketsAsync()
    {
        var (player, _) = await this._world.EnterAsync().ConfigureAwait(false);
        var goOn = new TaskCompletionSource();
        var hasRun = false;
        var first = player.HandlePacketExclusiveAsync(() => new(goOn.Task));
        var second = player.HandlePacketExclusiveAsync(() =>
        {
            hasRun = true;
            return default;
        });
        var leaving = player.DisconnectWithoutSaveAsync();
        goOn.SetResult();
        await first.ConfigureAwait(false);
        await second.ConfigureAwait(false);
        await leaving.AsTask().WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        Assert.That(hasRun, Is.False);
    }

    /// <summary>
    /// Money has a limit in both directions. A negative amount turns the direction round (gamelogic-actions BUG-ACTIONS-05 and 14).
    /// The client is told about each change.
    /// </summary>
    [Test]
    public async Task MoneyAsync()
    {
        var (player, views) = await this._world.EnterAsync().ConfigureAwait(false);
        Assert.That((player.TryAddMoney(1000), player.TryAddMoney(1), player.TryRemoveMoney(1001), player.Money), Is.EqualTo((true, false, false, 1000)));
        Assert.That((player.TryAddMoney(-1001), player.TryAddMoney(-10), player.Money), Is.EqualTo((false, true, 990)));
        Assert.That((player.TryRemoveMoney(int.MinValue), player.TryRemoveMoney(-10), player.Money), Is.EqualTo((false, true, 1000)));
        Assert.That(player.TryRemoveMoney(400), Is.True);
        Assert.That(player.SelectedCharacter!.Inventory!.Money, Is.EqualTo(600));
        Assert.That(() => views.TakeLog().LastOrDefault(), Is.EqualTo("money 600").After(2000, 10));
    }

    /// <summary>The limit holds when several sources give money at the same time.</summary>
    [Test]
    public async Task MoneyAtTheSameTimeAsync()
    {
        var (player, _) = await this._world.EnterAsync().ConfigureAwait(false);
        var added = await Task.WhenAll(Enumerable.Range(0, 200).Select(_ => Task.Run(() => player.TryAddMoney(30)))).ConfigureAwait(false);
        Assert.That((added.Count(x => x), player.Money), Is.EqualTo((33, 990)));
    }

    /// <summary>No change gets lost between others.</summary>
    [Test]
    public async Task ManyChangesOfMoneyAsync()
    {
        this._world.Configuration.MaximumInventoryMoney = 0;
        var (player, _) = await this._world.EnterAsync().ConfigureAwait(false);
        await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(() =>
        {
            for (var i = 0; i < 20_000; i++)
            {
                player.TryAddMoney(3);
                player.TryRemoveMoney(1);
            }
        }))).ConfigureAwait(false);
        Assert.That(player.Money, Is.EqualTo(160_000));
    }

    /// <summary>Who has more than the maximum can still pay.</summary>
    [Test]
    public async Task PaysAboveTheMaximumAsync()
    {
        var character = this._world.Character();
        character.Inventory!.Money = 5000;
        var (player, _) = await this._world.EnterAsync(character).ConfigureAwait(false);
        Assert.That((player.TryAddMoney(-1), player.TryRemoveMoney(1), player.TryAddMoney(1), player.Money), Is.EqualTo((true, true, false, 4998)));
    }

    /// <summary>Without a character, there is no money.</summary>
    [Test]
    public async Task NoMoneyWithoutCharacterAsync()
    {
        var (player, _) = await this._world.LogInAsync().ConfigureAwait(false);
        Assert.That((player.Money, player.TryAddMoney(1), player.TryRemoveMoney(1)), Is.EqualTo((0, false, false)));
    }

    /// <summary>A character without a bag gets one.</summary>
    [Test]
    public async Task MissingInventoryAsync()
    {
        var character = this._world.Character();
        character.Inventory = null;
        var (player, _) = await this._world.EnterAsync(character).ConfigureAwait(false);
        Assert.That(player.Inventory!.ItemStorage, Is.SameAs(((Character)character).Inventory).And.Not.Null);
    }

    /// <summary>Worn items count for the attributes, and the shop shares the storage of the bag.</summary>
    [Test]
    public async Task WornItemsAsync()
    {
        var character = this._world.Character();
        character.Inventory!.Items.Add(NewItem(204));
        var definition = ModelBuilder.Definition(2);
        definition.BasePowerUpAttributes.Add(ModelBuilder.BaseValue(ModelBuilder.Stored(Stats.MovementSpeedUnderwater), 5));
        var worn = NewItem(2);
        worn.Definition = definition;
        worn.Durability = 10;
        character.Inventory.Items.Add(worn);
        var (player, _) = await this._world.EnterAsync(character).ConfigureAwait(false);
        Assert.That((player.ShopStorage!.Items.Count, player.Inventory!.Items.Count), Is.EqualTo((1, 1)));
        Assert.That(player.Attributes![Stats.MovementSpeedUnderwater], Is.EqualTo(5));
    }

    /// <summary>The vault has 120 slots, or 240 if it's extended. It's gone when the player leaves the world.</summary>
    /// <param name="isExtended">Whether the vault is extended.</param>
    /// <param name="slots">The number of slots.</param>
    [TestCase(false, 120)]
    [TestCase(true, 240)]
    public async Task VaultAsync(bool isExtended, int slots)
    {
        var (player, _) = await this._world.EnterAsync().ConfigureAwait(false);
        player.Account!.IsVaultExtended = isExtended;
        Assert.That(player.Vault, Is.Null);
        var vault = player.OpenVault();
        Assert.That((player.Vault, vault!.FreeSlots.Count), Is.EqualTo((vault, slots)));
        Assert.That(vault.ItemStorage, Is.SameAs(player.Account.Vault).And.Not.Null);
        player.CloseVault();
        Assert.That(player.Vault, Is.Null);
        player.OpenVault();
        await player.RemoveFromGameAsync().ConfigureAwait(false);
        Assert.That((player.Vault, player.OpenVault()), Is.EqualTo(((IStorage?)null, (IStorage?)null)));
    }

    /// <summary>Who leaves during a trade or a craft gets back what was in the bag before, before it's saved. Paid money stays paid.</summary>
    [Test]
    public async Task RestoresTheBackupAsync()
    {
        var character = this._world.Character();
        character.Inventory!.Items.Add(NewItem(20));
        var (player, _) = await this._world.EnterAsync(character).ConfigureAwait(false);
        player.TryAddMoney(500);
        player.BackupInventory = new(player.Inventory!);
        var item = player.Inventory!.Items.Single();
        await player.Inventory.RemoveItemAsync(item).ConfigureAwait(false);
        await player.TemporaryStorage!.AddItemAsync(3, item).ConfigureAwait(false);
        player.TryRemoveMoney(200);
        await player.RemoveFromGameAsync().ConfigureAwait(false);
        Assert.That((character.Inventory.Items.Single(), item.ItemSlot, character.Inventory.Money, player.BackupInventory), Is.EqualTo((item, (byte)20, 300, (BackupItemStorage?)null)));
    }

    /// <summary>Put-aside items without a backup go back to the bag. If it's full, they stay stored anyway.</summary>
    /// <param name="isFull">Whether the bag is full.</param>
    [TestCase(false)]
    [TestCase(true)]
    public async Task KeepsPutAsideItemsAsync(bool isFull)
    {
        var character = this._world.Character();
        for (byte slot = 12; isFull && slot < 76; slot++)
        {
            character.Inventory!.Items.Add(NewItem(slot));
        }

        var (player, _) = await this._world.EnterAsync(character).ConfigureAwait(false);
        var item = NewItem(0);
        await player.TemporaryStorage!.AddItemAsync(3, item).ConfigureAwait(false);
        await player.RemoveFromGameAsync().ConfigureAwait(false);
        Assert.That(character.Inventory!.Items.Count(x => x == item), Is.EqualTo(1));
        Assert.That(this._world.Logger.Errors, Has.Count.EqualTo(isFull ? 1 : 0));
    }

    /// <summary>Whoever loses the connection while a packet brings the character to the world doesn't stay there.</summary>
    [Test]
    public async Task LosesTheConnectionWhileEnteringAsync()
    {
        var (player, views) = await this._world.LogInAsync().ConfigureAwait(false);
        var goOn = new TaskCompletionSource();
        views.OnStats = () => new(goOn.Task);
        var entering = player.HandlePacketExclusiveAsync(async () => await player.EnterWorldAsync(this._world.Character()).ConfigureAwait(false)).AsTask();
        var leaving = player.DisconnectAsync().AsTask();
        goOn.SetResult();
        await Task.WhenAll(entering, leaving).WaitAsync(Patience).ConfigureAwait(false);
        ExpectGone(player);
    }

    /// <summary>Whoever is leaving can't go to another map any more, and not arrive there.</summary>
    /// <param name="warpsBefore">Whether the warp has begun before.</param>
    [Test]
    public async Task WarpsWhileLeavingAsync([Values] bool warpsBefore)
    {
        var (player, _) = await this._world.EnterAsync().ConfigureAwait(false);
        var gate = PlayerWorld.Gate(this._world.SecondMap, 20, 20, 20, 20);
        if (warpsBefore)
        {
            await player.WarpToAsync(gate).ConfigureAwait(false);
        }

        var goOn = new TaskCompletionSource();
        var turn = player.RunPersistenceExclusiveAsync(() => new ValueTask(goOn.Task)).AsTask();
        var leaving = player.RemoveFromGameAsync().AsTask();
        Assert.That(await player.WarpToAsync(gate).ConfigureAwait(false), Is.False);
        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        goOn.SetResult();
        await Task.WhenAll(turn, leaving).WaitAsync(Patience).ConfigureAwait(false);
        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        ExpectGone(player);
    }

    /// <summary>A packet which waits for its turn while the player leaves can't put an item aside or give money after the last save.</summary>
    [Test]
    public async Task PacketWhileLeavingAsync()
    {
        var character = this._world.Character();
        var item = NewItem(20);
        character.Inventory!.Items.Add(item);
        var (player, _) = await this._world.EnterAsync(character).ConfigureAwait(false);
        var goOn = new TaskCompletionSource();
        var turn = player.RunPersistenceExclusiveAsync(() => new ValueTask(goOn.Task)).AsTask();
        var leaving = player.RemoveFromGameAsync().AsTask();
        var hasMoney = true;
        var packet = player.HandlePacketExclusiveAsync(async () =>
        {
            hasMoney = player.TryAddMoney(5);
            if (player.Inventory is { } inventory && await inventory.RemoveItemAsync(item).ConfigureAwait(false))
            {
                await player.TemporaryStorage!.AddItemAsync(0, item).ConfigureAwait(false);
            }
        }).AsTask();
        goOn.SetResult();
        await Task.WhenAll(turn, leaving, packet).WaitAsync(Patience).ConfigureAwait(false);
        Assert.That((character.Inventory.Items.Single(), item.ItemSlot, hasMoney, character.Inventory.Money), Is.EqualTo((item, (byte)20, false, 0)));
    }

    /// <summary>All money which was really given before the character left is saved.</summary>
    [Test]
    public async Task MoneyWhileLeavingAsync()
    {
        for (var i = 0; i < 50; i++)
        {
            var character = this._world.Character();
            var (player, _) = await this._world.EnterAsync(character).ConfigureAwait(false);
            var saved = -1;
            player.PlayerDisconnected += _ =>
            {
                saved = character.Inventory!.Money;
                return default;
            };
            var giving = Task.Run(() => Enumerable.Range(0, 500).Count(_ => player.TryAddMoney(1)));
            await player.DisconnectAsync().ConfigureAwait(false);
            Assert.That(await giving.ConfigureAwait(false), Is.EqualTo(saved));
        }
    }

    /// <summary>A plug-in which fails when the state changes doesn't keep the player in the world.</summary>
    [Test]
    public async Task FailingStateWhileLeavingAsync()
    {
        var (player, _) = await this._world.EnterAsync().ConfigureAwait(false);
        var closed = 0;
        player.PlayerState.StateChanging += (_, _) => throw new InvalidOperationException();
        player.PlayerDisconnected += _ =>
        {
            closed++;
            throw new InvalidOperationException();
        };
        await player.DisconnectAsync().ConfigureAwait(false);
        await player.DisconnectAsync().ConfigureAwait(false);
        ExpectGone(player);
        Assert.That((closed, this._world.Logger.Errors.Count), Is.EqualTo((1, 2)));
    }

    /// <summary>A plug-in which refuses the world, or fails, doesn't keep the character selected.</summary>
    /// <param name="fails">Whether it fails.</param>
    [Test]
    public async Task RefusedStateWhileEnteringAsync([Values] bool fails)
    {
        var (player, _) = await this._world.LogInAsync().ConfigureAwait(false);
        var isRefused = true;
        player.PlayerState.StateChanging += (_, e) =>
        {
            e.Cancel = isRefused;
            if (fails && isRefused)
            {
                throw new InvalidOperationException();
            }
        };
        Assert.That(await player.EnterWorldAsync(this._world.Character()).ConfigureAwait(false), Is.False);
        Assert.That(player.SelectedCharacter, Is.Null);
        isRefused = false;
        Assert.That(await player.EnterWorldAsync(this._world.Character()).ConfigureAwait(false), Is.True);
    }

    /// <summary>A plug-in of a map which fails doesn't stop the way to another map.</summary>
    [Test]
    public async Task FailingMapPlugInsAsync()
    {
        var (player, views) = await this._world.EnterAsync().ConfigureAwait(false);
        this._world.FirstMap.ObjectRemoved += _ => throw new InvalidOperationException();
        this._world.SecondMap.ObjectAdded += _ => throw new InvalidOperationException();
        Assert.That(await player.WarpToAsync(PlayerWorld.Gate(this._world.SecondMap, 20, 20, 20, 20)).ConfigureAwait(false), Is.True);
        Assert.That(views.TakeLog(), Does.Contain("map"));
        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        Assert.That((player.CurrentMap, player.PlayerState.CurrentState), Is.EqualTo((this._world.SecondMap, PlayerState.EnteredWorld)));
    }

    /// <summary>A plug-in can send a player away as soon as it arrives.</summary>
    [Test]
    public async Task SentAwayOnArrivalAsync()
    {
        var (player, _) = await this._world.EnterAsync().ConfigureAwait(false);
        await player.WarpToAsync(PlayerWorld.Gate(this._world.SecondMap, 20, 20, 20, 20)).ConfigureAwait(false);
        this._world.SecondMap.ObjectAdded += async _ => await player.WarpToAsync(PlayerWorld.Gate(this._world.FirstMap, 30, 30, 30, 30)).ConfigureAwait(false);
        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        Assert.That((player.CurrentMap, player.PlayerState.CurrentState), Is.EqualTo(((GameMap?)null, PlayerState.ChangingMap)));
        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        Assert.That((player.CurrentMap, player.PlayerState.CurrentState), Is.EqualTo((this._world.FirstMap, PlayerState.EnteredWorld)));
    }

    /// <summary>A plug-in which moves one player while another one leaves the map doesn't block both.</summary>
    [Test]
    public async Task PlugInMovesTheOtherAsync()
    {
        var (first, _) = await this._world.EnterAsync().ConfigureAwait(false);
        var (second, _) = await this._world.EnterAsync().ConfigureAwait(false);
        using var both = new Barrier(2);
        this._world.FirstMap.ObjectRemoved += e =>
        {
            both.SignalAndWait(Patience);
            return (e.Item == first ? second : first).MoveAsync(new(30, 30));
        };
        var gate = PlayerWorld.Gate(this._world.SecondMap, 20, 20, 20, 20);
        var warps = new[] { first, second }.Select(x => Task.Run(() => x.WarpToAsync(gate).AsTask()));
        Assert.That(await Task.WhenAll(warps).WaitAsync(Patience).ConfigureAwait(false), Is.All.True);
    }

    /// <summary>Whoever disposes the player waits for a disconnect which is still saving.</summary>
    [Test]
    public async Task DisposesAfterTheSaveAsync()
    {
        var (player, _) = await this._world.EnterAsync().ConfigureAwait(false);
        var goOn = new TaskCompletionSource();
        var turn = player.RunPersistenceExclusiveAsync(() => new ValueTask(goOn.Task)).AsTask();
        var leaving = player.RemoveFromGameAsync().AsTask();
        var disposing = player.DisposeAsync().AsTask();
        await Task.Delay(50).ConfigureAwait(false);
        Assert.That(disposing.IsCompleted, Is.False);
        goOn.SetResult();
        await Task.WhenAll(turn, leaving, disposing).WaitAsync(Patience).ConfigureAwait(false);
        Assert.That(this._world.Logger.Errors, Is.Empty);
    }

    /// <summary>A late save after the end does nothing, and the access to the stored data is closed.</summary>
    [Test]
    public async Task SavesAfterTheEndAsync()
    {
        var state = this.CountSaves();
        var player = new Player(this._world, new PlayerViews());
        Assert.That(await player.SaveProgressAsync().ConfigureAwait(false), Is.True);
        await player.DisposeAsync().ConfigureAwait(false);
        var saves = state.Saves;
        Assert.That(state.SavesAtTheEnd, Is.EqualTo(saves));
        Assert.That(await player.SaveProgressAsync().ConfigureAwait(false), Is.False);
        Assert.That(state.Saves, Is.EqualTo(saves));
    }

    /// <summary>A plug-in can disconnect a player who is already leaving, without waiting for itself.</summary>
    [Test]
    public async Task DisconnectsInsideOfLeavingAsync()
    {
        var (player, _) = await this._world.EnterAsync().ConfigureAwait(false);
        this._world.FirstMap.ObjectRemoved += _ => player.DisconnectAsync();
        await player.RemoveFromGameAsync().AsTask().WaitAsync(Patience).ConfigureAwait(false);
        await player.DisposeAsync().AsTask().WaitAsync(Patience).ConfigureAwait(false);
        ExpectGone(player);
    }

    /// <summary>A client which doesn't answer can't stop a disconnect without a save.</summary>
    [Test]
    public async Task DisconnectsWithoutAnAnswerAsync()
    {
        var (player, views) = await this._world.EnterAsync().ConfigureAwait(false);
        var goOn = new TaskCompletionSource();
        views.OnMessage = () => new(goOn.Task);
        await player.DisconnectWithoutSaveAsync().AsTask().WaitAsync(Patience).ConfigureAwait(false);
        ExpectGone(player);
        goOn.SetResult();
    }

    /// <summary>An item without a place isn't worn the next time, whatever its number was before.</summary>
    [Test]
    public async Task ItemWithoutPlaceIsNotWornAsync()
    {
        var character = this._world.Character();
        for (byte slot = 12; slot < 76; slot++)
        {
            character.Inventory!.Items.Add(NewItem(slot));
        }

        var (player, _) = await this._world.EnterAsync(character).ConfigureAwait(false);
        await player.TemporaryStorage!.AddItemAsync(3, NewItem(0)).ConfigureAwait(false);
        await player.RemoveFromGameAsync().ConfigureAwait(false);
        var (again, _) = await this._world.EnterAsync(character).ConfigureAwait(false);
        Assert.That((again.Inventory!.EquippedItems.Count, character.Inventory!.Items.Count), Is.EqualTo((0, 65)));
    }

    /// <summary>A warp closes the vault, and what the bag was like before a dialog doesn't come back later.</summary>
    [Test]
    public async Task WarpClosesTheDialogAsync()
    {
        var (player, _) = await this._world.EnterAsync().ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.NpcDialogOpened).ConfigureAwait(false);
        player.OpenVault();
        player.BackupInventory = new(player.Inventory!);
        await player.WarpToAsync(PlayerWorld.Gate(this._world.SecondMap, 20, 20, 20, 20)).ConfigureAwait(false);
        Assert.That((player.Vault, player.BackupInventory), Is.EqualTo(((IStorage?)null, (BackupItemStorage?)null)));
    }

    /// <summary>The connection only ends after the save, also if a packet closes it while the player is being taken out.</summary>
    [Test]
    public async Task PacketDisconnectsWhileLeavingAsync()
    {
        var state = this.CountSaves();
        var (player, _) = await this._world.EnterAsync().ConfigureAwait(false);
        player.PlayerDisconnected += x => x.DisposeAsync();
        var goOn = new TaskCompletionSource();
        var rest = new TaskCompletionSource();
        var packet = player.HandlePacketExclusiveAsync(async () =>
        {
            await goOn.Task.ConfigureAwait(false);
            await player.DisconnectAsync().ConfigureAwait(false);
            await rest.Task.ConfigureAwait(false);
        }).AsTask();
        var leaving = player.RemoveFromGameAsync().AsTask();
        goOn.SetResult();
        await Task.Delay(50).ConfigureAwait(false);
        var disposing = player.DisposeAsync().AsTask();
        await Task.Delay(50).ConfigureAwait(false);
        Assert.That((disposing.IsCompleted, player.PlayerState.CurrentState), Is.EqualTo((false, PlayerState.Disconnected)));
        rest.SetResult();
        await Task.WhenAll(packet, leaving, disposing).WaitAsync(Patience).ConfigureAwait(false);
        Assert.That(state.Saves, Is.EqualTo(1));
        Assert.That(() => player.PlayerState.CurrentState, Is.EqualTo(PlayerState.Finished).After(2000, 5));
    }

    /// <summary>The same if a plug-in closes the connection.</summary>
    [Test]
    public async Task PlugInDisconnectsWhileLeavingAsync()
    {
        var state = this.CountSaves();
        var (player, _) = await this._world.EnterAsync().ConfigureAwait(false);
        player.PlayerDisconnected += x => x.DisposeAsync();
        this._world.FirstMap.ObjectRemoved += _ => player.DisconnectAsync();
        await player.RemoveFromGameAsync().AsTask().WaitAsync(Patience).ConfigureAwait(false);
        Assert.That(state.Saves, Is.EqualTo(1));
        Assert.That(() => player.PlayerState.CurrentState, Is.EqualTo(PlayerState.Finished).After(2000, 5));
    }

    /// <summary>An item which is left from an earlier dialog isn't known by the backup of the next one, but it comes back too.</summary>
    /// <param name="isWarp">Whether a warp ends the first dialog.</param>
    [Test]
    public async Task ItemOfAnEarlierDialogAsync([Values] bool isWarp)
    {
        var character = this._world.Character();
        var item = NewItem(20);
        character.Inventory!.Items.Add(item);
        var (player, _) = await this._world.EnterAsync(character).ConfigureAwait(false);
        player.BackupInventory = new(player.Inventory!);
        await player.Inventory!.RemoveItemAsync(item).ConfigureAwait(false);
        await player.TemporaryStorage!.AddItemAsync(0, item).ConfigureAwait(false);
        if (isWarp)
        {
            await player.WarpToAsync(PlayerWorld.Gate(this._world.SecondMap, 20, 20, 20, 20)).ConfigureAwait(false);
            await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        }

        player.BackupInventory = new(player.Inventory!);
        await player.RemoveFromGameAsync().ConfigureAwait(false);
        var expectedSlot = isWarp ? (byte)20 : (byte)12;
        Assert.That((character.Inventory.Items.Single(), item.ItemSlot), Is.EqualTo((item, expectedSlot)));
    }

    /// <summary>An item which somebody has brought back already isn't stored twice, and keeps its place.</summary>
    [Test]
    public async Task RestoredBeforeLeavingAsync()
    {
        var character = this._world.Character();
        var item = NewItem(20);
        character.Inventory!.Items.Add(item);
        var (player, _) = await this._world.EnterAsync(character).ConfigureAwait(false);
        var backup = new BackupItemStorage(player.Inventory!);
        await player.Inventory!.RemoveItemAsync(item).ConfigureAwait(false);
        await player.TemporaryStorage!.AddItemAsync(0, item).ConfigureAwait(false);
        await backup.RestoreAsync().ConfigureAwait(false);
        await player.RemoveFromGameAsync().ConfigureAwait(false);
        Assert.That((character.Inventory.Items.Single(), item.ItemSlot), Is.EqualTo((item, (byte)20)));
        Assert.That(this._world.Logger.Errors, Is.Empty);
    }

    /// <summary>A client which is ready too early is ignored, so that its packet and a plug-in don't wait for each other.</summary>
    [Test]
    public async Task ReadyTooEarlyAsync()
    {
        var (player, _) = await this._world.EnterAsync().ConfigureAwait(false);
        var inside = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var goOn = new TaskCompletionSource();
        this._world.FirstMap.ObjectRemoved += async _ =>
        {
            inside.TrySetResult();
            await goOn.Task.ConfigureAwait(false);
            await player.DisconnectAsync().ConfigureAwait(false);
        };
        var warp = Task.Run(() => player.WarpToAsync(PlayerWorld.Gate(this._world.SecondMap, 20, 20, 20, 20)).AsTask());
        await inside.Task.WaitAsync(Patience).ConfigureAwait(false);
        await player.HandlePacketExclusiveAsync(player.ClientReadyAfterMapChangeAsync).AsTask().WaitAsync(Patience).ConfigureAwait(false);
        Assert.That(player.CurrentMap, Is.Null);
        goOn.SetResult();
        await warp.WaitAsync(Patience).ConfigureAwait(false);
        ExpectGone(player);
    }

    /// <summary>Whoever has disconnected can't enter any more, even if a plug-in refused the state.</summary>
    [Test]
    public async Task EntersAfterTheDisconnectAsync()
    {
        var (player, _) = await this._world.LogInAsync().ConfigureAwait(false);
        player.PlayerState.StateChanging += (_, e) => e.Cancel = e.Next == PlayerState.Disconnected;
        await player.DisconnectAsync().ConfigureAwait(false);
        Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.CharacterSelection));
        Assert.That(await player.EnterWorldAsync(this._world.Character()).ConfigureAwait(false), Is.False);
        ExpectGone(player);
    }

    /// <summary>The shop doesn't keep an item which went back to the bag.</summary>
    [Test]
    public async Task ShopAfterARestoreAsync()
    {
        var character = this._world.Character();
        var item = NewItem(20);
        character.Inventory!.Items.Add(item);
        var (player, _) = await this._world.EnterAsync(character).ConfigureAwait(false);
        var backup = new BackupItemStorage(player.Inventory!);
        await player.Inventory!.RemoveItemAsync(item).ConfigureAwait(false);
        await player.ShopStorage!.AddItemAsync(204, item).ConfigureAwait(false);
        await backup.RestoreAsync().ConfigureAwait(false);
        Assert.That((player.ShopStorage.Items.Count, player.Inventory.Items.Single(), item.ItemSlot), Is.EqualTo((0, item, (byte)20)));
        Assert.That(player.ShopStorage.GetItem(204), Is.Null);
    }

    /// <summary>Leaving a guild clears the player's matching guild status quickly, without disturbing a newer guild membership.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LeaveGuildRespectsGuildIdentityAndCompletesPromptlyAsync()
    {
        var (player, playerViews) = await this._world.EnterAsync().ConfigureAwait(false);
        var (observer, observerViews) = await this._world.EnterAsync().ConfigureAwait(false);
        await observer.MoveAsync(new(101, 100)).ConfigureAwait(false);
        player.GuildStatus = new(4, HNMO.Interfaces.GuildPosition.NormalMember);
        await player.LeaveGuildAsync(9).AsTask().WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
        Assert.That(player.GuildStatus?.GuildId, Is.EqualTo(4u));

        await player.LeaveGuildAsync(4).AsTask().WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
        Assert.That(player.GuildStatus, Is.Null);
        Assert.That(this._world.Clock.RunningDelays, Is.Zero);
        Assert.That(playerViews.Lines.LastOrDefault(), Is.EqualTo($"left guild {player.Name}"));
        Assert.That(observerViews.Lines.LastOrDefault(), Is.EqualTo($"left guild {player.Name}"));

        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            observerViews.OnLeftGuild = async _ =>
            {
                started.TrySetResult();
                await gate.Task.ConfigureAwait(false);
            };

            player.GuildStatus = new(4, HNMO.Interfaces.GuildPosition.NormalMember);
            var concurrentLeave = player.LeaveGuildAsync(4).AsTask();
            await started.Task.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
            player.GuildStatus = new(9, HNMO.Interfaces.GuildPosition.NormalMember);
            var replacement = player.GuildStatus;
            gate.SetResult();
            await concurrentLeave.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
            Assert.That(player.GuildStatus, Is.EqualTo(replacement));
        }
        finally
        {
            gate.TrySetResult();
            observerViews.OnLeftGuild = null;
        }

        var hung = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            observerViews.OnLeftGuild = _ => new ValueTask(hung.Task);
            player.GuildStatus = new(7, HNMO.Interfaces.GuildPosition.NormalMember);
            var timedOutLeave = player.LeaveGuildAsync(7).AsTask();
            Assert.That(() => this._world.Clock.IsWaiting(5000), Is.True.After(2000, 1));
            this._world.Clock.Advance(5000);
            await timedOutLeave.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
            Assert.That(player.GuildStatus, Is.Null);
        }
        finally
        {
            hung.TrySetResult();
            observerViews.OnLeftGuild = null;
        }
    }

    private static void ExpectGone(Player player)
        => Assert.That((player.CurrentMap, player.Id, player.SelectedCharacter), Is.EqualTo(((GameMap?)null, (ushort)0, (Character?)null)));

    private PlayerPersistenceTests.SavingContext CountSaves()
    {
        var context = DispatchProxy.Create<IPlayerContext, PlayerPersistenceTests.SavingContext>();
        var state = (PlayerPersistenceTests.SavingContext)(object)context;
        state.IsSaved = true;
        var provider = DispatchProxy.Create<IPersistenceContextProvider, PlayerPersistenceTests.OneContextProvider>();
        ((PlayerPersistenceTests.OneContextProvider)(object)provider).Context = context;
        this._world.PersistenceContextProvider = provider;
        return state;
    }

    private static Model.Item NewItem(byte slot)
    {
        var item = ModelBuilder.Item(ModelBuilder.Definition());
        item.ItemSlot = slot;
        return item;
    }
}
