// <copyright file="PacketAndDbDefectsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Buffers;
using System.IO.Pipelines;
using System.Reflection;
using System.Threading;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Views.Duel;
using HNMO.GameLogic.Views.Messenger;
using HNMO.GameServer;
using HNMO.GameServer.MessageHandler;
using HNMO.GameServer.MessageHandler.Items;
using HNMO.GameServer.MessageHandler.Messenger;
using HNMO.GameServer.RemoteView;
using HNMO.GameServer.RemoteView.Duel;
using HNMO.Interfaces;
using HNMO.Network;
using HNMO.Network.Packets.ClientToServer;
using HNMO.Network.Packets.ServerToClient;
using HNMO.Network.PlugIns;
using HNMO.Persistence;
using HNMO.Persistence.EntityFramework;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Nito.AsyncEx;

/// <summary>
/// Regression tests for B93/B08 (<see cref="DatabaseSnapshotService"/>),
/// RemoteView (<c>BUG-RV-02</c>, <c>BUG-RV-05a</c>),
/// and MessageHandler (<c>D-1..D-5</c>, <c>D-9</c>) across all 4 realms.
/// </summary>
[TestFixture]
public class PacketAndDbDefectsTests
{
    /// <summary>
    /// Verifies B93/B08: <see cref="DatabaseSnapshotService"/> includes <c>hnmo</c> schema,
    /// excludes <c>public</c> (ephemeral login tickets), and defines sequence reset SQL.
    /// </summary>
    [Test]
    public void DatabaseSnapshotService_IncludesHnmoSchema_ExcludesPublic_AndDefinesSequenceReset()
    {
        var schemasField = typeof(DatabaseSnapshotService).GetField("IncludedSchemas", BindingFlags.Static | BindingFlags.NonPublic);
        Assert.That(schemasField, Is.Not.Null);
        var schemas = (string[])schemasField!.GetValue(null)!;
        Assert.That(schemas, Does.Contain(SchemaNames.Hnmo));
        Assert.That(schemas, Does.Not.Contain("public"));

        Assert.That(DatabaseSnapshotService.ResetIdentitySequencesSql, Does.Contain("hnmo.chat_log"));
        Assert.That(DatabaseSnapshotService.ResetIdentitySequencesSql, Does.Contain("pg_get_serial_sequence"));
        Assert.That(DatabaseSnapshotService.ResetIdentitySequencesSql, Does.Contain("setval"));
        Assert.That(DatabaseSnapshotService.ResetIdentitySequencesSql, Does.Contain("HnmoCrossWhisper"));
    }

    /// <summary>
    /// Verifies that <see cref="DatabaseSnapshotService.RuntimeSchemaSql"/> includes every runtime-SQL table
    /// (admin RBAC, gift/GM log, Arena/online/license/whisper, and hnmo shared/trace tables) before COPY.
    /// </summary>
    [Test]
    public void DatabaseSnapshotService_RuntimeSchemaSql_IncludesAllRuntimeTables()
    {
        var sql = DatabaseSnapshotService.RuntimeSchemaSql;
        string[] expectedTables =
        [
            "hnmo.player_feature_state",
            "hnmo.archived_feature_state",
            "hnmo.chat_log",
            "hnmo.item_origin",
            "hnmo.item_trace_event",
            "hnmo.item_trace_meta",
            "hnmo.one_time_job",
            "admin.\"Role\"",
            "admin.\"RoleGrant\"",
            "admin.\"UserRole\"",
            "admin.\"KeyRole\"",
            "data.\"GiftItemTag\"",
            "data.\"GmCommandLog\"",
            "data.\"HnmoArenaAccount\"",
            "data.\"HnmoArenaSchedule\"",
            "data.\"HnmoArenaGuildXp\"",
            "data.\"HnmoOnlinePlayer\"",
            "data.\"HnmoLicensedLogin\"",
            "data.\"HnmoCrossWhisper\"",
        ];

        foreach (var table in expectedTables)
        {
            Assert.That(sql, Does.Contain(table), $"RuntimeSchemaSql must create {table} before COPY.");
        }
    }

