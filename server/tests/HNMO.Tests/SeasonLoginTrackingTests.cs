// <copyright file="SeasonLoginTrackingTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Collections.Concurrent;
using System.Text.Json;
using System.Threading;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Views.Login;
using HNMO.GameServer;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using BasicModel = HNMO.DataModel.Entities;
using LoginServer = HNMO.LoginServer.LoginServer;

/// <summary>
/// Verifies <see cref="HostSettings.AllowSameAccountInMultipleSeasons"/>, <see cref="SeasonLoginTracker"/>,
/// and all <see cref="LoginAction"/> entry/exit paths for per-season login tracking.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class SeasonLoginTrackingTests
{
    private IArenaShared? _previousArenaShared;
    private SeasonLoginTracker _previousTracker = null!;
    private int _previousMaximum;

    /// <summary>Saves shared static state before each test.</summary>
    [SetUp]
    public void SetUp()
    {
        LoginAttemptGuard.Reset();
        FolderSeat.Reset();
        LicensedPlayerLimit.Reset();
        LicensedPlayerLimit.ResetVerification();
        HostFeatureSource.Use(null);
        this._previousArenaShared = ArenaShared.Current;
        this._previousTracker = SeasonLoginTracker.Current;
        this._previousMaximum = LicensedPlayerLimit.Maximum;
    }

    /// <summary>Restores shared static state after each test.</summary>
    [TearDown]
    public void TearDown()
    {
        ArenaShared.Current = this._previousArenaShared;
        SeasonLoginTracker.Current = this._previousTracker;
        LicensedPlayerLimit.Reset();
        LicensedPlayerLimit.ResetVerification();
        FolderSeat.Reset();
        HostFeatureSource.Use(null);
        LicensedPlayerLimit.Maximum = this._previousMaximum;
        LoginAttemptGuard.Reset();
    }

    /// <summary>Older settings files without the flag load as allowed (<c>true</c>).</summary>
    [Test]
    public void HostSettings_DefaultsToAllowedAndLoadsOlderSettingsUnchanged()
    {
        var defaults = new HostSettings();
        Assert.That(defaults.AllowSameAccountInMultipleSeasons, Is.True);

        var loadedOld = JsonSerializer.Deserialize<HostSettings>("""{"WebPort":8080,"AdminPort":8095}""");
        Assert.That(loadedOld, Is.Not.Null);
        Assert.That(loadedOld!.AllowSameAccountInMultipleSeasons, Is.True);

        var loadedDisallowed = JsonSerializer.Deserialize<HostSettings>("""{"AllowSameAccountInMultipleSeasons":false}""");
        Assert.That(loadedDisallowed, Is.Not.Null);
        Assert.That(loadedDisallowed!.AllowSameAccountInMultipleSeasons, Is.False);
    }

    /// <summary>
    /// Every failure/exit path after acquiring a shared season claim releases it:
    /// account missing, join requirements, banned state, server full, player limit, and exception.
    /// </summary>
    /// <param name="failureKind">The failure path to exercise.</param>
    /// <returns>Async test task.</returns>
    [TestCase("account_missing")]
    [TestCase("join_requirements")]
    [TestCase("banned_state")]
    [TestCase("server_full")]
    [TestCase("player_limit")]
    [TestCase("exception")]
    public async Task LoginAction_EveryExitPathAfterClaim_ReleasesSharedClaimAsync(string failureKind)
    {
        var shared = new InMemorySeasonShared();
        ArenaShared.Current = shared;
        SeasonLoginTracker.Current = new SeasonLoginTracker(
            () => shared,
            () => HnmoSeasonInstance.SeasonNine,
            () => false,
            holder: "s9-holder");

        var account = new BasicModel.Account
        {
            LoginName = "exituser",
            State = failureKind == "banned_state" ? AccountState.Banned : AccountState.Normal,
        };

        var playerContext = new Mock<IPlayerContext> { DefaultValue = DefaultValue.Mock };
        playerContext
            .Setup(c => c.AuthenticateAsync("exituser", It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(failureKind == "banned_state" ? AccountState.Banned : AccountState.Normal);

        if (failureKind == "account_missing")
        {
            playerContext
                .Setup(c => c.GetAccountByLoginNameAsync("exituser", It.IsAny<CancellationToken>()))
                .ReturnsAsync((BasicModel.Account?)null);
        }
        else if (failureKind == "exception")
        {
            playerContext
                .Setup(c => c.GetAccountByLoginNameAsync("exituser", It.IsAny<CancellationToken>()))
                .ThrowsAsync(new InvalidOperationException("Simulated load error."));
        }
        else
        {
            playerContext
                .Setup(c => c.GetAccountByLoginNameAsync("exituser", It.IsAny<CancellationToken>()))
                .ReturnsAsync(account);
        }

        var loginServer = new LoginServer();
        var persistence = LoginTestSetup.CreatePersistence(playerContext.Object);
        var maxPlayers = failureKind == "server_full" ? (byte)0 : (byte)10;
        GameServerContext gameContext;
        if (failureKind == "join_requirements")
        {
            var gameConfig = new HNMO.Persistence.BasicModel.GameConfiguration();
            gameConfig.Maps.Add(new HNMO.Persistence.BasicModel.GameMapDefinition { TerrainData = new byte[ushort.MaxValue + 3] });
            var def = new HNMO.Persistence.BasicModel.GameServerDefinition
            {
                GameConfiguration = gameConfig,
                ServerConfiguration = new HNMO.Persistence.BasicModel.GameServerConfiguration { MaximumPlayers = maxPlayers },
            };
            def.JoinRequirements.Add(new HNMO.Persistence.BasicModel.AttributeRequirement
            {
                Attribute = new HNMO.Persistence.BasicModel.AttributeDefinition { Designation = "RequiredAttribute" },
                MinimumValue = 1,
            });
            var mapInitializer = new MapInitializer(gameConfig, NullLogger<MapInitializer>.Instance, NullDropGenerator.Instance, null);
            gameContext = new GameServerContext(
                def,
                new Mock<IGuildServer>().Object,
                new Mock<IEventPublisher>().Object,
                loginServer,
                new Mock<IFriendServer>().Object,
                persistence,
                mapInitializer,
                NullLoggerFactory.Instance,
                new PlugInManager(new List<PlugInConfiguration>(), NullLoggerFactory.Instance, null, null),
                NullDropGenerator.Instance,
                new ConfigurationChangeMediator());
            mapInitializer.PlugInManager = gameContext.PlugInManager;
            mapInitializer.PathFinderPool = gameContext.PathFinderPool;
        }
        else
        {
            gameContext = LoginTestSetup.CreateGameServerContext(persistence, loginServer, maximumPlayers: maxPlayers);
        }

        if (failureKind == "player_limit")
        {
            LicensedPlayerLimit.Maximum = 1;
            var filler = new LoginTestPlayer(gameContext);
            Assert.That(LicensedPlayerLimit.TryAdmit(filler, "someone_else"), Is.True);
        }

        await using (gameContext)
        {
            var player = new LoginTestPlayer(gameContext);
            await gameContext.AddPlayerAsync(player).ConfigureAwait(false);
            await player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);

            var action = new LoginAction();
            if (failureKind == "banned_state")
            {
                await action.LoginWithTicketAsync(player, "exituser", "ticket", () => ValueTask.FromResult(true)).ConfigureAwait(false);
            }
            else
            {
                await action.LoginAsync(player, "exituser", "pass").ConfigureAwait(false);
            }

            Assert.That(shared.ActiveRows("exituser"), Is.Empty, $"Shared claim must be released on '{failureKind}'.");
            Assert.That(player.ReleaseSharedSeasonClaim(), Is.Null);
        }
    }

    /// <summary>
    /// Bots and template accounts skip the shared season claim and are never refused even when another season holds that name.
    /// </summary>
    /// <param name="isBot">Whether the account is a bot.</param>
    /// <returns>Async test task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task LoginAction_BotsAndTemplates_SkipSharedClaimAndAreNotRefusedAsync(bool isBot)
    {
        var shared = new InMemorySeasonShared();
        shared.Seed("specialacc", HnmoSeasonInstance.SeasonSix, "other-holder", DateTime.UtcNow.AddMinutes(2));
        ArenaShared.Current = shared;
        SeasonLoginTracker.Current = new SeasonLoginTracker(
            () => shared,
            () => HnmoSeasonInstance.SeasonNine,
            () => false,
            holder: "s9-holder");

        var account = new HNMO.Persistence.BasicModel.Account
        {
            LoginName = "specialacc",
            IsBot = isBot,
            IsTemplate = !isBot,
        };

        var playerContext = new Mock<IPlayerContext> { DefaultValue = DefaultValue.Mock };
        playerContext.Setup(c => c.AuthenticateAsync("specialacc", It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(AccountState.Normal);
        playerContext.Setup(c => c.GetAccountByLoginNameAsync("specialacc", It.IsAny<CancellationToken>())).ReturnsAsync(account);

        var persistence = LoginTestSetup.CreatePersistence(playerContext.Object);
        await using var gameContext = LoginTestSetup.CreateGameServerContext(persistence, new LoginServer());
        var player = new LoginTestPlayer(gameContext);
        await gameContext.AddPlayerAsync(player).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);

        await new LoginAction().LoginAsync(player, "specialacc", "pass").ConfigureAwait(false);

        Mock.Get(player.ViewPlugIns.GetPlugIn<IShowLoginResultPlugIn>()!)
            .Verify(v => v.ShowLoginResultAsync(LoginResult.Ok), Times.Once);
        Assert.That(shared.ActiveRows("specialacc").Select(r => r.Season), Is.EqualTo(new[] { HnmoSeasonInstance.SeasonSix }));
    }

    /// <summary>
    /// When multi-season is not allowed and the shared database cannot be read, sign-in still succeeds and logs one warning.
    /// </summary>
    [Test]
    public void SeasonLoginTracker_NotAllowedAndDbUnavailable_AllowsLoginAndLogsOneWarning()
    {
        var shared = new Mock<IArenaShared>();
        shared.Setup(s => s.TryClaimSeasonLogin(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<TimeSpan>()))
            .Throws(new InvalidOperationException("DB unreachable"));
        var tracker = new SeasonLoginTracker(() => shared.Object, () => HnmoSeasonInstance.Classic, () => false, "h1");
        var logger = new Mock<ILogger>();

        var ok = tracker.TryAcquire("player1", logger.Object, out var claim);

        Assert.That(ok, Is.True);
        Assert.That(claim, Is.Null);
        logger.Verify(
            l => l.Log(
                LogLevel.Warning,
                It.IsAny<EventId>(),
                It.IsAny<It.IsAnyType>(),
                It.IsAny<Exception?>(),
                It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
            Times.Once);
    }

    /// <summary>
    /// When multi-season is allowed and the shared database throws, sign-in succeeds immediately without blocking.
    /// </summary>
    [Test]
    public void SeasonLoginTracker_AllowedAndDbThrows_AllowsLogin()
    {
        var shared = new Mock<IArenaShared>();
        shared.Setup(s => s.RecordSeasonLogin(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<TimeSpan>()))
            .Throws(new TimeoutException("Slow DB"));
        var tracker = new SeasonLoginTracker(() => shared.Object, () => HnmoSeasonInstance.Arena, () => true, "h1");

        var ok = tracker.TryAcquire("player1", null, out var claim);

        Assert.That(ok, Is.True);
        Assert.That(claim, Is.Not.Null);
    }

    /// <summary>
    /// Changing the host setting while an account is signed in to two seasons keeps both, and applies to the next sign-in.
    /// </summary>
    [Test]
    public async Task SeasonLoginTracker_SettingChangedWhileInTwoSeasons_KeepsBothAndAppliesToNextSignInAsync()
    {
        var shared = new InMemorySeasonShared();
        var allowMultiple = true;
        var s6 = new SeasonLoginTracker(() => shared, () => HnmoSeasonInstance.SeasonSix, () => allowMultiple, "h-s6");
        var s9 = new SeasonLoginTracker(() => shared, () => HnmoSeasonInstance.SeasonNine, () => allowMultiple, "h-s9");
        var arena = new SeasonLoginTracker(() => shared, () => HnmoSeasonInstance.Arena, () => allowMultiple, "h-arena");

        Assert.That(s6.TryAcquire("dualuser", null, out var claimS6), Is.True);
        Assert.That(s9.TryAcquire("dualuser", null, out var claimS9), Is.True);

        // Wait briefly for the async RecordSeasonLogin dispatches.
        await WaitUntilAsync(() => shared.ActiveRows("dualuser").Count == 2).ConfigureAwait(false);
        Assert.That(shared.ActiveRows("dualuser").Select(r => r.Season), Is.EquivalentTo(new[] { "s6", "s9" }));

        // Flip setting to "not allowed" while both sessions remain signed in.
        allowMultiple = false;
        s6.RenewActive();
        s9.RenewActive();
        Assert.That(shared.ActiveRows("dualuser").Select(r => r.Season), Is.EquivalentTo(new[] { "s6", "s9" }));

        // Next sign-in in a third season is refused.
        Assert.That(arena.TryAcquire("dualuser", null, out var claimArena), Is.False);
        Assert.That(claimArena, Is.Null);

        s6.Release(claimS6);
        s9.Release(claimS9);
        Assert.That(shared.ActiveRows("dualuser"), Is.Empty);
    }

    /// <summary>
    /// Releasing a stale claim whose generation was already replaced by a newer sign-in must not delete the newer session's row in the database.
    /// </summary>
    [Test]
    public void SeasonLoginTracker_ReleaseWithStaleGeneration_DoesNotDeleteNewerRowInDb()
    {
        var shared = new InMemorySeasonShared();
        var tracker = new SeasonLoginTracker(() => shared, () => HnmoSeasonInstance.SeasonSix, () => false, "s6-holder");

        Assert.That(tracker.TryAcquire("reloginuser", null, out var staleClaim), Is.True);
        Assert.That(tracker.TryAcquire("reloginuser", null, out var newerClaim), Is.True);
        Assert.That(staleClaim, Is.Not.Null);
        Assert.That(newerClaim, Is.Not.Null);

        tracker.Release(staleClaim);

        Assert.That(shared.ActiveRows("reloginuser").Select(r => r.Season), Is.EqualTo(new[] { HnmoSeasonInstance.SeasonSix }));
        tracker.Release(newerClaim);
        Assert.That(shared.ActiveRows("reloginuser"), Is.Empty);
    }

    /// <summary>
    /// When the initial sign-in write failed or was missed, <see cref="SeasonLoginTracker.RenewActive"/> upserts the active login.
    /// </summary>
    [Test]
    public async Task SeasonLoginTracker_RenewActive_UpsertsMissingRowForActiveLoginAsync()
    {
        var shared = new InMemorySeasonShared { ThrowOnRecord = true };
        var tracker = new SeasonLoginTracker(() => shared, () => HnmoSeasonInstance.SeasonNine, () => true, "s9-holder");

        Assert.That(tracker.TryAcquire("missedwrite", null, out var claim), Is.True);
        await Task.Delay(50).ConfigureAwait(false);
        Assert.That(shared.ActiveRows("missedwrite"), Is.Empty);

        tracker.RenewActive();
        Assert.That(shared.ActiveRows("missedwrite").Select(r => r.Season), Is.EqualTo(new[] { HnmoSeasonInstance.SeasonNine }));

        tracker.Release(claim);
        await WaitUntilAsync(() => shared.ActiveRows("missedwrite").Count == 0).ConfigureAwait(false);
    }

    /// <summary>
    /// When multi-season is allowed, <see cref="SeasonLoginTracker.Release"/> runs the database delete in the background
    /// so a slow database never blocks sign-out.
    /// </summary>
    /// <returns>Async test task.</returns>
    [Test]
    public async Task SeasonLoginTracker_AllowedRelease_RunsInBackgroundWithoutBlockingSignOutAsync()
    {
        using var releaseGate = new ManualResetEventSlim(false);
        using var releaseEntered = new ManualResetEventSlim(false);
        var shared = new InMemorySeasonShared
        {
            OnRelease = () =>
            {
                releaseEntered.Set();
                releaseGate.Wait(TimeSpan.FromSeconds(5));
            },
        };
        var tracker = new SeasonLoginTracker(() => shared, () => HnmoSeasonInstance.Classic, () => true, "classic-holder");

        Assert.That(tracker.TryAcquire("slowlogout", null, out var claim), Is.True);
        await WaitUntilAsync(() => shared.ActiveRows("slowlogout").Count == 1).ConfigureAwait(false);

        var sw = System.Diagnostics.Stopwatch.StartNew();
        tracker.Release(claim);
        sw.Stop();

        Assert.That(sw.ElapsedMilliseconds, Is.LessThan(500), "Allowed sign-out must not block waiting for the database.");
        Assert.That(releaseEntered.Wait(TimeSpan.FromSeconds(2)), Is.True);
        releaseGate.Set();
        await WaitUntilAsync(() => shared.ActiveRows("slowlogout").Count == 0).ConfigureAwait(false);
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        for (var i = 0; i < 40; i++)
        {
            if (condition())
            {
                return;
            }

            await Task.Delay(25).ConfigureAwait(false);
        }
    }

    private sealed class InMemorySeasonShared : IArenaShared
    {
        private readonly ConcurrentDictionary<(string Login, string Season), (string Holder, DateTime ExpiresAtUtc)> _rows = new();
        private readonly object _gate = new();

        public bool ThrowOnRecord { get; set; }

        public Action? OnRelease { get; set; }

        public int AddPoints(string login, int points, int dailyCap, string dayKey) => 0;

        public bool TrySpendPoints(string login, int points) => false;

        public void RefundPoints(string login, int points)
        {
        }

        public int GetPoints(string login) => 0;

        public void SetRating(string login, int rating)
        {
        }

        public int? GetRating(string login) => null;

        public IReadOnlyList<(string Reference, string Login, int Points, string Reason)> TakePoints(string? season = null, int max = 50) => [];

        public void Seed(string login, string season, string holder, DateTime expiresAtUtc)
        {
            this._rows[(login.Trim().ToLowerInvariant(), season)] = (holder, expiresAtUtc);
        }

        public IReadOnlyList<(string Season, string Holder)> ActiveRows(string login)
        {
            var key = login.Trim().ToLowerInvariant();
            var now = DateTime.UtcNow;
            return this._rows
                .Where(kv => kv.Key.Login == key && kv.Value.ExpiresAtUtc > now)
                .Select(kv => (kv.Key.Season, kv.Value.Holder))
                .ToList();
        }

        public SeasonLoginClaimResult TryClaimSeasonLogin(string login, string season, string holder, TimeSpan ttl)
        {
            var key = login.Trim().ToLowerInvariant();
            var now = DateTime.UtcNow;
            lock (this._gate)
            {
                if (this._rows.Any(kv => kv.Key.Login == key && kv.Key.Season != season && kv.Value.ExpiresAtUtc > now))
                {
                    return SeasonLoginClaimResult.HeldByOtherSeason;
                }

                this._rows[(key, season)] = (holder, now + ttl);
                return SeasonLoginClaimResult.Claimed;
            }
        }

        public void RecordSeasonLogin(string login, string season, string holder, TimeSpan ttl)
        {
            if (this.ThrowOnRecord)
            {
                throw new TimeoutException("Simulated busy DB.");
            }

            var key = login.Trim().ToLowerInvariant();
            lock (this._gate)
            {
                this._rows[(key, season)] = (holder, DateTime.UtcNow + ttl);
            }
        }

        public void ReleaseSeasonLogin(string login, string season, string holder)
        {
            this.OnRelease?.Invoke();
            var key = login.Trim().ToLowerInvariant();
            lock (this._gate)
            {
                if (this._rows.TryGetValue((key, season), out var current) && current.Holder == holder)
                {
                    this._rows.TryRemove((key, season), out _);
                }
            }
        }

        public void RenewSeasonLogins(string season, string holder, IReadOnlyCollection<string> logins, TimeSpan ttl)
        {
            var set = logins.Select(l => l.Trim().ToLowerInvariant()).ToHashSet(StringComparer.Ordinal);
            var now = DateTime.UtcNow;
            lock (this._gate)
            {
                foreach (var key in this._rows.Keys.Where(k => k.Season == season).ToList())
                {
                    if (this._rows.TryGetValue(key, out var val) && val.Holder == holder && !set.Contains(key.Login))
                    {
                        this._rows.TryRemove(key, out _);
                    }
                }

                foreach (var login in set)
                {
                    this._rows[(login, season)] = (holder, now + ttl);
                }
            }
        }
    }
}
