// <copyright file="MuHelperTurnOffTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Reflection;
using System.Threading;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.MuHelper;
using HNMO.GameLogic.PlayerActions.MuHelper;
using HNMO.GameLogic.Views.MuHelper;
using Moq;

/// <summary>
/// Tests for the helper when the host changes its settings while the players use it.
/// </summary>
[TestFixture]
public class MuHelperTurnOffTests
{
    /// <summary>
    /// A player can stop the running helper after the host turned the feature off, but can't start it again.
    /// </summary>
    [Test]
    public async ValueTask RunningHelperCanBeStoppedWhenTheFeatureIsOffAsync()
    {
        var (player, plugIn) = await CreatePlayerAsync(new MuHelperConfiguration { MinLevel = 0, CostPerStage = new List<int> { 1 } }).ConfigureAwait(false);
        var action = new ChangeMuHelperStateAction();
        await action.ChangeHelperStateAsync(player, MuHelperStatus.Enabled).ConfigureAwait(false);
        Assert.That(IsRunning(player), Is.True);

        plugIn.Configuration = new MuHelperConfiguration { Enabled = false, MinLevel = 0 };
        await action.ChangeHelperStateAsync(player, MuHelperStatus.Disabled).ConfigureAwait(false);

        Assert.That(IsRunning(player), Is.False);
        Mock.Get(player.ViewPlugIns.GetPlugIn<IMuHelperStatusUpdatePlugIn>()!).Verify(view => view.StopAsync(), Times.Once);

        await action.ChangeHelperStateAsync(player, MuHelperStatus.Enabled).ConfigureAwait(false);
        Assert.That(IsRunning(player), Is.False);
    }

    /// <summary>
    /// When the host turns the feature off, the running helper stops at the next payment, without taking it.
    /// </summary>
    [Test]
    public async ValueTask RunningHelperStopsWithoutPaymentWhenTheFeatureIsOffAsync()
    {
        var (player, plugIn) = await CreatePlayerAsync(new MuHelperConfiguration { MinLevel = 0, CostPerStage = new List<int> { 1 }, PayInterval = TimeSpan.FromSeconds(1) }).ConfigureAwait(false);
        var clock = new PaymentClock();
        player.MuHelper.Clock = clock;
        Assert.That(await player.MuHelper.TryStartAsync().ConfigureAwait(false), Is.True);
        var moneyAfterStart = player.Money;

        plugIn.Configuration = new MuHelperConfiguration { Enabled = false };
        clock.Tick();

        await WaitUntilStoppedAsync(player).ConfigureAwait(false);
        Assert.That(player.Money, Is.EqualTo(moneyAfterStart));
    }

    /// <summary>
    /// A helper which can't be paid any more ends completely, so that the player can start it again.
    /// </summary>
    [Test]
    public async ValueTask HelperEndsWhenTheMoneyRunsOutAsync()
    {
        var (player, _) = await CreatePlayerAsync(new MuHelperConfiguration { MinLevel = 0, CostPerStage = new List<int> { 1 } }).ConfigureAwait(false);
        var clock = new PaymentClock();
        player.MuHelper.Clock = clock;
        Assert.That(await player.MuHelper.TryStartAsync().ConfigureAwait(false), Is.True);
        player.Money = 0;
        clock.Tick();

        await WaitUntilStoppedAsync(player).ConfigureAwait(false);

        player.Money = 1000;
        Assert.That(await player.MuHelper.TryStartAsync().ConfigureAwait(false), Is.True);
        await player.MuHelper.StopAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
    }

    /// <summary>
    /// A helper which costs nothing keeps running over the payments.
    /// </summary>
    [Test]
    public async ValueTask FreeHelperKeepsRunningAsync()
    {
        var (player, plugIn) = await CreatePlayerAsync(new MuHelperConfiguration { MinLevel = 0, CostPerStage = new List<int> { 0 } }).ConfigureAwait(false);
        var clock = new PaymentClock();
        player.MuHelper.Clock = clock;
        Assert.That(await player.MuHelper.TryStartAsync().ConfigureAwait(false), Is.True);
        clock.Tick();
        await Task.Delay(300).ConfigureAwait(false);
        Assert.That(IsRunning(player), Is.True);

        // The loop still works: it sees the change at the next payment.
        plugIn.Configuration = new MuHelperConfiguration { Enabled = false };
        clock.Tick();
        await WaitUntilStoppedAsync(player).ConfigureAwait(false);
        Assert.That(player.Money, Is.EqualTo(1000));
    }