    /// <summary>
    /// Verifies BUG-RV-02 for <see cref="ItemSerializer"/>, <see cref="ItemSerializer095"/>,
    /// and <see cref="ItemSerializerExtended"/> when writing into dirty recycled spans.
    /// </summary>
    [Test]
    public void ItemSerializers_ZeroRecycledBufferBytes()
    {
        var persistence = new InMemoryPersistenceContextProvider();
        using var ctx = persistence.CreateNewContext();
        var item = ctx.CreateNew<Item>();
        item.Definition = new ItemDefinition
        {
            Group = 0,
            Number = 1,
            Durability = 20,
        };
        item.Level = 0;
        item.Durability = 20;

        var s12 = new ItemSerializer();
        var buf12 = new byte[s12.NeededSpace];
        Array.Fill(buf12, (byte)0xFF);
        s12.SerializeItem(buf12, item);
        Assert.That(buf12[3], Is.Zero, "ItemSerializer target[3] must not retain recycled garbage.");
        Assert.That(buf12[4], Is.Zero, "ItemSerializer target[4] must not retain recycled garbage.");

        var s095 = new ItemSerializer095();
        var buf095 = new byte[s095.NeededSpace];
        Array.Fill(buf095, (byte)0xFF);
        s095.SerializeItem(buf095, item);
        Assert.That(buf095[3], Is.Zero, "ItemSerializer095 target[3] must not retain recycled garbage.");

        var sExt = new ItemSerializerExtended();
        var bufExt = new byte[sExt.NeededSpace];
        Array.Fill(bufExt, (byte)0xFF);
        var written = sExt.SerializeItem(bufExt, item);
        Assert.That(written, Is.GreaterThanOrEqualTo(5));
        for (int i = written; i < bufExt.Length; i++)
        {
            Assert.That(bufExt[i], Is.Zero, $"ItemSerializerExtended unused byte [{i}] must be zeroed.");
        }

        // Also ensure minimal 5-byte span does not throw.
        var minBuf = new byte[written];
        Array.Fill(minBuf, (byte)0xFF);
        Assert.DoesNotThrow(() => sExt.SerializeItem(minBuf, item));
    }

    /// <summary>
    /// Verifies BUG-RV-02 for <see cref="DuelSpectatorListUpdatePlugIn"/> and <see cref="DuelStatusUpdatePlugIn"/>:
    /// unused slots in recycled <c>Output.GetSpan</c> buffers must be zeroed.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task DuelUpdatePlugIns_ZeroUnusedSlotsInRecycledBuffersAsync()
    {
        var writer = new DirtyPipeWriter(256);
        var conn = new Mock<IConnection>();
        conn.SetupGet(c => c.Connected).Returns(true);
        conn.SetupGet(c => c.OutputLock).Returns(new AsyncLock());
        conn.SetupGet(c => c.Output).Returns(writer);

        await using var gameContext = LoginTestSetup.CreateGameServerContext(
            LoginTestSetup.CreatePersistence(new Mock<IPlayerContext>().Object),
            new Mock<ILoginServer>().Object);
        var remotePlayer = new RemotePlayer(gameContext, conn.Object, new ClientVersion(6, 3, ClientLanguage.Invariant));

        var specPlugIn = new DuelSpectatorListUpdatePlugIn(remotePlayer);
        await specPlugIn.UpdateSpectatorListAsync(Array.Empty<Player>()).ConfigureAwait(false);
        var specBytes = writer.WrittenMemory.ToArray();
        Assert.That(specBytes.Length, Is.EqualTo(DuelSpectatorListRef.Length));
        for (int i = 4; i < specBytes.Length; i++)
        {
            Assert.That(specBytes[i], Is.Zero, $"DuelSpectatorList byte [{i}] must be zeroed.");
        }

        writer.Reset();
        var statusPlugIn = new DuelStatusUpdatePlugIn(remotePlayer);
        await statusPlugIn.UpdateStatusAsync(new DuelRoom?[4]).ConfigureAwait(false);
        var statusBytes = writer.WrittenMemory.ToArray();
        Assert.That(statusBytes.Length, Is.EqualTo(DuelStatusRef.Length));
        for (int i = 4; i < statusBytes.Length; i++)
        {
            Assert.That(statusBytes[i], Is.Zero, $"DuelStatus byte [{i}] must be zeroed.");
        }
    }

