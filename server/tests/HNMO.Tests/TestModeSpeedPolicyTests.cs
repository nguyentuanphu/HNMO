// <copyright file="TestModeSpeedPolicyTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.Net;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions.Trade;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.TopRaces;
using HNMO.GameLogic.Views;
using HNMO.GameServer.RemoteView;
using HNMO.Interfaces;
using HNMO.Network;
using HNMO.Pathfinding;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using BasicModel = HNMO.Persistence.BasicModel;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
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
        TestModeGameSpeed.MapCheckInterval = TimeSpan.Zero;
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
        TestModeGameSpeed.MapCheckInterval = TimeSpan.FromMilliseconds(250);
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
        var testLoopback = controller.EvaluatePlayer("qatest1", isOnHostComputer: true);
        Assert.Multiple(() =>
        {
            Assert.That(testLoopback.Allowed, Is.True);
            Assert.That(testLoopback.EffectiveMultiplier, Is.EqualTo(100));
            Assert.That(testLoopback.FastClickToMove, Is.True);
        });

        // A seeded -demo test account works too.
        var seededLoopback = controller.EvaluatePlayer("testgm", isOnHostComputer: true);
        Assert.That(seededLoopback.Allowed, Is.True);
        Assert.That(seededLoopback.EffectiveMultiplier, Is.EqualTo(100));

        // Non-host remote IP with a test account is strictly blocked and logged.
        var remoteTest = controller.EvaluatePlayer("qatest1", isOnHostComputer: false, logIfBlocked: true);
        Assert.Multiple(() =>
        {
            Assert.That(remoteTest.Allowed, Is.False);
            Assert.That(remoteTest.EffectiveMultiplier, Is.EqualTo(1));
            Assert.That(remoteTest.FastClickToMove, Is.False);
            Assert.That(remoteTest.BlockReason, Is.EqualTo("host_only"));
        });

        // Real account on localhost is NEVER accelerated and NEVER gets fast click-to-move, even while 100x is active.
        var realLoopback = controller.EvaluatePlayer("alice", isOnHostComputer: true, logIfBlocked: true);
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

    /// <summary>The host's test player clicks anywhere and is there; a real player's long move is refused and logged.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task FastClickToMoveIsForTheHostsTestPlayerOnlyAsync()
    {
        var context = GameContextTestHelper.CreateGameContext();
        this.TurnOn(1, fastClick: true);
        var testPlayer = await CreatePlayerAsync(context, "qatest1").ConfigureAwait(false);
        var map = testPlayer.CurrentMap!;
        var start = new Point(125, 125);
        var target = new Point(145, 140);
        var wall = new Point(150, 150);
        testPlayer.Position = start;
        map.Terrain.WalkMap[start.X, start.Y] = true;
        map.Terrain.WalkMap[target.X, target.Y] = true;
        map.Terrain.WalkMap[wall.X, wall.Y] = false;

        Assert.That(await testPlayer.MoveByClientRequestAsync(wall).ConfigureAwait(false), Is.False, "a wall is no destination");
        Assert.That(testPlayer.Position, Is.EqualTo(start));
        Assert.That(await testPlayer.MoveByClientRequestAsync(target).ConfigureAwait(false), Is.True);
        Assert.That(testPlayer.Position, Is.EqualTo(target));

        var realPlayer = await CreatePlayerAsync(context, "alice").ConfigureAwait(false);
        var remoteTestPlayer = await CreatePlayerAsync(context, "test1", isOnHostComputer: false).ConfigureAwait(false);
        foreach (var player in new[] { realPlayer, remoteTestPlayer })
        {
            player.Position = start;
            Assert.That(await player.MoveByClientRequestAsync(target).ConfigureAwait(false), Is.False);
            Assert.That(player.Position, Is.EqualTo(start));
        }

        // With other players on the map it ends for the host's test player too.
        await Task.Delay(TestModeGameSpeed.MapCheckInterval + TimeSpan.FromMilliseconds(50)).ConfigureAwait(false);
        Assert.That(await testPlayer.MoveByClientRequestAsync(start).ConfigureAwait(false), Is.False);
        Assert.That(testPlayer.Position, Is.EqualTo(target));

        var audit = TestModeSpeedController.Default.GetAuditEntries();
        Assert.That(audit.Count(e => e.Action == "use" && e.Actor == "qatest1" && e.FastClickToMove), Is.EqualTo(1), "the use is logged");
        Assert.That(audit.Any(e => !e.Accepted && e.Actor == "alice"), Is.True);
        Assert.That(audit.Any(e => !e.Accepted && e.Actor == "test1"), Is.True);
    }

    /// <summary>Without Test mode nobody moves far at once, short moves still work, and nothing is written about test features.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task ANormalServerKnowsNoFastMoveAndLogsNothingAsync()
    {
        var context = GameContextTestHelper.CreateGameContext();
        var player = await CreatePlayerAsync(context, "test1").ConfigureAwait(false);
        var start = new Point(125, 125);
        var near = new Point(129, 125);
        var far = new Point(145, 140);
        player.Position = start;
        foreach (var point in new[] { start, near, far })
        {
            player.CurrentMap!.Terrain.WalkMap[point.X, point.Y] = true;
        }

        Assert.That(await player.MoveByClientRequestAsync(far).ConfigureAwait(false), Is.False);
        Assert.That(player.Position, Is.EqualTo(start));
        Assert.That(await player.MoveByClientRequestAsync(near).ConfigureAwait(false), Is.True, "a skill's own short move");
        Assert.That(TestModeGameSpeed.GetMultiplier(player), Is.EqualTo(1));
        Assert.That(TestModeSpeedController.Default.GetAuditEntries(), Is.Empty);
    }

    /// <summary>The farthest move which a client makes with a skill is accepted, one tile more than the limit isn't.</summary>
    /// <param name="offsetX">The tiles along x.</param>
    /// <param name="offsetY">The tiles along y.</param>
    /// <param name="isAccepted">Whether the player moves.</param>
    /// <returns>The test task.</returns>
    [TestCase(6, 6, true)]
    [TestCase(-10, 0, true)]
    [TestCase(0, 11, false)]
    [TestCase(-8, 8, false)]
    public async Task ASkillMayMoveItsPlayerNextToTheTargetAsync(int offsetX, int offsetY, bool isAccepted)
    {
        var context = GameContextTestHelper.CreateGameContext();
        var player = await CreatePlayerAsync(context, "alice").ConfigureAwait(false);
        var start = new Point(125, 125);
        var target = new Point((byte)(125 + offsetX), (byte)(125 + offsetY));
        player.Position = start;
        player.CurrentMap!.Terrain.WalkMap[target.X, target.Y] = true;

        Assert.That(await player.MoveByClientRequestAsync(target).ConfigureAwait(false), Is.EqualTo(isAccepted));
        Assert.That(player.Position, Is.EqualTo(isAccepted ? target : start));
    }

    /// <summary>
    /// The skills whose cast ends with a move which the client asks for: number, and whether the client may step one tile
    /// past the target (the weapon skills in Blood Castle and at gates and statues) or always stops in front of it.
    /// The web client only asks for it with the fighter's skills.
    /// </summary>
    private static readonly (short Number, bool IsPastTarget)[] MovingSkills =
    [
        (19, true), (20, true), (21, true), (22, true), (23, true), (41, true), (44, true), (55, true), (57, true),
        (326, true), (327, true), (328, true), (329, true), (330, true), (332, true), (479, true), (481, true), (490, true),
        (260, false), (261, false), (262, false), (265, false), (269, false), (551, false), (552, false), (554, false), (555, false), (558, false),
    ];

    /// <summary>
    /// Goes through every skill which moves its player: the longest move it can really ask for is accepted. It takes the
    /// reach of the clients' own skill table (one file for all seasons) and of the season's database, whichever is longer.
    /// </summary>
    /// <param name="isClassic">Whether it's the data of Classic; otherwise, Season 6.3 (or the season of HNMO_SEASON).</param>
    /// <returns>The test task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task EverySkillWhichMovesItsPlayerIsAcceptedAsync(bool isClassic)
    {
        var provider = new HNMO.Persistence.InMemory.InMemoryPersistenceContextProvider();
        var logging = Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance;
        HNMO.Persistence.Initialization.DataInitializationBase initialization = isClassic
            ? new HNMO.Persistence.Initialization.Version097d.DataInitialization(provider, logging)
            : new HNMO.Persistence.Initialization.VersionSeasonSix.DataInitialization(provider, logging);
        await initialization.CreateInitialDataAsync(1, false).ConfigureAwait(false);
        using var context = provider.CreateNewConfigurationContext();
        var skills = (await context.GetAsync<HNMO.DataModel.Configuration.GameConfiguration>().ConfigureAwait(false)).Single().Skills;
        var player = await CreatePlayerAsync(GameContextTestHelper.CreateGameContext(), "alice").ConfigureAwait(false);
        var start = new Point(125, 125);
        var found = 0;
        foreach (var (number, isPastTarget) in MovingSkills)
        {
            if (skills.FirstOrDefault(s => s.Number == number) is not { } skill)
            {
                continue;
            }

            found++;
            var clientRange = ReadClientRange(number);
            Assert.That(clientRange, Is.InRange(1, 10), $"the client's range of {skill.Name}");
            var offset = GetFarthestMove(Math.Max(clientRange, skill.Range), isPastTarget);
            var target = new Point((byte)(start.X + offset.X), (byte)(start.Y + offset.Y));
            player.CurrentMap!.Terrain.WalkMap[target.X, target.Y] = true;
            player.Position = start;
            TestContext.Out.WriteLine($"{number} {skill.Name}: range client {clientRange}, server {skill.Range}; longest move {start.EuclideanDistanceTo(target):F1}");
            Assert.That(await player.MoveByClientRequestAsync(target).ConfigureAwait(false), Is.True, $"{skill.Name}, {start.EuclideanDistanceTo(target):F1} tiles");
            Assert.That(player.Position, Is.EqualTo(target));
        }

        Assert.That(found, isClassic ? Is.GreaterThanOrEqualTo(5) : Is.EqualTo(MovingSkills.Length));
    }

    // The clients allow 1.2 times the range, from anywhere in the own tile to the centre of the target's tile.
    private static (int X, int Y) GetFarthestMove(int range, bool isPastTarget)
    {
        var step = isPastTarget ? 1 : 0;
        return (from x in Enumerable.Range(0, 20)
                from y in Enumerable.Range(0, 20)
                let distanceX = Math.Max(0, x - 0.5)
                let distanceY = Math.Max(0, y - 0.5)
                where Math.Sqrt((distanceX * distanceX) + (distanceY * distanceY)) <= range * 1.2
                orderby ((x + step) * (x + step)) + ((y + step) * (y + step)) descending
                select (x + step, y + step)).First();
    }

    private static int ReadClientRange(short number, [System.Runtime.CompilerServices.CallerFilePath] string path = "")
    {
        const int recordSize = 108;
        const int rangeOffset = 60;
        byte[] mask = [0xFC, 0xCF, 0xAB];
        var file = Path.Combine(Path.GetDirectoryName(path)!, "..", "..", "..", "client", "src", "bin", "Data", "Local", "Eng", "skill_eng.bmd");
        var data = File.ReadAllBytes(file).AsSpan(number * recordSize, recordSize);
        for (var i = 0; i < data.Length; i++)
        {
            data[i] ^= mask[i % mask.Length];
        }

        return System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(data[rangeOffset..]);
    }

    /// <summary>A map runs faster only while the host's test players are alone on it; bots don't count.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task AMapWithAnotherPlayerRunsAtNormalSpeedAsync()
    {
        var context = GameContextTestHelper.CreateGameContext();
        this.TurnOn(50);
        var testPlayer = await CreatePlayerAsync(context, "qatest1").ConfigureAwait(false);
        var map = testPlayer.CurrentMap!;
        var normal = TimeSpan.FromSeconds(10);
        Assert.That(TestModeGameSpeed.GetMultiplier(testPlayer), Is.EqualTo(50));
        Assert.That(TestModeGameSpeed.GetMultiplier(map), Is.EqualTo(50));
        Assert.That(TestModeGameSpeed.Scale(map, normal, TestModeGameSpeed.MinimumRespawnDelay), Is.EqualTo(TestModeGameSpeed.MinimumRespawnDelay), "never faster than the shortest time");
        Assert.That(TestModeGameSpeed.Scale(map, normal, TestModeGameSpeed.MinimumMonsterPause), Is.EqualTo(TimeSpan.FromMilliseconds(200)));

        var bot = await CreatePlayerAsync(context, "bot1", isBot: true).ConfigureAwait(false);
        Assert.That(TestModeGameSpeed.GetMultiplier(map), Is.EqualTo(50), "a bot is no player");

        foreach (var (login, isOnHost) in new[] { ("alice", true), ("test2", false) })
        {
            var other = await CreatePlayerAsync(context, login, isOnHost).ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(TestModeGameSpeed.GetMultiplier(map), Is.EqualTo(1), login);
                Assert.That(TestModeGameSpeed.GetMultiplier(testPlayer), Is.EqualTo(1), login);
                Assert.That(TestModeGameSpeed.GetMultiplier(other), Is.EqualTo(1), login);
                Assert.That(TestModeGameSpeed.Evaluate(testPlayer).BlockReason, Is.EqualTo(TestModeGameSpeed.OtherPlayerOnMap), login);
                Assert.That(TestModeGameSpeed.Evaluate(testPlayer).FastClickToMove, Is.False, login);
                Assert.That(TestModeGameSpeed.Scale(map, normal, TestModeGameSpeed.MinimumRespawnDelay), Is.EqualTo(normal), login);
            });
            await map.RemoveAsync(other).ConfigureAwait(false);
            Assert.That(TestModeGameSpeed.GetMultiplier(map), Is.EqualTo(50), "it goes on when the other one left");
        }

        await map.RemoveAsync(testPlayer).ConfigureAwait(false);
        Assert.That(TestModeGameSpeed.GetMultiplier(map), Is.EqualTo(1), "nobody there");
        Assert.That(bot.CurrentMap, Is.Not.Null);
    }

    /// <summary>The activity log gets one entry when the speed starts to apply, and none for other players who just play.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task TheUseIsLoggedOnceAndOtherPlayersAreNotAsync()
    {
        var context = GameContextTestHelper.CreateGameContext();
        this.TurnOn(20);
        var testPlayer = await CreatePlayerAsync(context, "qatest1").ConfigureAwait(false);
        for (var i = 0; i < 5; i++)
        {
            Assert.That(TestModeGameSpeed.GetMultiplier(testPlayer), Is.EqualTo(20));
        }

        var realPlayer = await CreatePlayerAsync(context, "alice", isOnHostComputer: false).ConfigureAwait(false);
        for (var i = 0; i < 5; i++)
        {
            Assert.That(TestModeGameSpeed.GetMultiplier(realPlayer), Is.EqualTo(1));
        }

        var audit = TestModeSpeedController.Default.GetAuditEntries();
        Assert.That(audit.Count(e => e.Action == "use" && e.Actor == "qatest1" && e.SpeedMultiplier == 20), Is.EqualTo(1));
        Assert.That(audit.Any(e => e.Actor == "alice"), Is.False);
        Assert.That(audit.All(e => e.Details.Length > 0 && e.DetailsVi.Length > 0 && e.Details != e.DetailsVi), Is.True);
    }

    /// <summary>The speed checks leave only the accelerated test player alone.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task TheSpeedChecksStillWatchEverybodyElseAsync()
    {
        var context = GameContextTestHelper.CreateGameContext();
        var testPlayer = await CreatePlayerAsync(context, "qatest1").ConfigureAwait(false);
        this.TurnOn(1, fastClick: true);
        Assert.That(TestModeGameSpeed.IsExemptFromSpeedChecks(testPlayer), Is.False, "fast click-to-move alone makes nobody faster");

        this.TurnOn(50);
        Assert.That(TestModeGameSpeed.IsExemptFromSpeedChecks(testPlayer), Is.True);

        var realPlayer = await CreatePlayerAsync(context, "alice").ConfigureAwait(false);
        Assert.That(TestModeGameSpeed.IsExemptFromSpeedChecks(realPlayer), Is.False);
        Assert.That(TestModeGameSpeed.GetMultiplier(testPlayer), Is.EqualTo(1));
        Assert.That(TestModeGameSpeed.IsExemptFromSpeedChecks(testPlayer), Is.True, "its client learns of the end a little later");

        TestModeSpeedController.Default.ConfigureTestMode(false);
        Assert.That(TestModeGameSpeed.IsExemptFromSpeedChecks(testPlayer), Is.False);
    }

    /// <summary>What a test account got with the speed-up stays among test accounts.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task ARealAccountGetsNothingFromTheSpeedUpAsync()
    {
        var context = GameContextTestHelper.CreateGameContext();
        this.TurnOn(50);
        var testPlayer = await CreatePlayerAsync(context, "test1").ConfigureAwait(false);
        var otherTestPlayer = await CreatePlayerAsync(context, "test2").ConfigureAwait(false);
        Assert.That(TestModeGameSpeed.IsFromSpeedUp([testPlayer]), Is.False, "not used yet");
        Assert.That(TestModeGameSpeed.GetMultiplier(testPlayer), Is.EqualTo(50));
        var realPlayer = await CreatePlayerAsync(context, "alice").ConfigureAwait(false);

        var definition = new BasicModel.ItemDefinition { Group = 14, Number = 13, Name = "Jewel", Width = 1, Height = 1, Durability = 1 };
        var dropped = new DroppedItem(new BasicModel.Item { Definition = definition, Durability = 1 }, realPlayer.Position, realPlayer.CurrentMap!, testPlayer);
        var money = new DroppedMoney(100, realPlayer.Position, realPlayer.CurrentMap!, [new MoneyShare(testPlayer, 100)]);
        Assert.Multiple(() =>
        {
            Assert.That(dropped.IsFromTestSpeedUp, Is.True);
            Assert.That(money.IsFromTestSpeedUp, Is.True);
            Assert.That(TestModeGameSpeed.MustNotExchangeGoods(testPlayer, realPlayer), Is.True);
            Assert.That(TestModeGameSpeed.MustNotExchangeGoods(realPlayer, testPlayer), Is.True);
            Assert.That(TestModeGameSpeed.MustNotExchangeGoods(testPlayer, otherTestPlayer), Is.False);
        });
        Assert.That((await dropped.TryPickUpByAsync(realPlayer).ConfigureAwait(false)).Success, Is.False);
        Assert.That(await money.TryPickUpByAsync(realPlayer).ConfigureAwait(false), Is.False);

        // The speed off doesn't make it clean again.
        this.TurnOn(1);
        Assert.That(await new TradeRequestAction().RequestTradeAsync(testPlayer, realPlayer).ConfigureAwait(false), Is.False);
        Assert.That(await new TradeRequestAction().RequestTradeAsync(testPlayer, otherTestPlayer).ConfigureAwait(false), Is.True);
        Assert.That((await dropped.TryPickUpByAsync(testPlayer).ConfigureAwait(false)).Success, Is.True);

        // Nor does another test account in between.
        var second = new DroppedItem(new BasicModel.Item { Definition = definition, Durability = 1 }, realPlayer.Position, realPlayer.CurrentMap!, otherTestPlayer);
        Assert.That(second.IsFromTestSpeedUp, Is.True);
        Assert.That((await second.TryPickUpByAsync(realPlayer).ConfigureAwait(false)).Success, Is.False);
        Assert.That(TestModeGameSpeed.MustNotExchangeGoods(otherTestPlayer, realPlayer), Is.True);
        Assert.That(TestModeSpeedController.Default.HasUsedSpeedUp("test3"), Is.True);
        Assert.That(TestModeSpeedController.Default.HasUsedSpeedUp("alice"), Is.False);
    }

    /// <summary>Money from the speed-up isn't shared with a real member of the party, however it is paid.</summary>
    /// <param name="way">How the money comes: from an item box, as shares on the ground, or paid at once.</param>
    /// <param name="multiplier">The speed; at 1 the money is shared as always.</param>
    /// <returns>The test task.</returns>
    [TestCase("box", 50)]
    [TestCase("ground", 50)]
    [TestCase("direct", 50)]
    [TestCase("box", 1)]
    [TestCase("ground", 1)]
    [TestCase("direct", 1)]
    public async Task ARealPartyMemberGetsNoMoneyFromTheSpeedUpAsync(string way, int multiplier)
    {
        var context = GameContextTestHelper.CreateGameContext();
        context.Configuration.MaximumInventoryMoney = int.MaxValue;
        this.TurnOn(multiplier);
        var testPlayer = await CreatePlayerAsync(context, "test1").ConfigureAwait(false);
        Assert.That(TestModeGameSpeed.GetMultiplier(testPlayer), Is.EqualTo(multiplier));
        var realPlayer = await CreatePlayerAsync(context, "alice").ConfigureAwait(false);
        realPlayer.Position = testPlayer.Position;
        foreach (var member in new[] { testPlayer, realPlayer })
        {
            member.Attributes!.AddElement(new HNMO.AttributeSystem.SimpleElement(1, HNMO.AttributeSystem.AggregateType.AddRaw), Stats.MoneyAmountRate);
        }

        using var party = new Party(new PartyManager(5, NullLogger<Party>.Instance), 5, NullLogger<Party>.Instance);
        await party.AddAsync(testPlayer).ConfigureAwait(false);
        await party.AddAsync(realPlayer).ConfigureAwait(false);
        await testPlayer.AddObserverAsync(realPlayer).ConfigureAwait(false);
        var (testBefore, realBefore) = (testPlayer.Money, realPlayer.Money);

        MoneyShare[] shares = [new(testPlayer, 500), new(realPlayer, 500)];
        if (way == "direct")
        {
            await party.DistributeMoneyAfterKillAsync(testPlayer, testPlayer, shares).ConfigureAwait(false);
        }
        else
        {
            var money = way == "box"
                ? new DroppedMoney(1000, testPlayer.Position, testPlayer.CurrentMap!) { IsFromTestSpeedUp = TestModeGameSpeed.IsFromSpeedUp([testPlayer]) }
                : new DroppedMoney(1000, testPlayer.Position, testPlayer.CurrentMap!, shares);
            Assert.That(await money.TryPickUpByAsync(testPlayer).ConfigureAwait(false), Is.True);
        }

        Assert.That(realPlayer.Money - realBefore, Is.EqualTo(multiplier == 1 ? 500 : 0));
        Assert.That(testPlayer.Money - testBefore, Is.EqualTo(multiplier == 1 ? 500 : 1000));
    }

    /// <summary>What a party earns at normal speed belongs to its real members too, though a test account plays with them.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task ARealPlayerKeepsWhatWasEarnedAtNormalSpeedAsync()
    {
        var context = GameContextTestHelper.CreateGameContext();
        this.TurnOn(1);
        var testPlayer = await CreatePlayerAsync(context, "test1").ConfigureAwait(false);
        var realPlayer = await CreatePlayerAsync(context, "alice").ConfigureAwait(false);
        TestModeSpeedController.Default.RecordUse("test2", 50, fastClickToMove: false, string.Empty, string.Empty);

        var definition = new BasicModel.ItemDefinition { Group = 14, Number = 13, Name = "Jewel", Width = 1, Height = 1, Durability = 1 };
        var dropped = new DroppedItem(new BasicModel.Item { Definition = definition, Durability = 1 }, realPlayer.Position, realPlayer.CurrentMap!, null, [testPlayer, realPlayer]);
        Assert.That(dropped.IsFromTestSpeedUp, Is.False);
        Assert.That((await dropped.TryPickUpByAsync(realPlayer).ConfigureAwait(false)).Success, Is.True);
    }

    /// <summary>
    /// A test account which plays fast on another map takes nothing from its party: neither what a real member earns nor
    /// what this one puts on the ground.
    /// </summary>
    /// <param name="sameMap">Whether both are on the map where the item drops.</param>
    /// <param name="ownItem">Whether the real player dropped an own item; otherwise a monster dropped it.</param>
    /// <param name="mayTake">Whether the real player may pick it up.</param>
    /// <returns>The test task.</returns>
    [TestCase(false, false, true)]
    [TestCase(false, true, true)]
    [TestCase(true, true, true)]
    [TestCase(true, false, false)]
    public async Task AFastPartyMemberElsewhereTakesNothingAsync(bool sameMap, bool ownItem, bool mayTake)
    {
        var context = GameContextTestHelper.CreateGameContext();
        this.TurnOn(50);
        var testPlayer = await CreatePlayerAsync(context, "test1").ConfigureAwait(false);
        Assert.That(TestModeGameSpeed.GetMultiplier(testPlayer), Is.EqualTo(50));
        var realPlayer = await CreatePlayerAsync(context, "alice").ConfigureAwait(false);
        var map = sameMap ? realPlayer.CurrentMap! : new GameMap(realPlayer.CurrentMap!.Definition, TimeSpan.FromMinutes(1), 8);
        var definition = new BasicModel.ItemDefinition { Group = 14, Number = 13, Name = "Jewel", Width = 1, Height = 1, Durability = 1 };
        var dropped = new DroppedItem(new BasicModel.Item { Definition = definition, Durability = 1 }, realPlayer.Position, map, ownItem ? realPlayer : null, [testPlayer, realPlayer]);
        Assert.That((await dropped.TryPickUpByAsync(realPlayer).ConfigureAwait(false)).Success, Is.EqualTo(mayTake));
    }

    /// <summary>What a fast test account earned stays marked when it leaves the map before the item lies there.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task LeavingRightAfterTheKillChangesNothingAsync()
    {
        var context = GameContextTestHelper.CreateGameContext();
        this.TurnOn(50);
        var testPlayer = await CreatePlayerAsync(context, "test1").ConfigureAwait(false);
        Assert.That(TestModeGameSpeed.GetMultiplier(testPlayer), Is.EqualTo(50));
        var map = testPlayer.CurrentMap!;
        await map.RemoveAsync(testPlayer).ConfigureAwait(false);
        var nextMap = new GameMap(map.Definition, TimeSpan.FromMinutes(1), 8);
        testPlayer.CurrentMap = nextMap;
        await nextMap.AddAsync(testPlayer).ConfigureAwait(false);
        Assert.That(TestModeGameSpeed.GetMultiplier(testPlayer), Is.EqualTo(50), "also fast on the next map");

        var definition = new BasicModel.ItemDefinition { Group = 14, Number = 13, Name = "Jewel", Width = 1, Height = 1, Durability = 1 };
        var dropped = new DroppedItem(new BasicModel.Item { Definition = definition, Durability = 1 }, testPlayer.Position, map, null, [testPlayer]);
        Assert.That(dropped.IsFromTestSpeedUp, Is.True);
    }

    /// <summary>A reset of a test account which used the speed-up counts for no race, the one of a real account does.</summary>
    /// <param name="usedSpeedUp">Whether the account used the speed-up.</param>
    [TestCase(false)]
    [TestCase(true)]
    public void AResetAfterTheSpeedUpCountsForNoRace(bool usedSpeedUp)
    {
        var context = GameContextTestHelper.CreateGameContext();
        var plugIn = TopRacesPlugIn.Get(context)!;
        plugIn.Configuration = new TopRacesConfiguration { FileName = string.Empty };
        this.TurnOn(50);
        if (usedSpeedUp)
        {
            TestModeSpeedController.Default.RecordUse("test1", 50, fastClickToMove: false, string.Empty, string.Empty);
        }

        var key = $"i230-{usedSpeedUp}";
        TopRacesPlugIn.ObserveCharacter(context, key, "Tester", "test1", 0, 400, 1);
        Assert.That(plugIn.GetEngine().Store.Data.Seen.ContainsKey(key), Is.EqualTo(!usedSpeedUp));
    }

    /// <summary>Test accounts which stop being ones still can't give anything to real accounts.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task FormerTestAccountsStayMarkedAsync()
    {
        var context = GameContextTestHelper.CreateGameContext();
        this.TurnOn(50);
        var former = await CreatePlayerAsync(context, "qatest1").ConfigureAwait(false);
        var realPlayer = await CreatePlayerAsync(context, "alice").ConfigureAwait(false);
        TestModeSpeedController.Default.KeepUsed(["qatest1"]);
        Assert.That(TestModeSpeedController.Default.HasUsedSpeedUp("qatest1"), Is.False, "nobody used the speed-up");

        TestModeSpeedController.Default.RecordUse("test1", 50, fastClickToMove: false, string.Empty, string.Empty);
        TestModeSpeedController.Default.KeepUsed(TestAccountRegistry.List(this._tempRegistry));
        TestAccountRegistry.Clear(this._tempRegistry);
        Assert.That(TestModeGameSpeed.MustNotExchangeGoods(former, realPlayer), Is.True);
    }

    /// <summary>A monster acts faster while the speed is on, and slows down again by itself.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task MonstersFollowTheSpeedAsync()
    {
        var context = GameContextTestHelper.CreateGameContext();
        var testPlayer = await CreatePlayerAsync(context, "qatest1").ConfigureAwait(false);
        var map = testPlayer.CurrentMap!;
        var definition = new BasicModel.MonsterDefinition { Number = 0, Designation = "Monster", AttackDelay = TimeSpan.FromMilliseconds(400), MoveDelay = TimeSpan.FromMilliseconds(400) };
        definition.Attributes.Add(new BasicModel.MonsterAttribute { AttributeDefinition = Stats.MaximumHealth, Value = 1000 });
        var area = new MonsterSpawnArea { MonsterDefinition = definition, GameMap = map.Definition, X1 = 180, X2 = 180, Y1 = 130, Y2 = 130, Quantity = 1 };
        using var intelligence = new CountingIntelligence();
        await using var monster = new Monster(area, definition, map, NullDropGenerator.Instance, intelligence, context.PlugInManager, context.PathFinderPool);
        monster.Initialize();
        monster.OnSpawn();
        await map.AddAsync(monster).ConfigureAwait(false);
        await monster.AddObserverAsync(testPlayer).ConfigureAwait(false);

        this.TurnOn(100);
        await Task.Delay(1000).ConfigureAwait(false);
        intelligence.Reset();
        await Task.Delay(2000).ConfigureAwait(false);
        var fast = intelligence.Ticks;

        this.TurnOn(1);
        await Task.Delay(300).ConfigureAwait(false);
        intelligence.Reset();
        await Task.Delay(2000).ConfigureAwait(false);
        var normal = intelligence.Ticks;

        Assert.That(normal, Is.LessThanOrEqualTo(7), "a pause of 400 ms");
        Assert.That(fast, Is.GreaterThan(12).And.LessThanOrEqualTo(45), "a pause of 50 ms, the shortest one");
    }

    /// <summary>Only an address from the web bridge with the browser's port is the host's computer.</summary>
    /// <param name="address">The address.</param>
    /// <param name="port">The port.</param>
    /// <param name="expected">Whether it is the host.</param>
    [TestCase("127.0.0.1", 51234, true)]
    [TestCase("::1", 51234, true)]
    [TestCase("127.0.0.1", 0, false)]
    [TestCase("198.51.100.25", 51234, false)]
    public void TheHostComputerIsKnownByTheBridgesAddress(string address, int port, bool expected)
        => Assert.That(RemotePlayer.IsHostEndPoint(new IPEndPoint(IPAddress.Parse(address), port)), Is.EqualTo(expected));

    /// <summary>A direct connection from this computer may be a tunnel: it doesn't count as the host.</summary>
    [Test]
    public void ADirectLocalConnectionIsNotTheHost()
    {
        var context = new Mock<IGameServerContext>();
        context.Setup(c => c.PersistenceContextProvider).Returns(new Mock<HNMO.Persistence.IPersistenceContextProvider>().Object);
        context.Setup(c => c.Configuration).Returns(new GameConfiguration());
        context.Setup(c => c.PlugInManager).Returns(new PlugInManager(null, new NullLoggerFactory(), null, null));
        context.Setup(c => c.LoggerFactory).Returns(new NullLoggerFactory());
        var local = new IPEndPoint(IPAddress.Loopback, 51234);
        using var relayed = new Connection(new DuplexPipe(), null, null, NullLogger<Connection>.Instance, local);
        using var unknown = new Connection(new DuplexPipe(), null, null, NullLogger<Connection>.Instance);
        var version = default(HNMO.Network.PlugIns.ClientVersion);
        var host = new RemotePlayer(context.Object, relayed, version);
        var direct = new RemotePlayer(context.Object, unknown, version);

        Assert.That(relayed.IsRelayed, Is.True);
        Assert.That(host.IsOnHostComputer, Is.True);
        Assert.That(unknown.IsRelayed, Is.False);
        Assert.That(direct.IsOnHostComputer, Is.False);
    }

    private static async Task<HostTestPlayer> CreatePlayerAsync(IGameContext gameContext, string loginName, bool isOnHostComputer = true, bool isBot = false)
    {
        var player = new HostTestPlayer(gameContext, isOnHostComputer);
        await PlayerTestHelper.EnterWorldAsync(player, PlayerTestHelper.CreateCharacter(gameContext)).ConfigureAwait(false);
        player.Account!.LoginName = loginName;
        player.Account.IsBot = isBot;
        if (player.CurrentMap!.GetPlayers().All(p => p != player))
        {
            await player.CurrentMap.AddAsync(player).ConfigureAwait(false);
        }

        return player;
    }

    private void TurnOn(int multiplier, bool fastClick = false)
    {
        TestAccountRegistry.Register(["qatest1"], this._tempRegistry);
        TestModeSpeedController.Default.ConfigureTestMode(true);
        Assert.That(TestModeSpeedController.Default.TryUpdate(multiplier, fastClick, isHostCaller: true, actor: "host", out _), Is.True);
    }

    private sealed class CountingIntelligence : BasicMonsterIntelligence
    {
        private int _ticks;

        public int Ticks => Volatile.Read(ref this._ticks);

        public void Reset() => Volatile.Write(ref this._ticks, 0);

        protected override ValueTask<bool> CanAttackAsync()
        {
            Interlocked.Increment(ref this._ticks);
            return ValueTask.FromResult(false);
        }
    }

    private sealed class HostTestPlayer(IGameContext gameContext, bool isOnHostComputer) : Player(gameContext), IHasHostComputerOrigin
    {
        public bool IsOnHostComputer { get; } = isOnHostComputer;

        protected override ICustomPlugInContainer<IViewPlugIn> CreateViewPlugInContainer() => new MockViewPlugInContainer();
    }
}
