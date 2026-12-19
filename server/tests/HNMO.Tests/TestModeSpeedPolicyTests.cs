// <copyright file="TestModeSpeedPolicyTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Views;
using HNMO.Interfaces;
using HNMO.Pathfinding;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

/// <summary>
/// Server security &amp; gameplay tests for i230: test-mode-only game speed (<c>x2..x100</c>) and fast click-to-move,
/// host-only loopback enforcement, off-by-default semantics, audit logging, and strict exclusion of real accounts.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class TestModeSpeedPolicyTests
{
    private string _tempRegistry = null!;

    /// <summary>Resets global test-mode speed policy and creates an isolated registry file.</summary>
    [SetUp]
    public void SetUp()
    {
        this._tempRegistry = Path.Combine(Path.GetTempPath(), $"hnmo-i230-reg-{Guid.NewGuid():N}.json");
        TestAccountRegistry.RegistryPathForTests = () => this._tempRegistry;
        TestModeSpeedController.Default.ClearForTests();
        TestModeSpeedController.Default.ConfigureTestMode(false);
        TestModeSpeedController.Default.AuditSink = null;
    }

    /// <summary>Restores global test-mode speed policy and removes temp files.</summary>
    [TearDown]
    public void TearDown()
    {
        TestModeSpeedController.Default.ClearForTests();
        TestModeSpeedController.Default.ConfigureTestMode(false);
        TestModeSpeedController.Default.AuditSink = null;
        TestAccountRegistry.Clear(this._tempRegistry);
        TestAccountRegistry.RegistryPathForTests = null;
        if (File.Exists(this._tempRegistry))
        {
            File.Delete(this._tempRegistry);
        }
    }

    /// <summary>Verifies speed-up and fast click-to-move start off by default and refuse updates when Test mode is off.</summary>
    [Test]
    public void OffByDefaultAndRefusesWhenTestModeIsDisabled()
    {
        var controller = new TestModeSpeedController(login => string.Equals(login, "qatest1", StringComparison.OrdinalIgnoreCase));
        var recorded = new List<TestModeSpeedAuditEntry>();
        controller.AuditSink = recorded.Add;

        var initial = controller.GetSnapshot();
        Assert.Multiple(() =>
        {
            Assert.That(initial.IsTestModeEnabled, Is.False);
            Assert.That(initial.SpeedMultiplier, Is.EqualTo(1));
            Assert.That(initial.FastClickToMove, Is.False);
        });

        Assert.That(controller.TryUpdate(10, fastClickToMove: true, isHostCaller: true, actor: "host", out var error), Is.False);
        Assert.That(error, Does.Contain("Test mode is off"));
        Assert.That(controller.GetSnapshot().SpeedMultiplier, Is.EqualTo(1));
        Assert.That(controller.GetSnapshot().FastClickToMove, Is.False);
        Assert.That(recorded, Has.Count.EqualTo(1));
        Assert.That(recorded[0].Accepted, Is.False);
    }

    /// <summary>Verifies host-only enforcement, <c>x2..x100</c> bounds, audit logging, and real-account exclusion.</summary>
    [Test]
    public void EnforcesHostOnlyRangeValidationAuditLoggingAndRealAccountIsolation()
    {
        var testLogins = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "qatest1" };
        var controller = new TestModeSpeedController(login => testLogins.Contains(login));
        var sinkEntries = new List<TestModeSpeedAuditEntry>();
        controller.AuditSink = sinkEntries.Add;
        controller.ConfigureTestMode(true);

        // Even when Test mode is ON, settings start OFF by default.
        Assert.Multiple(() =>
        {
            Assert.That(controller.GetSnapshot().IsTestModeEnabled, Is.True);
            Assert.That(controller.GetSnapshot().SpeedMultiplier, Is.EqualTo(1));
            Assert.That(controller.GetSnapshot().FastClickToMove, Is.False);
        });

        // Non-host caller refused and logged.
        Assert.That(controller.TryUpdate(20, true, isHostCaller: false, actor: "remote", out _), Is.False);
        Assert.That(controller.GetSnapshot().SpeedMultiplier, Is.EqualTo(1));

        // Out-of-range multipliers (<1 or >100) refused and logged.
        Assert.That(controller.TryUpdate(0, false, isHostCaller: true, actor: "host", out _), Is.False);
        Assert.That(controller.TryUpdate(101, false, isHostCaller: true, actor: "host", out _), Is.False);

        // Valid range x2..x100 accepted on host.
        Assert.That(controller.TryUpdate(100, fastClickToMove: true, isHostCaller: true, actor: "host", out var okErr), Is.True);
        Assert.That(okErr, Is.Null);

        // Test account on loopback host receives 100x + fast click-to-move.
        var testLoopback = controller.EvaluatePlayer("qatest1", "127.0.0.1");
        Assert.Multiple(() =>
        {
            Assert.That(testLoopback.Allowed, Is.True);
            Assert.That(testLoopback.EffectiveMultiplier, Is.EqualTo(100));
            Assert.That(testLoopback.FastClickToMove, Is.True);
        });

        // Seeded -demo test account on IPv6 loopback also works.
        var seededLoopback = controller.EvaluatePlayer("testgm", "::1");
        Assert.That(seededLoopback.Allowed, Is.True);
        Assert.That(seededLoopback.EffectiveMultiplier, Is.EqualTo(100));

        // Non-host remote IP with a test account is strictly blocked and logged.
        var remoteTest = controller.EvaluatePlayer("qatest1", "198.51.100.25");
        Assert.Multiple(() =>
        {
            Assert.That(remoteTest.Allowed, Is.False);
            Assert.That(remoteTest.EffectiveMultiplier, Is.EqualTo(1));
            Assert.That(remoteTest.FastClickToMove, Is.False);
            Assert.That(remoteTest.BlockReason, Is.EqualTo("host_only"));
        });

        // Real account on localhost is NEVER accelerated and NEVER gets fast click-to-move, even while 100x is active.
        var realLoopback = controller.EvaluatePlayer("alice", "127.0.0.1");
        Assert.Multiple(() =>
        {
            Assert.That(realLoopback.Allowed, Is.False);
            Assert.That(realLoopback.EffectiveMultiplier, Is.EqualTo(1));
            Assert.That(realLoopback.FastClickToMove, Is.False);
            Assert.That(realLoopback.BlockReason, Is.EqualTo("real_account"));
        });

        Assert.That(sinkEntries.Any(e => e.Action == "update" && e.Accepted && e.SpeedMultiplier == 100), Is.True);
        Assert.That(sinkEntries.Count(e => e.Action == "blocked" && !e.Accepted), Is.GreaterThanOrEqualTo(5));
    }

    /// <summary>Verifies <see cref="PlayerMovement"/> and <see cref="SpeedHackDetectPlugIn"/> honor test accounts and reject real accounts.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task PlayerMovementAndSpeedChecksHonorTestAccountAndRejectRealAccountAsync()
    {
        var gameConfiguration = PlayerTestHelper.CreateGameConfiguration();
        var mapInitializer = new MapInitializer(gameConfiguration, new NullLogger<MapInitializer>(), NullDropGenerator.Instance, null);
        var gameContext = new GameContext(
            gameConfiguration,
            new InMemoryPersistenceContextProvider(),
            mapInitializer,
            new NullLoggerFactory(),
            new PlugInManager(null, new NullLoggerFactory(), null, null),
            NullDropGenerator.Instance,
            new ConfigurationChangeMediator());
        mapInitializer.PlugInManager = gameContext.PlugInManager;
        mapInitializer.PathFinderPool = gameContext.PathFinderPool;

        TestAccountRegistry.Register(["qatest1"], this._tempRegistry);
        TestModeSpeedController.Default.ConfigureTestMode(true);
        Assert.That(TestModeSpeedController.Default.TryUpdate(50, fastClickToMove: true, isHostCaller: true, actor: "host", out _), Is.True);

        var testPlayer = await CreateLoopbackPlayerAsync(gameContext, "qatest1", "127.0.0.1").ConfigureAwait(false);
        var realPlayer = await CreateLoopbackPlayerAsync(gameContext, "alice", "127.0.0.1").ConfigureAwait(false);

        testPlayer.Position = new Point(125, 125);
        realPlayer.Position = new Point(125, 125);

        // Long-distance fast click-to-move (> 8 tiles) succeeds for test account on walkable coordinate,
        // and is rejected + blocked for real account.
        var farTarget = new Point(145, 140);
        var testMoved = await testPlayer.MoveByClientRequestAsync(farTarget).ConfigureAwait(false);
        var realMoved = await realPlayer.MoveByClientRequestAsync(farTarget).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(testMoved, Is.True);
            Assert.That(testPlayer.Position, Is.EqualTo(farTarget));
            Assert.That(realMoved, Is.False);
            Assert.That(realPlayer.Position, Is.EqualTo(new Point(125, 125)));
        });

        // SpeedHackDetectPlugIn exempts accelerated host test account, never real account.
        var speedPlugin = new SpeedHackDetectPlugIn
        {
            Configuration = new SpeedHackDetectConfiguration
            {
                EnforceWalkSpeed = true,
                EnforceAttackSpeed = true,
            },
        };
        var testArgs = new SpeedHackCheckEventArgs();
        await speedPlugin.AttackCheatCheckAsync(testPlayer, null, testArgs).ConfigureAwait(false);
        Assert.That(testArgs.Severity, Is.EqualTo(SpeedHackViolationSeverity.None));

        var audit = TestModeSpeedController.Default.GetAuditEntries();
        Assert.That(audit.Any(e => !e.Accepted && e.Actor == "alice"), Is.True);
    }

    private static async Task<LoopbackTestPlayer> CreateLoopbackPlayerAsync(
        IGameContext gameContext,
        string loginName,
        string ipAddress)
    {
        var player = new LoopbackTestPlayer(gameContext, ipAddress);
        await PlayerTestHelper.EnterWorldAsync(player, PlayerTestHelper.CreateCharacter(gameContext)).ConfigureAwait(false);
        player.Account = new Account { LoginName = loginName, State = AccountState.Normal };
        return player;
    }

    private sealed class LoopbackTestPlayer(IGameContext gameContext, string ipAddress) : Player(gameContext), IHasIpAddress
    {
        public string? IpAddress { get; } = ipAddress;

        protected override ICustomPlugInContainer<IViewPlugIn> CreateViewPlugInContainer() => new MockViewPlugInContainer();
    }
}