    /// <summary>
    /// Verifies BUG-RV-05a: <see cref="AppearanceSerializer095"/> includes Classic 0.97d armor sets (#16..31).
    /// </summary>
    [Test]
    public void AppearanceSerializer095_SerializesItemNumbers16To31()
    {
        var persistence = new InMemoryPersistenceContextProvider();
        using var ctx = persistence.CreateNewContext();
        var itemAppearance = ctx.CreateNew<ItemAppearance>();
        itemAppearance.ItemSlot = InventoryConstants.HelmSlot;
        itemAppearance.Definition = new ItemDefinition { Group = 7, Number = 20 };

        var appearance = new Mock<IAppearanceData>();
        appearance.SetupGet(a => a.CharacterClass).Returns(new CharacterClass { Number = 0 });
        appearance.SetupGet(a => a.Pose).Returns(CharacterPose.Standing);
        appearance.SetupGet(a => a.EquippedItems).Returns(new[] { itemAppearance });

        var serializer = new AppearanceSerializer095();
        var target = new byte[serializer.NeededSpace];
        serializer.WriteAppearanceData(target, appearance.Object, useCache: false);

        // Number 20 => high nibble of byte 3 is (20 & 0x0F) = 4, and bit 0x80 of byte 9 is set (20 / 16 == 1).
        Assert.That((target[3] >> 4) & 0x0F, Is.EqualTo(4));
        Assert.That(target[9] & 0x80, Is.EqualTo(0x80));
    }

    /// <summary>
    /// Verifies D-1: <see cref="CharacterWalkBaseHandlerPlugIn"/> guards <c>StepCount &lt;= payload.Length * 2</c>.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task CharacterWalkHandler_StepCountExceedsPayload_DoesNotThrowAsync()
    {
        await using var gameContext = LoginTestSetup.CreateGameServerContext(
            LoginTestSetup.CreatePersistence(new Mock<IPlayerContext>().Object),
            new Mock<ILoginServer>().Object);
        var player = new LoginTestPlayer(gameContext);

        // 7-byte walk packet: 1 direction byte (max 2 steps), but StepCount = 15.
        var packet = new byte[] { 0xC1, 0x07, 0xD4, 100, 100, 0x0F, 0x12 };
        await new CharacterWalkHandlerPlugIn().HandlePacketAsync(player, packet).ConfigureAwait(false);
        await new CharacterWalkHandlerPlugIn075().HandlePacketAsync(player, packet).ConfigureAwait(false);
    }

    /// <summary>
    /// Verifies D-2: <see cref="ItemMoveHandlerPlugIn"/> guards <c>packet.Length &gt;= 7 + itemSize</c>
    /// across 4-byte (0.95/0.97d), 12-byte (S1/S3/S6), and 15-byte (S19) item serializers.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ItemMoveHandler_TruncatedPacket_DoesNotThrowAsync()
    {
        await using var gameContext = LoginTestSetup.CreateGameServerContext(
            LoginTestSetup.CreatePersistence(new Mock<IPlayerContext>().Object),
            new Mock<ILoginServer>().Object);
        var player = new LoginTestPlayer(gameContext);
        var handler = new ItemMoveHandlerPlugIn();

        // Short packet (< 7 + 12 = 19 bytes)
        var shortPacket = new byte[10];
        shortPacket[0] = 0xC3;
        shortPacket[1] = 10;
        shortPacket[2] = ItemMoveRequest.Code;
        await handler.HandlePacketAsync(player, shortPacket).ConfigureAwait(false);
    }

    /// <summary>
    /// Verifies D-3: <see cref="LetterDeleteHandlerPlugIn"/> guards <c>packet.Length &gt;= LetterDeleteRequest.Length</c>.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task LetterDeleteHandler_TruncatedPacket_DoesNotThrowAsync()
    {
        await using var gameContext = LoginTestSetup.CreateGameServerContext(
            LoginTestSetup.CreatePersistence(new Mock<IPlayerContext>().Object),
            new Mock<ILoginServer>().Object);
        var player = new LoginTestPlayer(gameContext);

        var shortPacket = new byte[] { 0xC1, 0x03, LetterDeleteRequest.Code };
        await new LetterDeleteHandlerPlugIn().HandlePacketAsync(player, shortPacket).ConfigureAwait(false);
    }

