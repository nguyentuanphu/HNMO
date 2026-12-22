// <copyright file="BotLikePlayFlagsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.AntiCheat;
using HNMO.GameLogic.PlugIns.Moderation;
using HNMO.Interfaces;
using HNMO.PlugIns;

/// <summary>
/// Dedicated tests for the 4 server-side bot-like play flag checks (i224).
/// All 4 checks are flag-only: players must remain connected and unbanned.
/// </summary>
[TestFixture]
public class BotLikePlayFlagsTests
{
    private string _statePath = string.Empty;

    /// <summary>Sets up an isolated temp state file.</summary>
    [SetUp]
    public void SetUp()
    {
        this._statePath = Path.Combine(Path.GetTempPath(), $"hnmo-i224-{Guid.NewGuid():N}.json");
    }

    /// <summary>Deletes temp state file.</summary>
    [TearDown]
    public void TearDown()
    {
        if (File.Exists(this._statePath))
        {
            File.Delete(this._statePath);
        }
    }

    /// <summary>
    /// Check 1: Robotic attack/skill cadence flags zero-variance attack intervals,
    /// resists human-like jitter, and keeps the player connected and unbanned.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Check1_RoboticAttackCadence_FlagsTruePositive_ResistsHumanJitter_KeepsConnectedAndUnbannedAsync()
    {
        var time = new FixedTimeProvider(new DateTimeOffset(2026, 12, 22, 1, 0, 0, TimeSpan.Zero));
        var dummy = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var gameContext = (GameContext)dummy.GameContext;

        var plugIn = new AntiCheatPlugIn(time)
        {
            Configuration = new AntiCheatConfiguration
            {
                Enabled = true,
                FileName = this._statePath,
                DetectBotLikePlay = true,
                BotLikeSampleWindow = 6,
                BotLikeMaxJitterMs = 5.0,
                BotLikeCooldownMinutes = 10,
                DetectUnattendedLoop = false,
                DetectMultiWindowCorrelation = false,
            },
        };

        var player = await CreateAuthenticatedPlayerAsync(gameContext, "acc_cadence", "CharCadence", "203.0.113.10", "pc-cadence-1").ConfigureAwait(false);
        var banService = new BanManagerService(HnmoPlayerStateRowStoreRegistry.GetBackend(this._statePath));

        // False-positive resistance: human-like jitter > 5ms across 6+ attacks.
        var humanIntervalsMs = new[] { 460, 520, 495, 550, 470, 535, 485 };
        foreach (var ms in humanIntervalsMs)
        {
            time.Advance(TimeSpan.FromMilliseconds(ms));
            var args = new SpeedHackCheckEventArgs();
            await plugIn.AttackCheatCheckAsync(player, null, args).ConfigureAwait(false);
            Assert.That(args.IsCheatDetected, Is.False);
        }

        Assert.That(AntiCheatAuditStore.Open(this._statePath).ListPlayFlags(), Is.Empty);

        // True-positive: 6 consecutive attacks at exact 500ms intervals.
        for (var i = 0; i < 7; i++)
        {
            time.Advance(TimeSpan.FromMilliseconds(500));
            var args = new SpeedHackCheckEventArgs();
            await plugIn.AttackCheatCheckAsync(player, null, args).ConfigureAwait(false);
            Assert.That(args.IsCheatDetected, Is.False, "flag-only check must not drop attacks");
        }

        var flags = AntiCheatAuditStore.Open(this._statePath).ListPlayFlags();
        Assert.That(flags, Has.Count.EqualTo(1));
        Assert.That(flags[0].Signal, Is.EqualTo("RoboticCadence"));
        Assert.That(flags[0].Account, Is.EqualTo("acc_cadence"));
        Assert.That(flags[0].Character, Is.EqualTo("CharCadence"));
        Assert.That(flags[0].HitCount, Is.EqualTo(1));

        Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.Authenticated), "player must remain connected");
        var (bans, _) = await banService.SearchAsync("acc_cadence", null, activeOnly: true, 0, 10, default).ConfigureAwait(false);
        Assert.That(bans, Is.Empty, "player must remain unbanned");
    }

    /// <summary>
    /// Check 2: Packet/action flood cadence flags sustained abnormal bursts across consecutive windows,
    /// resists single-window UI/combat bursts, and keeps the player connected and unbanned.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Check2_PacketFloodCadence_FlagsSustainedBurst_ResistsNormalUiBurst_KeepsConnectedAndUnbannedAsync()
    {
        var time = new FixedTimeProvider(new DateTimeOffset(2026, 12, 22, 2, 0, 0, TimeSpan.Zero));
        var dummy = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var gameContext = (GameContext)dummy.GameContext;

        var plugIn = new AntiCheatPlugIn(time)
        {
            Configuration = new AntiCheatConfiguration
            {
                Enabled = true,
                FileName = this._statePath,
                DetectPacketFlood = true,
                PacketFloodWindowSeconds = 2,
                PacketFloodMaxPacketsPerWindow = 10,
                PacketFloodSustainedWindows = 3,
                BotLikeCooldownMinutes = 10,
                DetectMultiWindowCorrelation = false,
            },
        };

        var player = await CreateAuthenticatedPlayerAsync(gameContext, "acc_flood", "CharFlood", "203.0.113.20", "pc-flood-1").ConfigureAwait(false);
        var banService = new BanManagerService(HnmoPlayerStateRowStoreRegistry.GetBackend(this._statePath));

        // False-positive resistance: 1 burst window (15 packets) followed by a normal UI/combat window (4 packets).
        for (var i = 0; i < 15; i++)
        {
            await plugIn.RecordClientPacketAsync(player).ConfigureAwait(false);
        }

        time.Advance(TimeSpan.FromSeconds(2));
        for (var i = 0; i < 4; i++)
        {
            await plugIn.RecordClientPacketAsync(player).ConfigureAwait(false);
        }

        time.Advance(TimeSpan.FromSeconds(2));
        await plugIn.RecordClientPacketAsync(player).ConfigureAwait(false);
        Assert.That(AntiCheatAuditStore.Open(this._statePath).ListPlayFlags(), Is.Empty, "single burst must not flag");

        // True-positive: 3 consecutive windows each exceeding 10 packets.
        for (var w = 0; w < 3; w++)
        {
            for (var i = 0; i < 12; i++)
            {
                await plugIn.RecordClientPacketAsync(player).ConfigureAwait(false);
            }

            time.Advance(TimeSpan.FromSeconds(2));
        }

        // Trigger rollover of the 3rd window.
        await plugIn.RecordClientPacketAsync(player).ConfigureAwait(false);

        var flags = AntiCheatAuditStore.Open(this._statePath).ListPlayFlags();
        Assert.That(flags, Has.Count.EqualTo(1));
        Assert.That(flags[0].Signal, Is.EqualTo("PacketFlood"));
        Assert.That(flags[0].Account, Is.EqualTo("acc_flood"));

        Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.Authenticated), "player must remain connected");
        var (bans, _) = await banService.SearchAsync("acc_flood", null, activeOnly: true, 0, 10, default).ConfigureAwait(false);
        Assert.That(bans, Is.Empty, "player must remain unbanned");
    }

    /// <summary>
    /// Check 3: Repetitive unattended 24x7 zero-variance loop flags non-AutoPlay players after sustained duration,
    /// NEVER flags players using MU Helper / AutoPlay or bots, and keeps the player connected and unbanned.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Check3_UnattendedZeroVarianceLoop_FlagsUnattended_NeverFlagsMuHelperOrBots_KeepsConnectedAndUnbannedAsync()
    {
        var time = new FixedTimeProvider(new DateTimeOffset(2026, 12, 22, 3, 0, 0, TimeSpan.Zero));
        var dummy = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var gameContext = (GameContext)dummy.GameContext;

        var plugIn = new AntiCheatPlugIn(time)
        {
            Configuration = new AntiCheatConfiguration
            {
                Enabled = true,
                FileName = this._statePath,
                DetectBotLikePlay = false,
                DetectUnattendedLoop = true,
                UnattendedLoopMinMinutes = 120,
                UnattendedLoopSampleWindow = 10,
                UnattendedLoopMaxJitterMs = 15.0,
                BotLikeCooldownMinutes = 10,
                DetectMultiWindowCorrelation = false,
            },
        };

        // 1) False-positive resistance: player with MU Helper / AutoPlay active must NEVER be flagged.
        var muHelperPlayer = await CreateAuthenticatedPlayerAsync(gameContext, "acc_helper", "CharHelper", "203.0.113.30", "pc-helper-1").ConfigureAwait(false);
        var helperAttr = new SimpleElement(1.0f, AggregateType.AddRaw);
        muHelperPlayer.Attributes!.AddElement(helperAttr, Stats.IsMuHelperActive);

        for (var i = 0; i < 12; i++)
        {
            time.Advance(TimeSpan.FromMilliseconds(500));
            await plugIn.AttackCheatCheckAsync(muHelperPlayer, null, new SpeedHackCheckEventArgs()).ConfigureAwait(false);
        }

        time.Advance(TimeSpan.FromMinutes(130));
        for (var i = 0; i < 12; i++)
        {
            time.Advance(TimeSpan.FromMilliseconds(500));
            await plugIn.AttackCheatCheckAsync(muHelperPlayer, null, new SpeedHackCheckEventArgs()).ConfigureAwait(false);
        }

        Assert.That(AntiCheatAuditStore.Open(this._statePath).ListPlayFlags(), Is.Empty, "MU Helper / AutoPlay must never be flagged");

        // 2) False-positive resistance: server/account Bot must NEVER be flagged.
        var botPlayer = await CreateAuthenticatedPlayerAsync(gameContext, "acc_bot", "CharBot", "203.0.113.31", "pc-bot-1").ConfigureAwait(false);
        botPlayer.Account!.IsBot = true;
        for (var i = 0; i < 12; i++)
        {
            time.Advance(TimeSpan.FromMilliseconds(500));
            await plugIn.AttackCheatCheckAsync(botPlayer, null, new SpeedHackCheckEventArgs()).ConfigureAwait(false);
        }

        time.Advance(TimeSpan.FromMinutes(130));
        for (var i = 0; i < 12; i++)
        {
            time.Advance(TimeSpan.FromMilliseconds(500));
            await plugIn.AttackCheatCheckAsync(botPlayer, null, new SpeedHackCheckEventArgs()).ConfigureAwait(false);
        }

        Assert.That(AntiCheatAuditStore.Open(this._statePath).ListPlayFlags(), Is.Empty, "Bots must never be flagged");

        // 3) True-positive: unattended player without MU Helper/AutoPlay running zero-variance loop for > 120 min.
        var unattended = await CreateAuthenticatedPlayerAsync(gameContext, "acc_loop", "CharLoop", "203.0.113.32", "pc-loop-1").ConfigureAwait(false);
        var banService = new BanManagerService(HnmoPlayerStateRowStoreRegistry.GetBackend(this._statePath));

        for (var i = 0; i < 12; i++)
        {
            time.Advance(TimeSpan.FromMilliseconds(500));
            await plugIn.AttackCheatCheckAsync(unattended, null, new SpeedHackCheckEventArgs()).ConfigureAwait(false);
        }

        // Advance 125 minutes while maintaining zero-variance cadence.
        time.Advance(TimeSpan.FromMinutes(125));
        for (var i = 0; i < 12; i++)
        {
            time.Advance(TimeSpan.FromMilliseconds(500));
            await plugIn.AttackCheatCheckAsync(unattended, null, new SpeedHackCheckEventArgs()).ConfigureAwait(false);
        }

        var flags = AntiCheatAuditStore.Open(this._statePath).ListPlayFlags();
        Assert.That(flags, Has.Count.EqualTo(1));
        Assert.That(flags[0].Signal, Is.EqualTo("UnattendedLoop"));
        Assert.That(flags[0].Account, Is.EqualTo("acc_loop"));

        Assert.That(unattended.PlayerState.CurrentState, Is.EqualTo(PlayerState.Authenticated), "player must remain connected");
        var (bans, _) = await banService.SearchAsync("acc_loop", null, activeOnly: true, 0, 10, default).ConfigureAwait(false);
        Assert.That(bans, Is.Empty, "player must remain unbanned");
    }

    /// <summary>
    /// Check 4: Per-computer multi-window correlation flags sessions sharing <c>ClientMachineId</c>
    /// when exceeding <c>MaxWindowsPerPc</c> or correlating with a flagged peer, resists normal multi-window play
    /// within <c>MaxWindowsPerPc</c>, and keeps players connected and unbanned.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Check4_MultiWindowCorrelation_FlagsExceededOrCorrelatedPc_ResistsWithinLimit_KeepsConnectedAndUnbannedAsync()
    {
        var time = new FixedTimeProvider(new DateTimeOffset(2026, 12, 22, 4, 0, 0, TimeSpan.Zero));
        var dummy = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var gameContext = (GameContext)dummy.GameContext;

        var plugIn = new AntiCheatPlugIn(time)
        {
            Configuration = new AntiCheatConfiguration
            {
                Enabled = true,
                FileName = this._statePath,
                DetectMultiWindowCorrelation = true,
                BotLikeCooldownMinutes = 10,
            },
        };

        var limits = new LoginLimitsSettings
        {
            MaxWindowsPerIp = 5,
            MaxWindowsPerPc = 2,
            OverLimitMode = "log",
        };

        var p1 = await CreateAuthenticatedPlayerAsync(gameContext, "acc_pc1", "CharPc1", "203.0.113.40", "pc-corr-alpha").ConfigureAwait(false);
        var p2 = await CreateAuthenticatedPlayerAsync(gameContext, "acc_pc2", "CharPc2", "203.0.113.40", "pc-corr-alpha").ConfigureAwait(false);

        // False-positive resistance: 2 windows within MaxWindowsPerPc = 2 with no flagged peers.
        await plugIn.EvaluateMultiWindowCorrelationAsync(p1, limits).ConfigureAwait(false);
        await plugIn.EvaluateMultiWindowCorrelationAsync(p2, limits).ConfigureAwait(false);
        Assert.That(AntiCheatAuditStore.Open(this._statePath).ListPlayFlags(), Is.Empty, "within MaxWindowsPerPc must not flag");

        // True-positive: 3rd window on same ClientMachineId exceeds MaxWindowsPerPc = 2.
        var p3 = await CreateAuthenticatedPlayerAsync(gameContext, "acc_pc3", "CharPc3", "203.0.113.40", "pc-corr-alpha").ConfigureAwait(false);
        await plugIn.EvaluateMultiWindowCorrelationAsync(p3, limits).ConfigureAwait(false);

        var flags = AntiCheatAuditStore.Open(this._statePath).ListPlayFlags();
        Assert.That(flags, Has.Count.EqualTo(1));
        Assert.That(flags[0].Signal, Is.EqualTo("MultiWindowCorrelation"));
        Assert.That(flags[0].Account, Is.EqualTo("acc_pc3"));
        Assert.That(flags[0].ClientMachineId, Is.EqualTo("pc-corr-alpha"));
        Assert.That(flags[0].PcContext, Is.EqualTo("3/2 windows"));

        var banService = new BanManagerService(HnmoPlayerStateRowStoreRegistry.GetBackend(this._statePath));
        foreach (var p in new[] { p1, p2, p3 })
        {
            Assert.That(p.PlayerState.CurrentState, Is.EqualTo(PlayerState.Authenticated), "players must remain connected");
            var (bans, _) = await banService.SearchAsync(p.Account!.LoginName, null, activeOnly: true, 0, 10, default).ConfigureAwait(false);
            Assert.That(bans, Is.Empty, "players must remain unbanned");
        }
    }

    private static async Task<TestPlayFlagPlayer> CreateAuthenticatedPlayerAsync(
        GameContext gameContext,
        string accountName,
        string characterName,
        string ipAddress,
        string? clientMachineId)
    {
        var player = new TestPlayFlagPlayer(gameContext, ipAddress, clientMachineId);
        player.Account = new HNMO.Persistence.BasicModel.Account { LoginName = accountName };
        var character = new HNMO.Persistence.BasicModel.Character
        {
            Name = characterName,
            CharacterClass = new HNMO.Persistence.BasicModel.CharacterClass(),
        };
        player.Account.Characters.Add(character);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
        player.SelectedCharacter = character;
        await gameContext.AddPlayerAsync(player).ConfigureAwait(false);
        return player;
    }

    private sealed class TestPlayFlagPlayer : Player, IHasIpAddress, IHasClientMachineId
    {
        public TestPlayFlagPlayer(IGameContext gameContext, string ipAddress, string? clientMachineId)
            : base(gameContext)
        {
            this.IpAddress = ipAddress;
            this.ClientMachineId = clientMachineId;
        }

        public string? IpAddress { get; }

        public string? ClientMachineId { get; }

        protected override ICustomPlugInContainer<GameLogic.Views.IViewPlugIn> CreateViewPlugInContainer() => new MockViewPlugInContainer();
    }

    private sealed class FixedTimeProvider : TimeProvider
    {
        private DateTimeOffset _utcNow;

        public FixedTimeProvider(DateTimeOffset startUtc) => this._utcNow = startUtc;

        public override DateTimeOffset GetUtcNow() => this._utcNow;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => this._utcNow.UtcTicks;

        public void Advance(TimeSpan delta) => this._utcNow = this._utcNow.Add(delta);
    }
}