    /// <summary>
    /// The current settings count at the start, also when the helper of the player was created before the change.
    /// </summary>
    [Test]
    public async ValueTask StartUsesTheCurrentSettingsAsync()
    {
        var (player, plugIn) = await CreatePlayerAsync(new MuHelperConfiguration { MinLevel = 0, CostPerStage = new List<int> { 1 } }).ConfigureAwait(false);
        var helper = player.MuHelper;
        var money = player.Money;

        plugIn.Configuration = new MuHelperConfiguration { MinLevel = 0, CostPerStage = new List<int> { 5 } };
        Assert.That(await helper.TryStartAsync().ConfigureAwait(false), Is.True);

        Assert.That(player.Money, Is.EqualTo(money - (5 * player.Level)));
        await helper.StopAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// While a trade or crafting dialog is open, no fee is taken and the helper goes on; afterwards the fee is taken again.
    /// </summary>
    [Test]
    public async ValueTask TheFeeWaitsWhileTheMoneyHasABackupAsync()
    {
        var (player, _) = await CreatePlayerAsync(new MuHelperConfiguration { MinLevel = 0, CostPerStage = new List<int> { 1 }, PayInterval = TimeSpan.FromMilliseconds(100) }).ConfigureAwait(false);
        Assert.That(await player.MuHelper.TryStartAsync().ConfigureAwait(false), Is.True);
        await player.RunPersistenceExclusiveAsync(() =>
        {
            player.BackupInventory = new BackupItemStorage(player.Inventory!.ItemStorage);
            return ValueTask.CompletedTask;
        }).ConfigureAwait(false);
        var money = player.Money;

        await Task.Delay(600).ConfigureAwait(false);
        Assert.That(player.Money, Is.EqualTo(money));
        Assert.That(IsRunning(player), Is.True);

        player.BackupInventory = null;
        Assert.That(() => player.Money, Is.LessThan(money).After(10_000, 50));
        await player.MuHelper.StopAsync().ConfigureAwait(false);
        Assert.That(IsRunning(player), Is.False);
    }

    /// <summary>The helper can't be started while a trade or crafting dialog is open.</summary>
    [Test]
    public async ValueTask TheHelperDoesNotStartWhileTheMoneyHasABackupAsync()
    {
        var (player, _) = await CreatePlayerAsync(new MuHelperConfiguration { MinLevel = 0, CostPerStage = new List<int> { 1 } }).ConfigureAwait(false);
        var money = player.Money;
        player.BackupInventory = new BackupItemStorage(player.Inventory!.ItemStorage);

        Assert.That(await player.MuHelper.TryStartAsync().ConfigureAwait(false), Is.False);
        Assert.That(player.Money, Is.EqualTo(money));
    }

    /// <summary>A change of the settings right after the start doesn't change the interval of the running helper.</summary>
    [Test]
    public async ValueTask TheIntervalOfTheStartCountsAsync()
    {
        for (var i = 0; i < 20; i++)
        {
            var (player, plugIn) = await CreatePlayerAsync(new MuHelperConfiguration { MinLevel = 0, CostPerStage = new List<int> { 1 }, PayInterval = TimeSpan.FromMilliseconds(50) }).ConfigureAwait(false);
            Assert.That(await player.MuHelper.TryStartAsync().ConfigureAwait(false), Is.True);
            plugIn.Configuration = new MuHelperConfiguration { Enabled = false, PayInterval = TimeSpan.FromHours(1) };

            Assert.That(() => IsRunning(player), Is.False.After(5_000, 20));
        }
    }

    /// <summary>A helper which became free goes on.</summary>
    [Test]
    public async ValueTask AFreeHelperGoesOnAsync()
    {
        var (player, _) = await CreatePlayerAsync(new MuHelperConfiguration { MinLevel = 0, CostPerStage = new List<int> { 0 }, PayInterval = TimeSpan.FromMilliseconds(50) }).ConfigureAwait(false);
        Assert.That(await player.MuHelper.TryStartAsync().ConfigureAwait(false), Is.True);

        await Task.Delay(500).ConfigureAwait(false);
        Assert.That(IsRunning(player), Is.True);
        Assert.That(player.Money, Is.EqualTo(1000));
        await player.MuHelper.StopAsync().ConfigureAwait(false);
    }

    /// <summary>A helper whose fee can't be paid any more stops and tells the client.</summary>
    [Test]
    public async ValueTask TheHelperStopsWhenTheFeeCannotBePaidAsync()
    {
        var (player, _) = await CreatePlayerAsync(new MuHelperConfiguration { MinLevel = 0, CostPerStage = new List<int> { 1 }, PayInterval = TimeSpan.FromMilliseconds(100) }).ConfigureAwait(false);
        Assert.That(await player.MuHelper.TryStartAsync().ConfigureAwait(false), Is.True);
        player.Money = 0;

        Assert.That(() => IsRunning(player), Is.False.After(5_000, 50));
        Mock.Get(player.ViewPlugIns.GetPlugIn<IMuHelperStatusUpdatePlugIn>()!).Verify(view => view.StopAsync(), Times.Once);
    }

    /// <summary>
    /// The helper is started and stopped by requests which hold the player's lock: the running helper waits for that lock
    /// like anyone else, and a stop doesn't wait for a payment which waits for the lock.
    /// </summary>
    [Test]
    public async ValueTask TheFeeRespectsTheLockOfThePlayerAsync()
    {
        var (player, _) = await CreatePlayerAsync(new MuHelperConfiguration { MinLevel = 0, CostPerStage = new List<int> { 1 }, PayInterval = TimeSpan.FromMilliseconds(100) }).ConfigureAwait(false);
        await player.RunPersistenceExclusiveAsync(async () =>
        {
            Assert.That(await player.MuHelper.TryStartAsync().ConfigureAwait(false), Is.True);
            var money = player.Money;
            await Task.Delay(500).ConfigureAwait(false);
            Assert.That(player.Money, Is.EqualTo(money), "the lock is held");
            await player.MuHelper.StopAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        }).ConfigureAwait(false);
        Assert.That(IsRunning(player), Is.False);
    }

    /// <summary>Row 132: ZenPerMinute charges via TryRemoveMoney and stops with one chat line when money runs out.</summary>
    [Test]
    public async ValueTask ZenPerMinute_ChargesAndStopsWithChatLineWhenOutOfMoneyAsync()
    {
        MuHelper.ResetDailyUsageForTests();
        var config = new MuHelperConfiguration
        {
            MinLevel = 0,
            CostPerStage = [],
            PayInterval = TimeSpan.FromMinutes(1),
            ZenPerMinute = 200,
        };
        var (player, _) = await CreatePlayerAsync(config).ConfigureAwait(false);
        player.Money = 350;
        var clock = new PaymentClock();
        player.MuHelper.Clock = clock;

        Assert.That(await player.MuHelper.TryStartAsync().ConfigureAwait(false), Is.True);
        Assert.That(player.Money, Is.EqualTo(150));

        clock.Tick();
        await WaitUntilStoppedAsync(player).ConfigureAwait(false);
        Assert.That(player.Money, Is.EqualTo(150));

        Mock.Get(player.ViewPlugIns.GetPlugIn<HNMO.GameLogic.Views.IShowMessagePlugIn>()!)
            .Verify(v => v.ShowMessageAsync(It.Is<string>(m => m.Contains("not enough Zen", StringComparison.OrdinalIgnoreCase)), HNMO.Interfaces.MessageType.BlueNormal), Times.Once);
    }

    /// <summary>Row 132: DailyHoursLimit stops with a chat line when reached and refuses restart on the same day.</summary>
    [Test]
    public async ValueTask DailyHoursLimit_StopsAndRefusesRestartSameDayAsync()
    {
        MuHelper.ResetDailyUsageForTests();
        var config = new MuHelperConfiguration
        {
            MinLevel = 0,
            CostPerStage = [0],
            PayInterval = TimeSpan.FromMinutes(30),
            DailyHoursLimit = 1.0,
        };
        var (player, _) = await CreatePlayerAsync(config).ConfigureAwait(false);
        var clock = new PaymentClock();
        player.MuHelper.Clock = clock;

        Assert.That(await player.MuHelper.TryStartAsync().ConfigureAwait(false), Is.True);
        clock.Advance(TimeSpan.FromMinutes(30));
        clock.Tick();
        await Task.Delay(100).ConfigureAwait(false);
        Assert.That(IsRunning(player), Is.True);

        clock.Advance(TimeSpan.FromMinutes(30));
        clock.Tick();
        await WaitUntilStoppedAsync(player).ConfigureAwait(false);

        Assert.That(await player.MuHelper.TryStartAsync().ConfigureAwait(false), Is.False);
        Mock.Get(player.ViewPlugIns.GetPlugIn<HNMO.GameLogic.Views.IShowMessagePlugIn>()!)
            .Verify(v => v.ShowMessageAsync(It.Is<string>(m => m.Contains("time limit", StringComparison.OrdinalIgnoreCase)), HNMO.Interfaces.MessageType.BlueNormal), Times.Exactly(2));
    }

    /// <summary>Row 132: AllowedMapNumbers blocks disallowed maps at start and stops if the character moves to one.</summary>
    [Test]
    public async ValueTask AllowedMapNumbers_BlocksDisallowedMapAtStartAndStopsOnTickAsync()
    {
        MuHelper.ResetDailyUsageForTests();
        var config = new MuHelperConfiguration
        {
            MinLevel = 0,
            CostPerStage = [0],
            PayInterval = TimeSpan.FromMinutes(1),
            AllowedMapNumbers = [2],
        };
        var (player, _) = await CreatePlayerAsync(config).ConfigureAwait(false);
        var clock = new PaymentClock();
        player.MuHelper.Clock = clock;

        // Player starts on map 0 (Lorencia), which is not in [2].
        Assert.That(await player.MuHelper.TryStartAsync().ConfigureAwait(false), Is.False);

        // Allow map 0, start, then disallow map 0 to simulate moving onto a disallowed map.
        config.AllowedMapNumbers = [0];
        Assert.That(await player.MuHelper.TryStartAsync().ConfigureAwait(false), Is.True);

        config.AllowedMapNumbers = [2];
        clock.Tick();
        await WaitUntilStoppedAsync(player).ConfigureAwait(false);

        Mock.Get(player.ViewPlugIns.GetPlugIn<HNMO.GameLogic.Views.IShowMessagePlugIn>()!)
            .Verify(v => v.ShowMessageAsync(It.Is<string>(m => m.Contains("map", StringComparison.OrdinalIgnoreCase)), HNMO.Interfaces.MessageType.BlueNormal), Times.Exactly(2));
    }

    /// <summary>Row 132 (1): StopAsync records elapsed usage so 3 x 4m sessions hit a 12m (0.2h) daily limit.</summary>
    [Test]
    public async ValueTask DailyUsage_RecordedOnStop_ThreeFourMinuteSessionsHitTwelveMinuteLimitAsync()
    {
        MuHelper.ResetDailyUsageForTests();
        var config = new MuHelperConfiguration
        {
            MinLevel = 0,
            CostPerStage = [0],
            PayInterval = TimeSpan.FromMinutes(30),
            DailyHoursLimit = 0.2, // 12 minutes
        };
        var (player, _) = await CreatePlayerAsync(config).ConfigureAwait(false);
        var clock = new PaymentClock();
        player.MuHelper.Clock = clock;

        for (var i = 0; i < 3; i++)
        {
            Assert.That(await player.MuHelper.TryStartAsync().ConfigureAwait(false), Is.True, $"Session {i + 1} should start.");
            clock.Advance(TimeSpan.FromMinutes(4));
            await player.MuHelper.StopAsync().ConfigureAwait(false);
        }

        Assert.That(await player.MuHelper.TryStartAsync().ConfigureAwait(false), Is.False, "4th start should be blocked after 3 x 4m = 12m.");
        Mock.Get(player.ViewPlugIns.GetPlugIn<HNMO.GameLogic.Views.IShowMessagePlugIn>()!)
            .Verify(v => v.ShowMessageAsync(It.Is<string>(m => m.Contains("time limit", StringComparison.OrdinalIgnoreCase)), HNMO.Interfaces.MessageType.BlueNormal), Times.Once);
    }

    /// <summary>Row 132 (2): Daily usage persists in the character state row and drops rows older than yesterday.</summary>
    [Test]
    public async ValueTask DailyUsage_PersistsToStateRow_AndPrunesOlderThanYesterdayAsync()
    {
        MuHelper.ResetDailyUsageForTests();
        var config = new MuHelperConfiguration
        {
            MinLevel = 0,
            CostPerStage = [0],
            PayInterval = TimeSpan.FromMinutes(30),
            DailyHoursLimit = 0.2, // 12 minutes
        };
        var (player, _) = await CreatePlayerAsync(config).ConfigureAwait(false);
        player.SelectedCharacter!.Id = Guid.NewGuid();
        var clock = new PaymentClock();
        player.MuHelper.Clock = clock;

        var backend = HNMO.Persistence.HnmoPlayerStateRowStoreRegistry.GetBackend(MuHelperDailyUsageTracker.DefaultStateKey);
        var staleScope = $"{HNMO.Interfaces.HnmoSeasonInstance.Current}:{player.SelectedCharacter.Id:N}|2026-11-28";
        var yesterdayScope = $"{HNMO.Interfaces.HnmoSeasonInstance.Current}:{player.SelectedCharacter.Id:N}|2026-11-30";
        backend.UpsertBatch(
            [
                new HNMO.Persistence.HnmoFeatureRow(MuHelperDailyUsageTracker.DailyUsageFeatureKey, staleScope, "{\"usedTicks\":100}", DateTime.UtcNow),
                new HNMO.Persistence.HnmoFeatureRow(MuHelperDailyUsageTracker.DailyUsageFeatureKey, yesterdayScope, "{\"usedTicks\":100}", DateTime.UtcNow),
            ],
            []);

        Assert.That(await player.MuHelper.TryStartAsync().ConfigureAwait(false), Is.True);
        clock.Advance(TimeSpan.FromMinutes(12));
        await player.MuHelper.StopAsync().ConfigureAwait(false);

        var rows = backend.LoadAll(MuHelperDailyUsageTracker.DailyUsageFeatureKey).Select(r => r.ScopeId).ToList();
        Assert.That(rows, Does.Not.Contain(staleScope), "Rows older than yesterday must be pruned.");
        Assert.That(rows, Does.Contain(yesterdayScope), "Yesterday's row must be kept.");

        // Clear in-memory cache and verify the limit is still enforced from the persisted state row.
        MuHelper.ResetDailyUsageForTests();
        Assert.That(await player.MuHelper.TryStartAsync().ConfigureAwait(false), Is.False);
    }

    /// <summary>Verifies the one-time Classic Auto Play migration runs at server start across all combinations, including inactive+Enabled, Hub closed, and idempotent second start.</summary>
    [TestCase(false, false, false, false)]
    [TestCase(false, false, true, true)]
    [TestCase(true, true, false, true)]
    [TestCase(true, true, true, true)]
    [TestCase(false, true, true, true)]
    [TestCase(false, true, false, false)]
    public async ValueTask ClassicAutoPlayStartMigration_HandlesAllCombinationsAndSecondStartAsync(
        bool initialActive,
        bool initialEnabled,
        bool legacyQuirksOn,
        bool expectedOn)
    {
        var tempDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"hnmo-c97-mig-{Guid.NewGuid():N}");
        System.IO.Directory.CreateDirectory(tempDir);
        var quirksPath = System.IO.Path.Combine(tempDir, "quirks-and-fun.json");
        try
        {
            var initialDoc = new HNMO.GameLogic.LiveReload.QuirksAndFunPersistedDocument();
            initialDoc.ClassicQuirks.ClassicAllowMuHelperAutoPlay = legacyQuirksOn;
            initialDoc.ClassicQuirks.ClassicAutoPlayMigrated = false;
            System.IO.File.WriteAllText(quirksPath, System.Text.Json.JsonSerializer.Serialize(initialDoc));

            var gameConfig = new HNMO.DataModel.Configuration.GameConfiguration();
            var row = gameConfig.CreateNew<HNMO.PlugIns.PlugInConfiguration>();
            row.TypeId = typeof(MuHelperFeaturePlugIn).GUID;
            row.IsActive = initialActive;
            row.CustomConfiguration = System.Text.Json.JsonSerializer.Serialize(new MuHelperConfiguration { Enabled = initialEnabled });
            gameConfig.PlugInConfigurations.Add(row);

            var persistCalls = 0;
            // Note: Hub quirks gate is not consulted (simulates quirks closed by Hub).
            var migrated = await HNMO.GameLogic.LiveReload.QuirksAndFunSettingsStore.TryMigrateClassicAutoPlayAtStartAsync(
                gameConfig,
                persistRowAsync: _ =>
                {
                    persistCalls++;
                    return ValueTask.FromResult(true);
                },
                quirksFilePath: quirksPath,
                isClassicOverride: true).ConfigureAwait(false);

            Assert.That(migrated, Is.True);
            var afterCfg = System.Text.Json.JsonSerializer.Deserialize<MuHelperConfiguration>(row.CustomConfiguration!)!;
            Assert.That(row.IsActive && afterCfg.Enabled, Is.EqualTo(expectedOn));
            if (expectedOn && (!initialActive || !initialEnabled))
            {
                Assert.That(persistCalls, Is.EqualTo(1));
                Assert.That(row.IsActive, Is.True);
                Assert.That(afterCfg.Enabled, Is.True);
            }

            var savedDoc = HNMO.GameLogic.LiveReload.QuirksAndFunSettingsStore.Load(quirksPath);
            Assert.That(savedDoc.ClassicQuirks.ClassicAutoPlayMigrated, Is.True);
            Assert.That(savedDoc.ClassicQuirks.ClassicAllowMuHelperAutoPlay, Is.False);

            // Host turns Auto Play OFF, then a second server start runs — must stay OFF.
            row.IsActive = false;
            afterCfg.Enabled = false;
            row.CustomConfiguration = System.Text.Json.JsonSerializer.Serialize(afterCfg);
            var secondRun = await HNMO.GameLogic.LiveReload.QuirksAndFunSettingsStore.TryMigrateClassicAutoPlayAtStartAsync(
                gameConfig,
                quirksFilePath: quirksPath,
                isClassicOverride: true).ConfigureAwait(false);
            Assert.That(secondRun, Is.False);
            Assert.That(row.IsActive, Is.False);
        }
        finally
        {
            if (System.IO.Directory.Exists(tempDir))
            {
                System.IO.Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    /// <summary>Verifies an unreadable/corrupt quirks-and-fun.json is never overwritten by the startup migration.</summary>
    [Test]
    public async ValueTask ClassicAutoPlayStartMigration_DoesNotOverwriteUnreadableQuirksFileAsync()
    {
        var tempDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"hnmo-c97-corrupt-{Guid.NewGuid():N}");
        System.IO.Directory.CreateDirectory(tempDir);
        var quirksPath = System.IO.Path.Combine(tempDir, "quirks-and-fun.json");
        try
        {
            const string corruptContent = "{ not valid json !!!";
            System.IO.File.WriteAllText(quirksPath, corruptContent);
            var gameConfig = new HNMO.DataModel.Configuration.GameConfiguration();

            var migrated = await HNMO.GameLogic.LiveReload.QuirksAndFunSettingsStore.TryMigrateClassicAutoPlayAtStartAsync(
                gameConfig,
                quirksFilePath: quirksPath,
                isClassicOverride: true).ConfigureAwait(false);

            Assert.That(migrated, Is.False);
            Assert.That(System.IO.File.ReadAllText(quirksPath), Is.EqualTo(corruptContent));
        }
        finally
        {
            if (System.IO.Directory.Exists(tempDir))
            {
                System.IO.Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    /// <summary>Classic Auto Play follows /autoplay alone: when MuHelperConfiguration.Enabled is false, legacy ClassicAllowMuHelperAutoPlay no longer starts it.</summary>
    [Test]
    public async ValueTask ClassicAllowMuHelperAutoPlay_AloneDoesNotEnableAutoPlayWhenDisabledAsync()
    {
        MuHelper.ResetDailyUsageForTests();
        var wasClassic = HNMO.GameLogic.PlugIns.ClassicRules.ActiveOverride;
        var prevHostConfig = HNMO.GameLogic.Classic.ClassicQuirksEvaluator.HostConfigOverride;
        try
        {
            HNMO.GameLogic.PlugIns.ClassicRules.ActiveOverride = true;
            HNMO.GameLogic.Classic.ClassicQuirksEvaluator.HostConfigOverride = new HNMO.GameLogic.Classic.ClassicQuirksConfig
            {
                ClassicAllowMuHelperAutoPlay = true,
            };

            var config = new MuHelperConfiguration
            {
                Enabled = false,
                MinLevel = 0,
                CostPerStage = [0],
                PayInterval = TimeSpan.FromMinutes(1),
            };
            var (player, _) = await CreatePlayerAsync(config).ConfigureAwait(false);
            Assert.That(await player.MuHelper.TryStartAsync().ConfigureAwait(false), Is.False, "OFF on /autoplay must stay OFF on Classic even when legacy ClassicQuirks flag is true.");
        }
        finally
        {
            HNMO.GameLogic.PlugIns.ClassicRules.ActiveOverride = wasClassic;
            HNMO.GameLogic.Classic.ClassicQuirksEvaluator.HostConfigOverride = prevHostConfig;
        }
    }

    /// <summary>Row 132 (3): ZenPerMinute costs bots nothing in ZenConsumptionHandler.</summary>
    [Test]
    public async ValueTask ZenConsumptionHandler_BotExemptFromZenPerMinuteAsync()
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var plugIn = gameContext.FeaturePlugIns.GetPlugIn<MuHelperFeaturePlugIn>()!;
        plugIn.Configuration = new MuHelperConfiguration
        {
            CostPerStage = [0],
            PayInterval = TimeSpan.FromMinutes(1),
            ZenPerMinute = 500,
        };

        var template = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        template.Account!.IsBot = true;
        var bot = new HNMO.GameLogic.Offline.OfflinePlayer(gameContext)
        {
            Account = template.Account,
            StartTimestamp = DateTime.UtcNow.AddMinutes(-5),
        };
        await bot.SetSelectedCharacterAsync(template.SelectedCharacter!).ConfigureAwait(false);
        bot.Money = 1000;

        var handler = new HNMO.GameLogic.Offline.ZenConsumptionHandler(bot);
        Assert.That(await handler.DeductZenAsync().ConfigureAwait(false), Is.True);
        Assert.That(bot.Money, Is.EqualTo(1000));
    }

    /// <summary>Row 132 (3): OfflinePlayerMuHelper enforces map + daily limit on real players, never on bots.</summary>
    [Test]
    public async ValueTask OfflinePlayerMuHelper_RealPlayerRespectsMapAndDailyLimit_BotExemptAsync()
    {
        MuHelper.ResetDailyUsageForTests();
        var gameContext = GameContextTestHelper.CreateGameContext();
        var plugIn = gameContext.FeaturePlugIns.GetPlugIn<MuHelperFeaturePlugIn>()!;
        plugIn.Configuration = new MuHelperConfiguration
        {
            CostPerStage = [0],
            PayInterval = TimeSpan.FromMinutes(1),
            AllowedMapNumbers = [2], // Player starts on map 0 (Lorencia) -> disallowed for real players
            DailyHoursLimit = 0.1,
        };

        var realTemplate = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        realTemplate.Account!.IsBot = false;
        var realOffline = new HNMO.GameLogic.Offline.OfflinePlayer(gameContext)
        {
            Account = realTemplate.Account,
        };
        await realOffline.SetSelectedCharacterAsync(realTemplate.SelectedCharacter!).ConfigureAwait(false);
        await using var realHelper = new HNMO.GameLogic.Offline.OfflinePlayerMuHelper(realOffline);
        realHelper.Start();
        Assert.That(realOffline.LiveSessionTracker.StopReason, Is.EqualTo(HNMO.GameLogic.Offline.LiveStopReason.Unavailable));

        var botTemplate = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        botTemplate.Account!.IsBot = true;
        var botOffline = new HNMO.GameLogic.Offline.OfflinePlayer(gameContext)
        {
            Account = botTemplate.Account,
        };
        await botOffline.SetSelectedCharacterAsync(botTemplate.SelectedCharacter!).ConfigureAwait(false);
        await using var botHelper = new HNMO.GameLogic.Offline.OfflinePlayerMuHelper(botOffline);
        botHelper.Start();
        Assert.That(botOffline.LiveSessionTracker.StopReason, Is.Null, "Bots must not be stopped by AllowedMapNumbers or DailyHoursLimit.");
    }

    /// <summary>Row 132 (1-3, 5): 10 minutes of 500ms ticks produce at most 11 writes, 0 when unlimited, and survive restart.</summary>
    [Test]
    public async ValueTask DailyUsage_TenMinutesOf500MsTicks_ThrottlesWritesAndSkipsStoreWhenUnlimitedAsync()
    {
        MuHelper.ResetDailyUsageForTests();
        var (player, _) = await CreatePlayerAsync(new MuHelperConfiguration()).ConfigureAwait(false);
        player.SelectedCharacter!.Id = Guid.NewGuid();
        var stateKey = $"test-counting-{Guid.NewGuid():N}";
        var counting = new CountingRowBackend();
        HNMO.Persistence.HnmoPlayerStateRowStoreRegistry.RegisterBackend(stateKey, counting);

        // 1) With a 1-hour limit: 10 minutes of 500 ms ticks (1,200 ticks) -> <= 11 writes, <= 2 LoadAll calls.
        var t = new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);
        var lastUsageUtc = t;
        for (var i = 0; i < 1200; i++)
        {
            t = t.AddMilliseconds(500);
            Assert.That(
                MuHelperDailyUsageTracker.RecordAndCheckExceeded(player, TimeZoneInfo.Utc, 1.0, ref lastUsageUtc, t, stateFilePath: stateKey),
                Is.False);
        }

        Assert.That(counting.UpsertCalls, Is.InRange(1, 11), "Writes must be throttled to at most once per minute.");
        Assert.That(counting.LoadAllCalls, Is.LessThanOrEqualTo(2), "Pruning LoadAll must run at most once per day change.");

        // Simulated restart: clear in-memory cache and verify persisted usage is within 1 minute of 10m.
        MuHelper.ResetDailyUsageForTests();
        var reloaded = MuHelperDailyUsageTracker.GetDailyUsage(player, TimeZoneInfo.Utc, t, dailyHoursLimit: 1.0, stateFilePath: stateKey);
        Assert.That(reloaded, Is.GreaterThanOrEqualTo(TimeSpan.FromMinutes(9)));
        Assert.That(reloaded, Is.LessThanOrEqualTo(TimeSpan.FromMinutes(10)));

        // 2) With DailyHoursLimit = 0: 10 minutes of 500 ms ticks -> 0 store calls.
        counting.ResetCounts();
        lastUsageUtc = t;
        for (var i = 0; i < 1200; i++)
        {
            t = t.AddMilliseconds(500);
            Assert.That(
                MuHelperDailyUsageTracker.RecordAndCheckExceeded(player, TimeZoneInfo.Utc, 0, ref lastUsageUtc, t, stateFilePath: stateKey),
                Is.False);
        }

        MuHelperDailyUsageTracker.FlushUsage(player, TimeZoneInfo.Utc, 0, ref lastUsageUtc, t, stateFilePath: stateKey);
        Assert.That(counting.UpsertCalls, Is.Zero, "Unlimited mode must perform zero UpsertBatch calls.");
        Assert.That(counting.LoadAllCalls, Is.Zero, "Unlimited mode must perform zero LoadAll calls.");
    }

    /// <summary>Row 132 (4): A day change between two ticks attributes pre-midnight time to the old day.</summary>
    [Test]
    public async ValueTask DailyUsage_DayChangeBetweenTicks_SplitsTimeAcrossMidnightAsync()
    {
        MuHelper.ResetDailyUsageForTests();
        var (player, _) = await CreatePlayerAsync(new MuHelperConfiguration()).ConfigureAwait(false);
        player.SelectedCharacter!.Id = Guid.NewGuid();
        var stateKey = $"test-midnight-{Guid.NewGuid():N}";
        var counting = new CountingRowBackend();
        HNMO.Persistence.HnmoPlayerStateRowStoreRegistry.RegisterBackend(stateKey, counting);

        var beforeMidnight = new DateTime(2026, 12, 1, 23, 59, 30, DateTimeKind.Utc);
        var afterMidnight = new DateTime(2026, 12, 2, 0, 0, 30, DateTimeKind.Utc);
        var lastUsageUtc = beforeMidnight;

        Assert.That(
            MuHelperDailyUsageTracker.RecordAndCheckExceeded(player, TimeZoneInfo.Utc, 1.0, ref lastUsageUtc, afterMidnight, stateFilePath: stateKey),
            Is.False);
        MuHelperDailyUsageTracker.FlushUsage(player, TimeZoneInfo.Utc, 1.0, ref lastUsageUtc, afterMidnight, stateFilePath: stateKey);

        var day1 = MuHelperDailyUsageTracker.GetDailyUsage(player, TimeZoneInfo.Utc, beforeMidnight, dailyHoursLimit: 1.0, stateFilePath: stateKey);
        var day2 = MuHelperDailyUsageTracker.GetDailyUsage(player, TimeZoneInfo.Utc, afterMidnight, dailyHoursLimit: 1.0, stateFilePath: stateKey);
        Assert.That(day1, Is.EqualTo(TimeSpan.FromSeconds(30)));
        Assert.That(day2, Is.EqualTo(TimeSpan.FromSeconds(30)));
    }

    private sealed class CountingRowBackend : HNMO.Persistence.IHnmoPlayerStateRowBackend
    {
        private readonly HNMO.Persistence.InMemoryHnmoPlayerStateRowBackend _inner = new();

        public int LoadAllCalls { get; private set; }

        public int UpsertCalls { get; private set; }

        public void ResetCounts()
        {
            this.LoadAllCalls = 0;
            this.UpsertCalls = 0;
        }

        public void EnsureSchema() => this._inner.EnsureSchema();

        public IReadOnlyList<HNMO.Persistence.HnmoFeatureRow> LoadAll(string feature)
        {
            this.LoadAllCalls++;
            return this._inner.LoadAll(feature);
        }

        public void UpsertBatch(IReadOnlyList<HNMO.Persistence.HnmoFeatureRow> upserts, IReadOnlyList<(string Feature, string ScopeId)> deletes)
        {
            this.UpsertCalls++;
            this._inner.UpsertBatch(upserts, deletes);
        }

        public int ArchiveExpired(DateTime cutoffUtc, string? feature = null) => this._inner.ArchiveExpired(cutoffUtc, feature);

        public int CountRows(string? feature = null) => this._inner.CountRows(feature);

        public int CountArchivedRows(string? feature = null) => this._inner.CountArchivedRows(feature);
    }

    private static async ValueTask<(Player Player, MuHelperFeaturePlugIn PlugIn)> CreatePlayerAsync(MuHelperConfiguration configuration)
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var plugIn = gameContext.FeaturePlugIns.GetPlugIn<MuHelperFeaturePlugIn>()!;
        plugIn.Configuration = configuration;
        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        player.Attributes![Stats.Level] = 10;
        player.Money = 1000;
        return (player, plugIn);
    }

    private static bool IsRunning(Player player)
        => typeof(MuHelper).GetField("_runTask", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(player.MuHelper) is not null;

    /// <summary>
    /// Waits without blocking a thread. The time of the payment comes from the test, so the limit only ends a test which hangs.
    /// </summary>
    private static async Task WaitUntilStoppedAsync(Player player)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        while (IsRunning(player))
        {
            Assert.That(limit.IsCancellationRequested, Is.False, "The helper still runs.");
            await Task.Delay(10).ConfigureAwait(false);
        }
    }

    /// <summary>A clock whose timers only run when the test says so.</summary>
    private sealed class PaymentClock : TimeProvider
    {
        private readonly List<(TimerCallback Callback, object? State)> _timers = [];
        private DateTimeOffset _utcNow = new(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => this._utcNow;

        public void Advance(TimeSpan duration) => this._utcNow = this._utcNow.Add(duration);

        public void Tick() => this._timers.ForEach(t => t.Callback(t.State));

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            this._timers.Add((callback, state));
            return new Mock<ITimer>().Object;
        }
    }
}