    /// <summary>
    /// Verifies D-4: <see cref="LetterSendHandlerPlugIn"/> guards <c>packet.Length &lt; 83</c>
    /// without reading <c>message.LetterId</c> on &lt; 8 byte frames.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task LetterSendHandler_Sub8BytePacket_DoesNotThrowAsync()
    {
        await using var gameContext = LoginTestSetup.CreateGameServerContext(
            LoginTestSetup.CreatePersistence(new Mock<IPlayerContext>().Object),
            new Mock<ILoginServer>().Object);
        var player = new LoginTestPlayer(gameContext);

        var shortPacket = new byte[] { 0xC3, 0x05, LetterSendRequest.Code, 0x00, 0x00 };
        await new LetterSendHandlerPlugIn().HandlePacketAsync(player, shortPacket).ConfigureAwait(false);
    }

    /// <summary>
    /// Verifies D-5: <see cref="JewelMixHandlerPlugIn"/> validates <c>packet.Length &gt;= 7</c> for <c>Unmix</c>
    /// and returns cleanly on unmapped <c>Operation</c> / <c>MixingStackSize</c>.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task JewelMixHandler_TruncatedUnmixAndUnmappedEnums_ReturnCleanlyAsync()
    {
        await using var gameContext = LoginTestSetup.CreateGameServerContext(
            LoginTestSetup.CreatePersistence(new Mock<IPlayerContext>().Object),
            new Mock<ILoginServer>().Object);
        var player = new LoginTestPlayer(gameContext);
        var handler = new JewelMixHandlerPlugIn();

        // 6-byte Unmix packet (missing UnmixingSourceSlot at index 6)
        var shortUnmix = new byte[] { 0xC1, 0x06, LahapJewelMixRequest.Code, (byte)LahapJewelMixRequest.MixType.Unmix, 0x00, 0x00 };
        await handler.HandlePacketAsync(player, shortUnmix).ConfigureAwait(false);

        // Unmapped Operation
        var badOp = new byte[] { 0xC1, 0x07, LahapJewelMixRequest.Code, 99, 0x00, 0x00, 0x00 };
        await handler.HandlePacketAsync(player, badOp).ConfigureAwait(false);

        // Unmapped MixingStackSize
        var badStack = new byte[] { 0xC1, 0x07, LahapJewelMixRequest.Code, (byte)LahapJewelMixRequest.MixType.Mix, 0x00, 99, 0x00 };
        await handler.HandlePacketAsync(player, badStack).ConfigureAwait(false);
    }

    /// <summary>
    /// Verifies i508: <c>0x34</c> item repair handlers do not drop unencrypted <c>C1</c> packets for &lt; 1.0 realms
    /// (0.75, 0.97d) or &gt;= 1.0 realms (Season 6.3, Season 9, Arena, HNMO Classic), so installed clients and web
    /// pet healing (<c>C1</c>) as well as web inventory repair (<c>C3</c>) are handled.
    /// </summary>
    /// <param name="season">The client season.</param>
    /// <param name="episode">The client episode.</param>
    /// <param name="expectedHandlerType">The expected handler plugin type.</param>
    [TestCase(0, 75, typeof(ItemRepairHandlerPlugIn075))]
    [TestCase(0, 97, typeof(ItemRepairHandlerPlugIn075))]
    [TestCase(1, 0, typeof(ItemRepairHandlerPlugIn))]
    [TestCase(3, 0, typeof(ItemRepairHandlerPlugIn))]
    [TestCase(6, 3, typeof(ItemRepairHandlerPlugIn))]
    [TestCase(9, 2, typeof(ItemRepairHandlerPlugIn))]
    [TestCase(106, 3, typeof(ItemRepairHandlerPlugIn))]
    public void ItemRepairHandler_VersionSplit_AcceptsC1AndC3AcrossAllRealms(byte season, byte episode, Type expectedHandlerType)
    {
        var manager = new PlugInManager(null, new NullLoggerFactory(), null, null);
        manager.RegisterPlugIn<IPacketHandlerPlugIn, ItemRepairHandlerPlugIn>();
        manager.RegisterPlugIn<IPacketHandlerPlugIn, ItemRepairHandlerPlugIn075>();

        var versionProvider = new Mock<IClientVersionProvider>();
        versionProvider.Setup(p => p.ClientVersion).Returns(new ClientVersion(season, episode, ClientLanguage.Invariant));

        using var container = new MainPacketHandlerPlugInContainer(versionProvider.Object, manager, new NullLoggerFactory());
        container.Initialize();

        var handler = container[ItemRepair.Code];
        Assert.That(handler, Is.Not.Null);
        Assert.That(handler!.GetType(), Is.EqualTo(expectedHandlerType));
        Assert.That(handler.IsEncryptionExpected, Is.False);
    }

