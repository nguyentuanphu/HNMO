// <copyright file="AntiCheatTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.AntiCheat;
using HNMO.Interfaces;
using HNMO.PlugIns;

/// <summary>
/// Unit tests for <see cref="AntiCheatEngine"/> and <see cref="AntiCheatAuditStore"/>.
/// </summary>
[TestFixture]
public class AntiCheatTests
{
    private string _statePath = string.Empty;

    /// <summary>Sets up an isolated temp state file.</summary>
    [SetUp]
    public void SetUp()
    {
        this._statePath = Path.Combine(Path.GetTempPath(), $"hnmo-ac-{Guid.NewGuid():N}.json");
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

    /// <summary>Verifies IP normalization, loopback exemption, and connection cap enforcement.</summary>
    [Test]
    public void EnforcesPerIpCapAndLoopbackExemption()
    {
        var cfg = new AntiCheatConfiguration
        {
            Enabled = true,
            MaxConnectionsPerIp = 2,
            ExemptLoopbackFromIpLimit = true,
        };

        Assert.That(AntiCheatEngine.NormalizeIp("::ffff:203.0.113.10"), Is.EqualTo("203.0.113.10"));
        Assert.That(AntiCheatEngine.NormalizeIp("203.0.113.10:55901"), Is.EqualTo("203.0.113.10"));

        Assert.That(AntiCheatEngine.ExceedsIpLimit(cfg, "127.0.0.1", 10), Is.False);
        Assert.That(AntiCheatEngine.ExceedsIpLimit(cfg, "203.0.113.10", 1), Is.False);
        Assert.That(AntiCheatEngine.ExceedsIpLimit(cfg, "203.0.113.10", 2), Is.True);

        cfg.Enabled = false;
        Assert.That(AntiCheatEngine.ExceedsIpLimit(cfg, "203.0.113.10", 5), Is.False);
    }

    /// <summary>
    /// Over the Anti-Cheat's per-IP limit, the default is log-only: the entry is written with the action "Logged" and the
    /// player stays connected. REBUILD of 1b1612a8.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task IpLimitIsLogOnlyByDefaultAsync()
    {
        Assert.That(new AntiCheatConfiguration().IpLimitLogOnly, Is.True, "log-only is the default");
        var (plugIn, joining) = await this.CreateThirdPlayerOnOneIpAsync(logOnly: true).ConfigureAwait(false);

        await plugIn.PlayerStateChangedAsync(joining, PlayerState.LoginScreen, PlayerState.Authenticated).ConfigureAwait(false);

        var entry = AntiCheatAuditStore.Open(this._statePath).ListRecent().Single();
        Assert.That(entry.ViolationType, Is.EqualTo("IpLimit"));
        Assert.That(entry.ActionTaken, Is.EqualTo(AntiCheatEngine.LoggedOnlyAction));
        Assert.That(entry.IpAddress, Is.EqualTo("203.0.113.7"));
        Assert.That(joining.PlayerState.CurrentState, Is.EqualTo(PlayerState.Authenticated), "the player stays connected");
    }

    /// <summary>With log-only switched off by the owner, the player is disconnected as before. REBUILD of 1b1612a8.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task IpLimitDisconnectsWhenLogOnlyIsOffAsync()
    {
        var (plugIn, joining) = await this.CreateThirdPlayerOnOneIpAsync(logOnly: false).ConfigureAwait(false);

        await plugIn.PlayerStateChangedAsync(joining, PlayerState.LoginScreen, PlayerState.Authenticated).ConfigureAwait(false);

        var entry = AntiCheatAuditStore.Open(this._statePath).ListRecent().Single();
        Assert.That(entry.ActionTaken, Is.EqualTo("Disconnected"));
        Assert.That(joining.PlayerState.CurrentState, Is.Not.EqualTo(PlayerState.Authenticated), "the player was disconnected");
    }

    /// <summary>
    /// Reproduces the live Q3 bug: when <see cref="AntiCheatPlugIn"/> disconnects an over-limit session during
    /// <see cref="HNMO.GameLogic.PlayerActions.LoginAction.LoginAsync"/> (<c>LoginScreen -> Authenticated</c>),
    /// the disconnect must not self-deadlock on <see cref="StateMachine"/> and must immediately release the
    /// account's <see cref="HNMO.Interfaces.ILoginServer"/> slot so subsequent logins succeed.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task IpLimitDisconnect_ViaLoginAction_DoesNotDeadlockAndReleasesLoginSlotAsync()
    {
        var loginServer = new HNMO.LoginServer.LoginServer();
        var playerContext = new Moq.Mock<HNMO.Persistence.IPlayerContext> { DefaultValue = Moq.DefaultValue.Mock };
        playerContext
            .Setup(c => c.AuthenticateAsync(Moq.It.IsAny<string>(), Moq.It.IsAny<string>(), Moq.It.IsAny<System.Threading.CancellationToken>()))
            .Returns(ValueTask.FromResult<HNMO.DataModel.Entities.AccountState?>(HNMO.DataModel.Entities.AccountState.Normal));
        foreach (var accName in new[] { "ip1", "ip2", "ip3" })
        {
            var captured = accName;
            playerContext
                .Setup(c => c.GetAccountByLoginNameAsync(captured, Moq.It.IsAny<System.Threading.CancellationToken>()))
                .Returns(() => ValueTask.FromResult<HNMO.DataModel.Entities.Account?>(new HNMO.Persistence.BasicModel.Account { LoginName = captured }));
        }

        var persistence = LoginTestSetup.CreatePersistence(playerContext.Object);
        var gameConfiguration = new HNMO.Persistence.BasicModel.GameConfiguration();
        gameConfiguration.Maps.Add(new HNMO.Persistence.BasicModel.GameMapDefinition { TerrainData = new byte[ushort.MaxValue + 3] });
        var acPlugInConfig = new PlugInConfiguration
        {
            TypeId = typeof(AntiCheatPlugIn).GUID,
            IsActive = true,
            CustomConfiguration = System.Text.Json.JsonSerializer.Serialize(new AntiCheatConfiguration
            {
                Enabled = true,
                FileName = this._statePath,
                MaxConnectionsPerIp = 2,
                IpLimitLogOnly = false,
            }),
        };
        var mapInitializer = new MapInitializer(gameConfiguration, Microsoft.Extensions.Logging.Abstractions.NullLogger<MapInitializer>.Instance, NullDropGenerator.Instance, null);
        var plugInManager = new PlugInManager([acPlugInConfig], Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance, null, null);
        await using var gameContext = new HNMO.GameServer.GameServerContext(
            new HNMO.Persistence.BasicModel.GameServerDefinition
            {
                ServerID = 1,
                GameConfiguration = gameConfiguration,
                ServerConfiguration = new HNMO.Persistence.BasicModel.GameServerConfiguration { MaximumPlayers = 10 },
            },
            new Moq.Mock<IGuildServer>().Object,
            new Moq.Mock<IEventPublisher>().Object,
            loginServer,
            new Moq.Mock<IFriendServer>().Object,
            persistence,
            mapInitializer,
            Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance,
            plugInManager,
            NullDropGenerator.Instance,
            new ConfigurationChangeMediator());
        mapInitializer.PlugInManager = gameContext.PlugInManager;
        mapInitializer.PathFinderPool = gameContext.PathFinderPool;

        static async ValueTask<IpTestPlayer> CreateConnectedAsync(HNMO.GameServer.GameServerContext ctx, string ip)
        {
            var p = new IpTestPlayer(ctx, ip);
            p.PlayerDisconnected += async disconnected =>
            {
                if (disconnected.ReleaseLoginServerRegistration() is { } name)
                {
                    await ctx.LoginServer.LogOffAsync(name, ctx.Id).ConfigureAwait(false);
                }

                await disconnected.DisposeAsync().ConfigureAwait(false);
            };
            await ctx.AddPlayerAsync(p).ConfigureAwait(false);
            await p.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
            return p;
        }

        var loginAction = new HNMO.GameLogic.PlayerActions.LoginAction();
        var p1 = await CreateConnectedAsync(gameContext, "203.0.113.7").ConfigureAwait(false);
        await loginAction.LoginAsync(p1, "ip1", "pw").ConfigureAwait(false);
        var p2 = await CreateConnectedAsync(gameContext, "203.0.113.7").ConfigureAwait(false);
        await loginAction.LoginAsync(p2, "ip2", "pw").ConfigureAwait(false);

        var p3 = await CreateConnectedAsync(gameContext, "203.0.113.7").ConfigureAwait(false);
        await loginAction.LoginAsync(p3, "ip3", "pw").AsTask().WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);

        var snapshot = await loginServer.GetSnapshotAsync().ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(p3.PlayerState.CurrentState.IsDisconnectedOrFinished(), Is.True, "kicked player must finish disconnecting");
            Moq.Mock.Get(p3.ViewPlugIns.GetPlugIn<HNMO.GameLogic.Views.Login.IShowLoginResultPlugIn>()!)
                .Verify(v => v.ShowLoginResultAsync(HNMO.GameLogic.Views.Login.LoginResult.Ok), Moq.Times.Never);
            Assert.That(snapshot, Does.Not.ContainKey("ip3"), "kicked account must not remain stuck online in LoginServer");
        });

        var audit = AntiCheatAuditStore.Open(this._statePath).ListRecent().Single();
        Assert.That(audit.Account, Is.EqualTo("ip3"));

        // Free one slot on the IP and verify ip3 can now log in normally.
        await p1.DisconnectAsync().ConfigureAwait(false);
        var p3Retry = await CreateConnectedAsync(gameContext, "203.0.113.7").ConfigureAwait(false);
        await loginAction.LoginAsync(p3Retry, "ip3", "pw").AsTask().WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        Moq.Mock.Get(p3Retry.ViewPlugIns.GetPlugIn<HNMO.GameLogic.Views.Login.IShowLoginResultPlugIn>()!)
            .Verify(v => v.ShowLoginResultAsync(HNMO.GameLogic.Views.Login.LoginResult.Ok), Moq.Times.Once);
        await p2.DisconnectAsync().ConfigureAwait(false);
        await p3Retry.DisconnectAsync().ConfigureAwait(false);
    }

    /// <summary>Verifies attack cadence validation, agility cap check, strike rolling window, and audit log capping.</summary>
    [Test]
    public void EvaluatesAttackIntervalStrikesAndAuditPersistence()
    {
        var cfg = new AntiCheatConfiguration
        {
            Enabled = true,
            FileName = this._statePath,
            BaseMinAttackIntervalMs = 400,
            MinimumAttackIntervalFloorMs = 80,
            LatencyToleranceFactor = 0.75,
            StrikesBeforeDisconnect = 3,
            StrikeWindowMinutes = 5,
            MaxAuditEntries = 50,
            EnableHitHackAgilityCheck = true,
            HitHackMaxAgility = 30000,
        };

        var strikes = new List<DateTime>();
        var t0 = new DateTime(2026, 11, 18, 10, 0, 0, DateTimeKind.Utc);

        // Normal attack interval -> allowed
        var ok = AntiCheatEngine.EvaluateAttack(cfg, elapsedMs: 350, attackSpeedStat: 40, agilityStat: 500, strikes, t0);
        Assert.That(ok.IsViolation, Is.False);

        // Too fast attacks -> the 3rd strike reaches the strike limit (log only)
        var s1 = AntiCheatEngine.EvaluateAttack(cfg, elapsedMs: 15, attackSpeedStat: 40, agilityStat: 500, strikes, t0.AddSeconds(1));
        var s2 = AntiCheatEngine.EvaluateAttack(cfg, elapsedMs: 15, attackSpeedStat: 40, agilityStat: 500, strikes, t0.AddSeconds(2));
        var s3 = AntiCheatEngine.EvaluateAttack(cfg, elapsedMs: 15, attackSpeedStat: 40, agilityStat: 500, strikes, t0.AddSeconds(3));
        Assert.That(s1.IsViolation && !s1.OverThreshold, Is.True);
        Assert.That(s2.IsViolation && !s2.OverThreshold, Is.True);
        Assert.That(s3.IsViolation && s3.OverThreshold, Is.True);

        // Agility above cap -> flagged
        var agiStrikes = new List<DateTime>();
        var agi = AntiCheatEngine.EvaluateAttack(cfg, elapsedMs: 500, attackSpeedStat: 100, agilityStat: 35000, agiStrikes, t0);
        Assert.That(agi.IsViolation, Is.True);
        Assert.That(agi.ViolationType, Is.EqualTo("AgilityCap"));

        var store = AntiCheatAuditStore.Open(this._statePath);
        store.Append(
            new AntiCheatViolationEntry
            {
                OccurredAtUtc = t0,
                Account = "acc1",
                Character = "Hero1",
                IpAddress = "203.0.113.10",
                ViolationType = "AttackRate",
                Details = "Test violation",
                ActionTaken = "Disconnected",
            },
            cfg.MaxAuditEntries);

        var loaded = store.ListRecent();
        Assert.That(loaded, Has.Count.EqualTo(1));
        Assert.That(loaded[0].Character, Is.EqualTo("Hero1"));
    }

    /// <summary>
    /// Verifies that robotic zero-variance attack cadence is flagged while normal human variance is not.
    /// </summary>
    [Test]
    public void EvaluateBotLikeCadenceFlagsRoboticVarianceOnly()
    {
        var cfg = new AntiCheatConfiguration { Enabled = true, DetectBotLikePlay = true, BotLikeSampleWindow = 12, BotLikeMaxJitterMs = 5.0 };
        var robotic = Enumerable.Range(0, 12).Select(i => 600.0 + (i % 3)).ToArray();
        var (flagged, reason) = AntiCheatEngine.EvaluateBotLikeCadence(cfg, robotic);
        Assert.That(flagged, Is.True);
        Assert.That(reason, Does.Contain("Robotic attack cadence"));

        var human = new double[] { 540, 620, 580, 710, 605, 650, 575, 690, 610, 640, 560, 700 };
        var (humanFlagged, _) = AntiCheatEngine.EvaluateBotLikeCadence(cfg, human);
        Assert.That(humanFlagged, Is.False);

        var tooFew = Enumerable.Repeat(600.0, 11).ToArray();
        var (fewFlagged, _) = AntiCheatEngine.EvaluateBotLikeCadence(cfg, tooFew);
        Assert.That(fewFlagged, Is.False);
    }

    /// <summary>
    /// Verifies that bot-like play in <see cref="AntiCheatPlugIn"/> is flag-only (logs audit entry, never drops attack or disconnects).
    /// </summary>
    [Test]
    public async Task BotLikePlayFlagsAuditLogWithoutDroppingOrDisconnectingAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.Account = new HNMO.Persistence.BasicModel.Account { LoginName = "bot_flag_acc" };
        var clock = new FixedTimeProvider(new DateTimeOffset(2026, 12, 14, 1, 0, 0, TimeSpan.Zero));
        var plugIn = new AntiCheatPlugIn(clock)
        {
            Configuration = new AntiCheatConfiguration
            {
                Enabled = true,
                FileName = this._statePath,
                DetectBotLikePlay = true,
                BotLikeSampleWindow = 12,
                BotLikeMaxJitterMs = 5.0,
            },
        };

        for (var i = 0; i < 13; i++)
        {
            clock.Advance(TimeSpan.FromMilliseconds(600));
            var args = new HNMO.GameLogic.PlugIns.SpeedHackCheckEventArgs();
            await plugIn.AttackCheatCheckAsync(player, args).ConfigureAwait(false);
            Assert.That(args.Severity, Is.EqualTo(HNMO.GameLogic.PlugIns.SpeedHackViolationSeverity.None));
        }

        Assert.That(player.PlayerState.CurrentState, Is.Not.EqualTo(PlayerState.Disconnected));
        var entries = AntiCheatAuditStore.Open(this._statePath).ListRecent();
        Assert.That(entries.Any(e => e.ViolationType == "BotLikePlay" && e.ActionTaken == AntiCheatEngine.LoggedOnlyAction), Is.True);
    }

    /// <summary>
    /// Verifies that per-PC <see cref="IHasClientMachineId"/> limits from <see cref="LoginLimitsStore"/> block a 3rd client on the same PC across different IPs, while allowing a different PC.
    /// </summary>
    [Test]
    public async Task SamePcAcrossDifferentIpsRespectsPerPcLimitAsync()
    {
        var limitsPath = LoginLimitsStore.ResolveDefaultPath(AppContext.BaseDirectory);
        var hadOriginal = File.Exists(limitsPath);
        var originalJson = hadOriginal ? File.ReadAllText(limitsPath) : null;
        try
        {
            LoginLimitsStore.Save(
                limitsPath,
                new LoginLimitsSettings
                {
                    MaxWindowsPerIp = 10,
                    MaxWindowsPerPc = 2,
                    PcOverLimitMode = "block",
                });

            var dummy = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
            var gameContext = (GameContext)dummy.GameContext;
            foreach (var (login, ip) in new[] { ("pc1", "203.0.113.10"), ("pc2", "203.0.113.11") })
            {
                var other = new IpTestPlayer(gameContext, ip, "pc-alpha");
                other.Account = new HNMO.Persistence.BasicModel.Account { LoginName = login };
                await other.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
                await other.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
                await gameContext.AddPlayerAsync(other).ConfigureAwait(false);
            }

            var plugIn = new AntiCheatPlugIn
            {
                Configuration = new AntiCheatConfiguration
                {
                    Enabled = true,
                    FileName = this._statePath,
                    MaxConnectionsPerIp = 10,
                    IpLimitLogOnly = false,
                },
            };

            var allowedOtherPc = new IpTestPlayer(gameContext, "203.0.113.12", "pc-beta");
            allowedOtherPc.Account = new HNMO.Persistence.BasicModel.Account { LoginName = "pc_other" };
            await allowedOtherPc.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
            await allowedOtherPc.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
            await gameContext.AddPlayerAsync(allowedOtherPc).ConfigureAwait(false);
            await plugIn.PlayerStateChangedAsync(allowedOtherPc, PlayerState.LoginScreen, PlayerState.Authenticated).ConfigureAwait(false);
            Assert.That(allowedOtherPc.PlayerState.CurrentState, Is.EqualTo(PlayerState.Authenticated));

            var blockedSamePc = new IpTestPlayer(gameContext, "203.0.113.13", "pc-alpha");
            blockedSamePc.Account = new HNMO.Persistence.BasicModel.Account { LoginName = "pc3" };
            await blockedSamePc.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
            await blockedSamePc.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
            await gameContext.AddPlayerAsync(blockedSamePc).ConfigureAwait(false);
            await plugIn.PlayerStateChangedAsync(blockedSamePc, PlayerState.LoginScreen, PlayerState.Authenticated).ConfigureAwait(false);
            Assert.That(blockedSamePc.PlayerState.CurrentState, Is.EqualTo(PlayerState.Disconnected).Or.EqualTo(PlayerState.Finished));

            var entries = AntiCheatAuditStore.Open(this._statePath).ListRecent();
            Assert.That(entries.Any(e => e.ViolationType == "PcLimit" && e.ActionTaken == "Disconnected"), Is.True);
        }
        finally
        {
            if (hadOriginal && originalJson is not null)
            {
                File.WriteAllText(limitsPath, originalJson);
            }
            else if (File.Exists(limitsPath))
            {
                File.Delete(limitsPath);
            }
        }
    }

    private async Task<(AntiCheatPlugIn PlugIn, IpTestPlayer Joining)> CreateThirdPlayerOnOneIpAsync(bool logOnly)
    {
        var dummy = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var gameContext = (GameContext)dummy.GameContext;
        foreach (var login in new[] { "ip1", "ip2" })
        {
            var other = new IpTestPlayer(gameContext, "203.0.113.7");
            other.Account = new HNMO.Persistence.BasicModel.Account { LoginName = login };
            await other.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
            await other.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
            await gameContext.AddPlayerAsync(other).ConfigureAwait(false);
        }

        var joining = new IpTestPlayer(gameContext, "203.0.113.7");
        joining.Account = new HNMO.Persistence.BasicModel.Account { LoginName = "ip3" };
        await joining.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
        await joining.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
        await gameContext.AddPlayerAsync(joining).ConfigureAwait(false);
        var plugIn = new AntiCheatPlugIn
        {
            Configuration = new AntiCheatConfiguration
            {
                Enabled = true,
                FileName = this._statePath,
                MaxConnectionsPerIp = 2,
                IpLimitLogOnly = logOnly,
            },
        };
        return (plugIn, joining);
    }

    private sealed class IpTestPlayer : Player, IHasIpAddress, IHasClientMachineId
    {
        public IpTestPlayer(IGameContext gameContext, string ipAddress, string? clientMachineId = null)
            : base(gameContext)
        {
            this.IpAddress = ipAddress;
            this.ClientMachineId = clientMachineId;
        }

        /// <inheritdoc />
        public string? IpAddress { get; }

        /// <inheritdoc />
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
