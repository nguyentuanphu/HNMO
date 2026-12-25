// <copyright file="AntiCheatUntestedChecksTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Linq;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlayerActions.Character;
using HNMO.GameLogic.PlayerActions.Chat;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlayerActions.PlayerStore;
using HNMO.GameLogic.PlayerActions.Skills;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.AntiCheat;
using HNMO.GameLogic.PlugIns.DuplicateItems;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Character;
using HNMO.GameLogic.Views.Inventory;
using HNMO.GameLogic.Views.Login;
using HNMO.GameLogic.Views.PlayerShop;
using HNMO.GameServer.MessageHandler.Login;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>
/// Regression and coverage tests for server-side anti-cheat and anti-exploit checks that previously lacked tests (i224):
/// <list type="number">
/// <item><description><see cref="AntiCheatPlugIn.RecordSafeZoneAttempt"/> via <see cref="AttackActionValidator.CanAttackAsync"/> (melee + skill, and toggle off).</description></item>
/// <item><description><see cref="AntiCheatEngine.EvaluateAttack"/> rolling <see cref="AntiCheatConfiguration.StrikeWindowMinutes"/> pruning and check toggles.</description></item>
/// <item><description><see cref="AntiCheatPlugIn"/> <see cref="AntiCheatConfiguration.BotLikeCooldownMinutes"/> suppression and EN/VI GM alert delivery.</description></item>
/// <item><description><see cref="AntiCheatAuditStore"/> <see cref="AntiCheatConfiguration.MaxAuditEntries"/> cap enforcement and <see cref="AntiCheatAuditStore.Clear"/>.</description></item>
/// <item><description><see cref="LogOutByCheatDetectionHandlerPlugIn.HandlePacketAsync"/> cheat-detection packet logout.</description></item>
/// <item><description><see cref="DuplicateItemsPlugIn.RefuseFrozenAsync"/> EN/VI refusal vs unfrozen pass.</description></item>
/// <item><description><see cref="ItemRepairAction.RepairItemAsync"/> pet-slot repair refusal without an opened NPC.</description></item>
/// <item><description><see cref="ItemStackAction"/> Lahap NPC check for jewel combine/dismantle anti-dupe guard.</description></item>
/// <item><description><see cref="BuyRequestAction.BuyItemAsync"/> invalid low shop slot rejection.</description></item>
/// <item><description><see cref="DeleteCharacterAction"/> non-owned character deletion guard.</description></item>
/// <item><description><see cref="ChatMessageAction"/> spoofed sender character name warning.</description></item>
/// </list>
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class AntiCheatUntestedChecksTests
{
    private string _statePath = string.Empty;

    /// <summary>Sets up an isolated temp audit state path.</summary>
    [SetUp]
    public void SetUp()
    {
        this._statePath = Path.Combine(Path.GetTempPath(), $"hnmo-i224-ac-{Guid.NewGuid():N}.json");
    }

    /// <summary>Cleans up temp files and static duplicate-freeze state.</summary>
    [TearDown]
    public void TearDown()
    {
        DuplicateItemsPlugIn.Refresh(null);
        DuplicateItemsPlugIn.PausePeriodicRefresh = false;
        if (File.Exists(this._statePath))
        {
            File.Delete(this._statePath);
        }
    }

    /// <summary>Verifies safezone melee and skill attack attempts log Blocked SafeZoneAttack entries when enabled.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task RecordSafeZoneAttempt_LogsMeleeAndSkillAttemptsWhenEnabledAsync()
    {
        var context = CreateSafeZoneGameContext();
        var player = new SafeZoneTestPlayer(context, "203.0.113.42")
        {
            Account = new HNMO.Persistence.BasicModel.Account { LoginName = "sz_user" },
        };
        var character = new HNMO.Persistence.BasicModel.Character
        {
            Name = "SafeHero",
            CharacterClass = new HNMO.Persistence.BasicModel.CharacterClass { Number = 1 },
            CurrentMap = context.Configuration.Maps.First(),
            PositionX = 125,
            PositionY = 125,
        };
        await player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false);
        await player.SetSelectedCharacterAsync(character).ConfigureAwait(false);

        var plugIn = new AntiCheatPlugIn(new FixedTimeProvider(new DateTimeOffset(2026, 12, 20, 1, 0, 0, TimeSpan.Zero)))
        {
            Configuration = new AntiCheatConfiguration
            {
                Enabled = true,
                LogSafeZoneAttempts = true,
                FileName = this._statePath,
            },
        };
        context.PlugInManager.RegisterPlugInAtPlugInPoint<IAttackSpeedCheckPlugIn>(plugIn);
        context.PlugInManager.ActivatePlugIn(typeof(AntiCheatPlugIn).GUID);

        var skill = new Skill { Number = 41, Name = "Twisting Slash" };
        Assert.That(await AttackActionValidator.CanAttackAsync(player, null).ConfigureAwait(false), Is.False);
        Assert.That(await AttackActionValidator.CanAttackAsync(player, skill).ConfigureAwait(false), Is.False);

        var entries = AntiCheatAuditStore.Open(this._statePath).ListRecent();
        Assert.That(entries, Has.Count.EqualTo(2));
        Assert.That(entries.All(e => e.ViolationType == "SafeZoneAttack" && e.ActionTaken == "Blocked" && e.IpAddress == "203.0.113.42" && e.Account == "sz_user" && e.Character == "SafeHero"), Is.True);
        Assert.That(entries.Any(e => e.Details.Contains("Melee attack", StringComparison.Ordinal)), Is.True);
        Assert.That(entries.Any(e => e.Details.Contains("Skill #41", StringComparison.Ordinal)), Is.True);
    }

    /// <summary>Verifies safezone attempts are not written when LogSafeZoneAttempts or Enabled is false.</summary>
    [Test]
    public void RecordSafeZoneAttempt_IgnoresWhenDisabledOrLoggingOff()
    {
        var context = CreateSafeZoneGameContext();
        var player = new SafeZoneTestPlayer(context, "203.0.113.43")
        {
            Account = new HNMO.Persistence.BasicModel.Account { LoginName = "sz_off" },
        };
        var plugIn = new AntiCheatPlugIn
        {
            Configuration = new AntiCheatConfiguration
            {
                Enabled = true,
                LogSafeZoneAttempts = false,
                FileName = this._statePath,
            },
        };
        context.PlugInManager.RegisterPlugInAtPlugInPoint<IAttackSpeedCheckPlugIn>(plugIn);
        context.PlugInManager.ActivatePlugIn(typeof(AntiCheatPlugIn).GUID);

        AntiCheatPlugIn.RecordSafeZoneAttempt(player, null);
        Assert.That(AntiCheatAuditStore.Open(this._statePath).ListRecent(), Is.Empty);

        plugIn.Configuration.Enabled = false;
        plugIn.Configuration.LogSafeZoneAttempts = true;
        AntiCheatPlugIn.RecordSafeZoneAttempt(player, new Skill { Number = 1, Name = "Poison" });
        Assert.That(AntiCheatAuditStore.Open(this._statePath).ListRecent(), Is.Empty);
    }

    /// <summary>Verifies EvaluateAttack prunes expired strikes past StrikeWindowMinutes and honors check toggles.</summary>
    [Test]
    public void EvaluateAttack_PrunesExpiredStrikesAndRespectsCheckToggles()
    {
        var cfg = new AntiCheatConfiguration
        {
            Enabled = true,
            BaseMinAttackIntervalMs = 400,
            MinimumAttackIntervalFloorMs = 80,
            LatencyToleranceFactor = 0.75,
            StrikesBeforeDisconnect = 2,
            StrikeWindowMinutes = 5,
            EnableAttackFrequencyCheck = true,
            EnableHitHackAgilityCheck = true,
            HitHackMaxAgility = 30000,
        };

        var strikes = new List<DateTime>();
        var t0 = new DateTime(2026, 12, 20, 2, 0, 0, DateTimeKind.Utc);

        var first = AntiCheatEngine.EvaluateAttack(cfg, elapsedMs: 10, attackSpeedStat: 20, agilityStat: 500, strikes, t0);
        Assert.That(first.IsViolation && !first.OverThreshold, Is.True);

        // Advance beyond StrikeWindowMinutes (5m): first strike must prune so next strike is #1 again, not OverThreshold.
        var afterExpiry = AntiCheatEngine.EvaluateAttack(cfg, elapsedMs: 10, attackSpeedStat: 20, agilityStat: 500, strikes, t0.AddMinutes(6));
        Assert.That(afterExpiry.IsViolation, Is.True);
        Assert.That(afterExpiry.OverThreshold, Is.False);
        Assert.That(strikes, Has.Count.EqualTo(1));

        // Disabling attack-frequency check ignores sub-minimum elapsedMs.
        cfg.EnableAttackFrequencyCheck = false;
        var freqOff = AntiCheatEngine.EvaluateAttack(cfg, elapsedMs: 1, attackSpeedStat: 20, agilityStat: 500, strikes, t0.AddMinutes(6).AddSeconds(1));
        Assert.That(freqOff.IsViolation, Is.False);

        // Disabling agility cap check ignores agility > HitHackMaxAgility.
        cfg.EnableHitHackAgilityCheck = false;
        var agiOff = AntiCheatEngine.EvaluateAttack(cfg, elapsedMs: 500, attackSpeedStat: 20, agilityStat: 60000, strikes, t0.AddMinutes(6).AddSeconds(2));
        Assert.That(agiOff.IsViolation, Is.False);
    }

    /// <summary>Verifies BotLikeCooldownMinutes suppresses duplicate audit/GM alerts until cooldown expires, in EN and VI.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task BotLikeCooldown_SuppressesDuplicateAuditWithinCooldownAndFlagsAgainAfterAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.Account = new HNMO.Persistence.BasicModel.Account { LoginName = "bot_acc" };

        var gmEn = await PlayerTestHelper.CreatePlayerAsync(player.GameContext).ConfigureAwait(false);
        gmEn.SelectedCharacter!.CharacterStatus = CharacterStatus.GameMaster;
        gmEn.Culture = CultureInfo.GetCultureInfo("en-US");
        await player.GameContext.AddPlayerAsync(gmEn).ConfigureAwait(false);

        var gmVi = await PlayerTestHelper.CreatePlayerAsync(player.GameContext).ConfigureAwait(false);
        gmVi.SelectedCharacter!.CharacterStatus = CharacterStatus.GameMaster;
        gmVi.Culture = CultureInfo.GetCultureInfo("vi-VN");
        await player.GameContext.AddPlayerAsync(gmVi).ConfigureAwait(false);

        var enMessages = new List<string>();
        var viMessages = new List<string>();
        Mock.Get(gmEn.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!)
            .Setup(m => m.ShowMessageAsync(It.IsAny<string>(), MessageType.BlueNormal))
            .Callback<string, MessageType>((msg, _) => enMessages.Add(msg))
            .Returns(ValueTask.CompletedTask);
        Mock.Get(gmVi.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!)
            .Setup(m => m.ShowMessageAsync(It.IsAny<string>(), MessageType.BlueNormal))
            .Callback<string, MessageType>((msg, _) => viMessages.Add(msg))
            .Returns(ValueTask.CompletedTask);

        var clock = new FixedTimeProvider(new DateTimeOffset(2026, 12, 20, 3, 0, 0, TimeSpan.Zero));
        var plugIn = new AntiCheatPlugIn(clock)
        {
            Configuration = new AntiCheatConfiguration
            {
                Enabled = true,
                FileName = this._statePath,
                DetectBotLikePlay = true,
                BotLikeSampleWindow = 5,
                BotLikeMaxJitterMs = 2.0,
                BotLikeCooldownMinutes = 10,
                EnableAttackFrequencyCheck = false,
            },
        };

        for (var i = 0; i < 6; i++)
        {
            clock.Advance(TimeSpan.FromMilliseconds(500));
            await plugIn.AttackCheatCheckAsync(player, new SpeedHackCheckEventArgs()).ConfigureAwait(false);
        }

        Assert.That(AntiCheatAuditStore.Open(this._statePath).ListRecent().Count(e => e.ViolationType == "BotLikePlay"), Is.EqualTo(1));
        Assert.That(enMessages, Has.Count.EqualTo(1));
        Assert.That(viMessages, Has.Count.EqualTo(1));
        Assert.That(viMessages[0], Does.Contain("Chống gian lận"));

        // Still within 10m cooldown -> suppressed.
        clock.Advance(TimeSpan.FromMinutes(3));
        await plugIn.AttackCheatCheckAsync(player, new SpeedHackCheckEventArgs()).ConfigureAwait(false);
        Assert.That(AntiCheatAuditStore.Open(this._statePath).ListRecent().Count(e => e.ViolationType == "BotLikePlay"), Is.EqualTo(1));

        // Past cooldown -> flagged again.
        clock.Advance(TimeSpan.FromMinutes(8));
        for (var i = 0; i < 6; i++)
        {
            clock.Advance(TimeSpan.FromMilliseconds(500));
            await plugIn.AttackCheatCheckAsync(player, new SpeedHackCheckEventArgs()).ConfigureAwait(false);
        }

        Assert.That(AntiCheatAuditStore.Open(this._statePath).ListRecent().Count(e => e.ViolationType == "BotLikePlay"), Is.EqualTo(2));
        Assert.That(enMessages, Has.Count.EqualTo(2));
        Assert.That(viMessages, Has.Count.EqualTo(2));
    }

    /// <summary>Verifies AntiCheatAuditStore trims to maxEntries (clamped floor 10) and clears cleanly.</summary>
    [Test]
    public void AntiCheatAuditStore_CapsMaxEntriesAndClearsCleanly()
    {
        var store = AntiCheatAuditStore.Open(this._statePath);
        var baseTime = new DateTime(2026, 12, 20, 4, 0, 0, DateTimeKind.Utc);

        for (var i = 0; i < 15; i++)
        {
            store.Append(
                new AntiCheatViolationEntry
                {
                    OccurredAtUtc = baseTime.AddSeconds(i),
                    Account = "acc",
                    Character = $"Hero{i}",
                    ViolationType = "AttackRate",
                    ActionTaken = AntiCheatEngine.LoggedOnlyAction,
                },
                maxEntries: 10);
        }

        var entries = store.ListRecent();
        Assert.That(entries, Has.Count.EqualTo(10));
        Assert.That(entries[0].Character, Is.EqualTo("Hero14"));
        Assert.That(entries[^1].Character, Is.EqualTo("Hero5"));

        store.Clear();
        Assert.That(store.ListRecent(), Is.Empty);
    }

    /// <summary>Verifies LogOutByCheatDetectionHandlerPlugIn logs an error and initiates CloseGame logout.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task LogOutByCheatDetectionHandler_LogsErrorAndClosesGameSessionAsync()
    {
        var logs = new RecordingLoggerFactory();
        var context = CreateGameContextWithLogger(logs);
        var player = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        var handler = new LogOutByCheatDetectionHandlerPlugIn();

        await handler.HandlePacketAsync(player, new byte[] { 0xC3, 0x05, 0xF1, 0x03, 0x00 }).ConfigureAwait(false);

        Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.Finished));
        Assert.That(logs.Entries.Any(e => e.Level == LogLevel.Error && e.Message.Contains("detected cheat on client side", StringComparison.Ordinal)), Is.True);
        Mock.Get(player.ViewPlugIns.GetPlugIn<ILogoutPlugIn>()!)
            .Verify(v => v.LogoutAsync(LogoutType.CloseGame), Times.Once);
    }

    /// <summary>Verifies DuplicateItemsPlugIn.RefuseFrozenAsync refuses frozen serials in EN and VI and allows unfrozen items.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task DuplicateItems_RefuseFrozenAsync_SendsLocalizedEnViMessageAndAllowsUnfrozenAsync()
    {
        DuplicateItemsPlugIn.PausePeriodicRefresh = true;
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var frozenSerial = Guid.NewGuid();
        var otherSerial = Guid.NewGuid();

        var store = DuplicateItemsStore.Open(this._statePath);
        store.Mutate(data =>
        {
            DuplicateItemsEngine.Record(
                data,
                [
                    new DuplicateItemRow(frozenSerial, Guid.NewGuid(), Guid.NewGuid(), "inventory", "Char1", "acc1", "Jewel of Bless", 0),
                    new DuplicateItemRow(frozenSerial, Guid.NewGuid(), Guid.NewGuid(), "vault", "Char2", "acc2", "Jewel of Bless", 0),
                ],
                DateTime.UtcNow);
            return (true, true);
        });
        DuplicateItemsPlugIn.Refresh(this._statePath, freeze: true);

        var frozenItem = new HNMO.Persistence.BasicModel.Item { Serial = frozenSerial };
        var cleanItem = new HNMO.Persistence.BasicModel.Item { Serial = otherSerial };

        player.Culture = CultureInfo.GetCultureInfo("en-US");
        Assert.That(await DuplicateItemsPlugIn.RefuseFrozenAsync(player, frozenItem).ConfigureAwait(false), Is.True);
        Mock.Get(player.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!)
            .Verify(v => v.ShowMessageAsync(It.Is<string>(s => s.Contains("frozen", StringComparison.OrdinalIgnoreCase)), MessageType.BlueNormal), Times.Once);

        player.Culture = CultureInfo.GetCultureInfo("vi-VN");
        Assert.That(await DuplicateItemsPlugIn.RefuseFrozenAsync(player, frozenItem).ConfigureAwait(false), Is.True);
        Mock.Get(player.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!)
            .Verify(v => v.ShowMessageAsync(It.Is<string>(s => s.Contains("đóng băng", StringComparison.OrdinalIgnoreCase)), MessageType.BlueNormal), Times.Once);

        Assert.That(await DuplicateItemsPlugIn.RefuseFrozenAsync(player, cleanItem).ConfigureAwait(false), Is.False);
    }

    /// <summary>Verifies ItemRepairAction refuses repairing the pet slot without an opened NPC.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task ItemRepairAction_PetSlotWithoutOpenedNpc_RefusesRepairAsync()
    {
        var logs = new RecordingLoggerFactory();
        var context = CreateGameContextWithLogger(logs);
        var player = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        player.Money = 1_000_000;

        var petDef = new HNMO.Persistence.BasicModel.ItemDefinition
        {
            Group = 13,
            Number = 4,
            Width = 1,
            Height = 1,
            Durability = 255,
            ItemSlot = new HNMO.Persistence.BasicModel.ItemSlotType
            {
                ItemSlots = { InventoryConstants.PetSlot },
            },
        };
        context.Configuration.Items.Add(petDef);
        var pet = player.PersistenceContext.CreateNew<Item>();
        pet.Definition = petDef;
        pet.Durability = 100;
        await player.Inventory!.AddItemAsync(InventoryConstants.PetSlot, pet).ConfigureAwait(false);
        player.OpenedNpc = null;

        await new ItemRepairAction().RepairItemAsync(player, InventoryConstants.PetSlot).ConfigureAwait(false);

        Assert.That(pet.Durability, Is.EqualTo(100));
        Assert.That(player.Money, Is.EqualTo(1_000_000));
        Assert.That(logs.Entries.Any(e => e.Level == LogLevel.Warning && e.Message.Contains("Cheater Warning", StringComparison.Ordinal)), Is.True);
    }

    /// <summary>Verifies ItemStackAction refuses jewel combine and dismantle without talking to Lahap.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task ItemStackAction_WithoutOpenedLahapNpc_RefusesCombineAndDismantleAsync()
    {
        var logs = new RecordingLoggerFactory();
        var context = CreateGameContextWithLogger(logs);
        var player = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        var character = player.SelectedCharacter!;
        player.Money = 5_000_000;
        player.OpenedNpc = null;

        var action = new ItemStackAction();
        await action.StackItemsAsync(player, 0, 10).ConfigureAwait(false);
        await action.UnstackItemsAsync(player, 0, InventoryConstants.EquippableSlotsCount).ConfigureAwait(false);

        Assert.That(character.Inventory!.Money, Is.EqualTo(5_000_000));
        Assert.That(logs.Entries.Count(e => e.Level == LogLevel.Warning && e.Message.Contains("without talking to Lahap", StringComparison.Ordinal)), Is.EqualTo(2));
    }

    /// <summary>Verifies BuyRequestAction rejects slots below FirstStoreItemSlotIndex as InvalidShopSlot.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task BuyRequestAction_InvalidLowStoreSlot_ReturnsInvalidShopSlotAsync()
    {
        var logs = new RecordingLoggerFactory();
        var context = CreateGameContextWithLogger(logs);
        var seller = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        var buyer = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        await seller.AddObserverAsync(buyer).ConfigureAwait(false);
        seller.ShopStorage!.StoreOpen = true;
        buyer.Money = 1_000_000;

        await new BuyRequestAction().BuyItemAsync(buyer, seller, (byte)(InventoryConstants.FirstStoreItemSlotIndex - 1)).ConfigureAwait(false);

        Assert.That(buyer.Money, Is.EqualTo(1_000_000));
        Assert.That(logs.Entries.Any(e => e.Level == LogLevel.Warning && e.Message.Contains("Store Slot too low", StringComparison.Ordinal)), Is.True);
        Mock.Get(buyer.ViewPlugIns.GetPlugIn<IPlayerShopBuyRequestResultPlugIn>()!)
            .Verify(v => v.ShowResultAsync(seller, ItemBuyResult.InvalidShopSlot, null), Times.Once);
    }

    /// <summary>Verifies DeleteCharacterAction rejects deleting a character absent from the caller's account.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task DeleteCharacterAction_MissingCharacter_ReturnsUnsuccessfulAndLogsHackerWarningAsync()
    {
        var logs = new RecordingLoggerFactory();
        var context = CreateGameContextWithLogger(logs);
        var player = new SafeZoneTestPlayer(context, "127.0.0.1")
        {
            Account = new HNMO.Persistence.BasicModel.Account { LoginName = "dc_user" },
        };
        await player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false);

        await new DeleteCharacterAction().DeleteCharacterAsync(player, "NotMyChar", "1234").ConfigureAwait(false);

        Assert.That(logs.Entries.Any(e => e.Level == LogLevel.Error && e.Message.Contains("delete other players character", StringComparison.Ordinal)), Is.True);
        if (player.ViewPlugIns.GetPlugIn<IShowCharacterDeleteResponsePlugIn>() is { } view)
        {
            Mock.Get(view).Verify(v => v.ShowCharacterDeleteResponseAsync(CharacterDeleteResult.Unsuccessful), Times.Once);
        }
    }

    /// <summary>Verifies ChatMessageAction logs a spoof warning when non-whisper sender name differs from SelectedCharacter.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task ChatMessageAction_MismatchedSenderName_LogsSpoofWarningAsync()
    {
        var logs = new RecordingLoggerFactory();
        var context = CreateGameContextWithLogger(logs);
        var player = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);

        await new ChatMessageAction().ChatMessageAsync(player, "SpoofedName", "hi", whisper: false).ConfigureAwait(false);

        Assert.That(logs.Entries.Any(e => e.Level == LogLevel.Warning && e.Message.Contains("Charname in chat packet != charname", StringComparison.Ordinal)), Is.True);
    }

    private static IGameContext CreateSafeZoneGameContext()
    {
        var contextProvider = new InMemoryPersistenceContextProvider();
        var context = contextProvider.CreateNewContext();
        var gameConfig = context.CreateNew<HNMO.Persistence.BasicModel.GameConfiguration>();
        var mapDef = context.CreateNew<HNMO.Persistence.BasicModel.GameMapDefinition>();
        mapDef.Number = 0;
        mapDef.TerrainData = new byte[ushort.MaxValue + 3];
        mapDef.TerrainData[0x03 + (125 * 256) + 125] = 0x01; // Safezone tile
        gameConfig.Maps.Add(mapDef);
        gameConfig.MaximumPartySize = 5;
        gameConfig.RecoveryInterval = int.MaxValue;
        gameConfig.MaximumInventoryMoney = int.MaxValue;
        gameConfig.ItemDropDuration = TimeSpan.FromMinutes(1);

        var mapInitializer = new MapInitializer(gameConfig, new NullLogger<MapInitializer>(), NullDropGenerator.Instance, null);
        var plugInManager = new PlugInManager(null, new NullLoggerFactory(), null, null);
        var gameContext = new GameContext(gameConfig, contextProvider, mapInitializer, new NullLoggerFactory(), plugInManager, NullDropGenerator.Instance, new ConfigurationChangeMediator());
        mapInitializer.PlugInManager = gameContext.PlugInManager;
        mapInitializer.PathFinderPool = gameContext.PathFinderPool;
        return gameContext;
    }

    private static IGameContext CreateGameContextWithLogger(ILoggerFactory loggerFactory)
    {
        var contextProvider = new InMemoryPersistenceContextProvider();
        var context = contextProvider.CreateNewContext();
        var gameConfig = context.CreateNew<HNMO.Persistence.BasicModel.GameConfiguration>();
        var mapDef = context.CreateNew<HNMO.Persistence.BasicModel.GameMapDefinition>();
        mapDef.Number = 0;
        mapDef.TerrainData = new byte[ushort.MaxValue + 3];
        gameConfig.Maps.Add(mapDef);
        gameConfig.MaximumPartySize = 5;
        gameConfig.RecoveryInterval = int.MaxValue;
        gameConfig.MaximumInventoryMoney = int.MaxValue;
        gameConfig.ItemDropDuration = TimeSpan.FromMinutes(1);

        var mapInitializer = new MapInitializer(gameConfig, loggerFactory.CreateLogger<MapInitializer>(), NullDropGenerator.Instance, null);
        var plugInManager = new PlugInManager(null, loggerFactory, null, null);
        var gameContext = new GameContext(gameConfig, contextProvider, mapInitializer, loggerFactory, plugInManager, NullDropGenerator.Instance, new ConfigurationChangeMediator());
        mapInitializer.PlugInManager = gameContext.PlugInManager;
        mapInitializer.PathFinderPool = gameContext.PathFinderPool;
        return gameContext;
    }

    private sealed class SafeZoneTestPlayer(IGameContext gameContext, string ipAddress)
        : Player(gameContext), IHasIpAddress
    {
        public string? IpAddress { get; } = ipAddress;

        protected override ICustomPlugInContainer<IViewPlugIn> CreateViewPlugInContainer() => new MockViewPlugInContainer();
    }

    private sealed class FixedTimeProvider(DateTimeOffset startUtc) : TimeProvider
    {
        private DateTimeOffset _utcNow = startUtc;

        public override DateTimeOffset GetUtcNow() => this._utcNow;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => this._utcNow.UtcTicks;

        public void Advance(TimeSpan delta) => this._utcNow = this._utcNow.Add(delta);
    }

    private sealed class RecordingLoggerFactory : ILoggerFactory
    {
        public ConcurrentQueue<(LogLevel Level, string Message)> Entries { get; } = new();

        public void AddProvider(ILoggerProvider provider)
        {
        }

        public ILogger CreateLogger(string categoryName) => new RecordingLogger(this.Entries);

        public void Dispose()
        {
        }

        private sealed class RecordingLogger(ConcurrentQueue<(LogLevel Level, string Message)> entries) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                entries.Enqueue((logLevel, formatter(state, exception)));
            }
        }
    }
}