    /// <summary>
    /// Verifies i508 end-to-end through <see cref="MainPacketHandlerPlugInContainer.HandlePacketAsync"/>:
    /// both <c>C1</c> (<see cref="RepairItemRequest"/>) and <c>C3</c> (<see cref="ItemRepair"/>) repair single items
    /// and repair-all (<c>0xFF</c>) across Season 6.3, Season 9, Arena, and HNMO Classic, while Classic 0.97d (<c>0.97</c>)
    /// <c>C1</c> continues to work unchanged.
    /// </summary>
    /// <param name="season">The client season.</param>
    /// <param name="episode">The client episode.</param>
    /// <returns>A task.</returns>
    [TestCase(0, 97)]
    [TestCase(6, 3)]
    [TestCase(9, 2)]
    [TestCase(106, 3)]
    public async Task ItemRepairHandler_ContainerDispatch_RepairsWithC1AndC3AcrossAllRealmsAsync(byte season, byte episode)
    {
        var (gameContext, remotePlayer, invItem, equippedItem) = await CreateRepairTestPlayerAsync(season, episode).ConfigureAwait(false);
        await using var ctx = gameContext;

        // C1 RepairItemRequest for single item (installed game + web pet healing).
        var zenBeforeC1 = remotePlayer.Money;
        var c1Single = new byte[RepairItemRequest.Length];
        _ = new RepairItemRequest(c1Single) { ItemSlot = 20, IsSelfRepair = true };
        await remotePlayer.MainPacketHandler.HandlePacketAsync(remotePlayer, c1Single).ConfigureAwait(false);
        Assert.That(invItem.Durability, Is.EqualTo(10), "C1 RepairItemRequest must repair worn inventory item.");
        Assert.That(remotePlayer.Money, Is.LessThan(zenBeforeC1), "C1 RepairItemRequest must charge zen.");

        // C1 RepairItemRequest for repair-all (0xFF).
        equippedItem.Durability = 4;
        var zenBeforeC1All = remotePlayer.Money;
        var c1All = new byte[RepairItemRequest.Length];
        _ = new RepairItemRequest(c1All) { ItemSlot = 0xFF, IsSelfRepair = false };
        await remotePlayer.MainPacketHandler.HandlePacketAsync(remotePlayer, c1All).ConfigureAwait(false);
        Assert.That(equippedItem.Durability, Is.EqualTo(10), "C1 RepairItemRequest 0xFF must repair equipped item.");
        Assert.That(remotePlayer.Money, Is.LessThan(zenBeforeC1All), "C1 RepairItemRequest 0xFF must charge zen.");

        // C3 ItemRepair for 1.0+ realms (web inventory repair).
        if (season >= 1)
        {
            invItem.Durability = 4;
            var zenBeforeC3 = remotePlayer.Money;
            var c3Single = new byte[ItemRepair.Length];
            _ = new ItemRepair(c3Single) { InventoryItemSlot = 20, IsSelfRepair = true };
            await remotePlayer.MainPacketHandler.HandlePacketAsync(remotePlayer, c3Single).ConfigureAwait(false);
            Assert.That(invItem.Durability, Is.EqualTo(10), "C3 ItemRepair must repair worn inventory item.");
            Assert.That(remotePlayer.Money, Is.LessThan(zenBeforeC3), "C3 ItemRepair must charge zen.");

            equippedItem.Durability = 4;
            var zenBeforeC3All = remotePlayer.Money;
            var c3All = new byte[ItemRepair.Length];
            _ = new ItemRepair(c3All) { InventoryItemSlot = 0xFF, IsSelfRepair = false };
            await remotePlayer.MainPacketHandler.HandlePacketAsync(remotePlayer, c3All).ConfigureAwait(false);
            Assert.That(equippedItem.Durability, Is.EqualTo(10), "C3 ItemRepair 0xFF must repair equipped item.");
            Assert.That(remotePlayer.Money, Is.LessThan(zenBeforeC3All), "C3 ItemRepair 0xFF must charge zen.");
        }

        // Short/unexpected packets must be ignored safely without throwing or repairing.
        invItem.Durability = 4;
        var zenBeforeBad = remotePlayer.Money;
        await remotePlayer.MainPacketHandler.HandlePacketAsync(remotePlayer, new byte[] { 0xC1, 0x04, ItemRepair.Code, 20 }).ConfigureAwait(false);
        await remotePlayer.MainPacketHandler.HandlePacketAsync(remotePlayer, new byte[] { 0xC2, 0x05, 0x00, ItemRepair.Code, 20 }).ConfigureAwait(false);
        Assert.That(invItem.Durability, Is.EqualTo(4));
        Assert.That(remotePlayer.Money, Is.EqualTo(zenBeforeBad));
    }

    /// <summary>
    /// Verifies i508 host upgrade compatibility when "Item Repair Handler" (<see cref="ItemRepairHandlerPlugIn"/>)
    /// was switched off as a 1.0.8 stopgap and stays off after updating: <see cref="ItemRepairHandlerPlugIn075"/> remains
    /// active and handles both <c>C1</c> and <c>C3</c> repair packets across Season 6.3, Season 9, Arena, and HNMO Classic.
    /// </summary>
    /// <param name="season">The client season.</param>
    /// <param name="episode">The client episode.</param>
    /// <returns>A task.</returns>
    [TestCase(6, 3)]
    [TestCase(9, 2)]
    [TestCase(106, 3)]
    public async Task ItemRepairHandler_WhenSeason1PlusPlugInDisabled_FallsBackTo075AndRepairsC1AndC3Async(byte season, byte episode)
    {
        var (gameContext, remotePlayer, invItem, _) = await CreateRepairTestPlayerAsync(season, episode, disableSeason1PlusHandler: true).ConfigureAwait(false);
        await using var ctx = gameContext;

        Assert.That(remotePlayer.MainPacketHandler[ItemRepair.Code]?.GetType(), Is.EqualTo(typeof(ItemRepairHandlerPlugIn075)));

        var c1Single = new byte[RepairItemRequest.Length];
        _ = new RepairItemRequest(c1Single) { ItemSlot = 20, IsSelfRepair = true };
        await remotePlayer.MainPacketHandler.HandlePacketAsync(remotePlayer, c1Single).ConfigureAwait(false);
        Assert.That(invItem.Durability, Is.EqualTo(10));

        invItem.Durability = 4;
        var c3Single = new byte[ItemRepair.Length];
        _ = new ItemRepair(c3Single) { InventoryItemSlot = 20, IsSelfRepair = true };
        await remotePlayer.MainPacketHandler.HandlePacketAsync(remotePlayer, c3Single).ConfigureAwait(false);
        Assert.That(invItem.Durability, Is.EqualTo(10));
    }

    private static async ValueTask<(GameServerContext Context, RemotePlayer Player, Item InventoryItem, Item EquippedItem)> CreateRepairTestPlayerAsync(
        byte season,
        byte episode,
        bool disableSeason1PlusHandler = false)
    {
        var writer = new DirtyPipeWriter(256);
        var conn = new Mock<IConnection>();
        conn.SetupGet(c => c.Connected).Returns(true);
        conn.SetupGet(c => c.OutputLock).Returns(new AsyncLock());
        conn.SetupGet(c => c.Output).Returns(writer);

        var gameContext = LoginTestSetup.CreateGameServerContext(
            new InMemoryPersistenceContextProvider(),
            new Mock<ILoginServer>().Object);
        gameContext.PlugInManager.RegisterPlugIn<IPacketHandlerPlugIn, ItemRepairHandlerPlugIn>();
        gameContext.PlugInManager.RegisterPlugIn<IPacketHandlerPlugIn, ItemRepairHandlerPlugIn075>();
        if (disableSeason1PlusHandler)
        {
            gameContext.PlugInManager.DeactivatePlugIn(typeof(ItemRepairHandlerPlugIn));
        }

        var remotePlayer = new RemotePlayer(gameContext, conn.Object, new ClientVersion(season, episode, ClientLanguage.Invariant));
        var character = PlayerTestHelper.CreateCharacter(gameContext);
        await PlayerTestHelper.EnterWorldAsync(remotePlayer, character).ConfigureAwait(false);
        remotePlayer.Money = 1_000_000;

        static Item CreateWornWearable(IGameContext ctx)
        {
            var defMock = new Mock<ItemDefinition>();
            defMock.SetupAllProperties();
            defMock.Setup(d => d.BasePowerUpAttributes).Returns(new List<ItemBasePowerUpDefinition>());
            defMock.Setup(d => d.PossibleItemSetGroups).Returns(new List<ItemSetGroup>());
            var def = defMock.Object;
            def.Width = 1;
            def.Height = 1;
            def.Durability = 10;
            def.ItemSlot = new ItemSlotType();
            def.IsRepairable = true;

            var itemMock = new Mock<Item>();
            itemMock.SetupAllProperties();
            itemMock.Setup(i => i.ItemOptions).Returns(new List<ItemOptionLink>());
            itemMock.Setup(i => i.ItemSetGroups).Returns(new List<ItemOfItemSet>());
            itemMock.Object.Definition = def;
            itemMock.Object.Durability = 4;
            return itemMock.Object;
        }

        var invItem = CreateWornWearable(gameContext);
        var equippedItem = CreateWornWearable(gameContext);
        await remotePlayer.Inventory!.AddItemAsync(20, invItem).ConfigureAwait(false);
        await remotePlayer.Inventory!.AddItemAsync(InventoryConstants.WingsSlot, equippedItem).ConfigureAwait(false);
        return (gameContext, remotePlayer, invItem, equippedItem);
    }

    /// <summary>
    /// Verifies that <see cref="PostgresBootstrap"/> snapshot database name matchers isolate each realm's
    /// <c>_old_</c> and <c>_rst_</c> copies and never cross-match <c>hnmo</c> against <c>hnmo_s9</c>,
    /// <c>hnmo_arena</c>, or <c>hnmo_classic</c>.
    /// </summary>
    [Test]
    public void PostgresBootstrap_SnapshotDatabaseMatchers_IsolateRealmDatabases()
    {
        var guid = Guid.NewGuid().ToString("N");
        var hnmoPrefix = PostgresBootstrap.GetSnapshotPrefix("hnmo");
        var s9Prefix = PostgresBootstrap.GetSnapshotPrefix("hnmo_s9");
        var arenaPrefix = PostgresBootstrap.GetSnapshotPrefix("hnmo_arena");
        var classicPrefix = PostgresBootstrap.GetSnapshotPrefix("hnmo_classic");

        Assert.That(PostgresBootstrap.IsOldSnapshotDatabaseForTarget($"{hnmoPrefix}_old_{guid}", "hnmo"), Is.True);
        Assert.That(PostgresBootstrap.IsOldSnapshotDatabaseForTarget($"{s9Prefix}_old_{guid}", "hnmo"), Is.False);
        Assert.That(PostgresBootstrap.IsOldSnapshotDatabaseForTarget($"{arenaPrefix}_old_{guid}", "hnmo"), Is.False);
        Assert.That(PostgresBootstrap.IsOldSnapshotDatabaseForTarget($"{classicPrefix}_old_{guid}", "hnmo"), Is.False);

        Assert.That(PostgresBootstrap.IsOldSnapshotDatabaseForTarget($"{s9Prefix}_old_{guid}", "hnmo_s9"), Is.True);
        Assert.That(PostgresBootstrap.IsOldSnapshotDatabaseForTarget($"{hnmoPrefix}_old_{guid}", "hnmo_s9"), Is.False);
        Assert.That(PostgresBootstrap.IsStagingSnapshotDatabaseForTarget($"{arenaPrefix}_rst_{guid}", "hnmo_arena"), Is.True);
        Assert.That(PostgresBootstrap.IsStagingSnapshotDatabaseForTarget($"{classicPrefix}_old_{guid}", "hnmo_classic"), Is.False);

        // Unhashed / legacy 20-char copies are left alone (not matched, not restored, not deleted).
        Assert.That(PostgresBootstrap.IsOldSnapshotDatabaseForTarget($"hnmo_old_{guid}", "hnmo"), Is.False);
        Assert.That(PostgresBootstrap.IsOldSnapshotDatabaseForTarget($"hnmo_s9_old_{guid}", "hnmo_s9"), Is.False);

        var longName = "very_long_host_database_name";
        var longNameS9 = "very_long_host_database_name_s9";
        var prefix = PostgresBootstrap.GetSnapshotPrefix(longName);
        var prefixS9 = PostgresBootstrap.GetSnapshotPrefix(longNameS9);
        Assert.That(prefix.Length, Is.LessThanOrEqualTo(26));
        Assert.That(prefix, Is.Not.EqualTo(prefixS9));
        Assert.That(System.Text.Encoding.UTF8.GetByteCount($"{prefix}_old_{guid}"), Is.LessThanOrEqualTo(63));
        Assert.That(PostgresBootstrap.IsOldSnapshotDatabaseForTarget($"{prefix}_old_{guid}", longName), Is.True);
        Assert.That(PostgresBootstrap.IsOldSnapshotDatabaseForTarget($"{prefix}_old_{guid}", longNameS9), Is.False);
        Assert.That(PostgresBootstrap.IsOldSnapshotDatabaseForTarget($"very_long_host_datab_old_{guid}", longName), Is.False);
        Assert.That(PostgresBootstrap.IsOldSnapshotDatabaseForTarget($"very_long_host_datab_old_{guid}", longNameS9), Is.False);
    }

    /// <summary>
    /// Verifies that <see cref="DatabaseRecoveryHealth"/> records and clears both crash-recovery
    /// and pending <c>_old_</c> cleanup notices cleanly.
    /// </summary>
    [Test]
    public void DatabaseRecoveryHealth_RecordsAndClearsNotices()
    {
        DatabaseRecoveryHealth.ClearAll();
        try
        {
            DatabaseRecoveryHealth.RecordCrashRecovery("hnmo_s9", "hnmo_s9_old_0123456789abcdef0123456789abcdef");
            Assert.That(DatabaseRecoveryHealth.CurrentCrashRecoveries, Has.Count.EqualTo(1));
            Assert.That(DatabaseRecoveryHealth.CurrentCrashRecoveries[0].TargetDatabase, Is.EqualTo("hnmo_s9"));

            var backupDb = "hnmo_old_0123456789abcdef0123456789abcdef";
            DatabaseRecoveryHealth.RecordPendingOldDatabaseCleanup("hnmo", backupDb, "Simulated lock");
            Assert.That(DatabaseRecoveryHealth.CurrentPendingCleanups, Has.Count.EqualTo(1));
            Assert.That(DatabaseRecoveryHealth.CurrentPendingCleanups[0].BackupDatabase, Is.EqualTo(backupDb));

            DatabaseRecoveryHealth.ClearPendingOldDatabaseCleanup(backupDb);
            Assert.That(DatabaseRecoveryHealth.CurrentPendingCleanups, Is.Empty);
        }
        finally
        {
            DatabaseRecoveryHealth.ClearAll();
        }
    }

    private sealed class DirtyPipeWriter(int capacity) : PipeWriter
    {
        private readonly byte[] _buffer = Enumerable.Repeat((byte)0xFF, capacity).ToArray();
        private int _written;

        public ReadOnlyMemory<byte> WrittenMemory => this._buffer.AsMemory(0, this._written);

        public void Reset()
        {
            Array.Fill(this._buffer, (byte)0xFF);
            this._written = 0;
        }

        public override void Advance(int bytes) => this._written += bytes;

        public override Memory<byte> GetMemory(int sizeHint = 0) => this._buffer.AsMemory(this._written);

        public override Span<byte> GetSpan(int sizeHint = 0) => this._buffer.AsSpan(this._written);

        public override void CancelPendingFlush()
        {
        }

        public override void Complete(Exception? exception = null)
        {
        }

        public override ValueTask<FlushResult> FlushAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult(new FlushResult(false, false));
    }
}
