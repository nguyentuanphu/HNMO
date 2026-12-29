// <copyright file="Batch12ConnectLoginResilienceTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.DataModel.Entities;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.Tests.Players;
using HNMO.Interfaces;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Resilience tests for split-DB login validation, AccountBlocks refusals, lockout, concurrent double-login, and LicensedPlaces cap atomicity.</summary>
[TestFixture]
[NonParallelizable]
internal sealed class Batch12ConnectLoginResilienceTests
{
    /// <summary>Clears shared seat state after each test.</summary>
    [TearDown]
    public void TearDown() => LicensedPlaces.Instance.Clear();

    /// <summary>Verifies LicensedPlaces.TryAcquire enforces maxLicensedPlaces atomically across concurrent threads and across all 4 realms.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LicensedPlacesEnforcesCapAtomicallyAcrossRealmsAsync()
    {
        var places = new LicensedPlaces();
        var realms = new[] { RealmKind.Classic, RealmKind.SeasonSix, RealmKind.SeasonNine, RealmKind.Arena };
        var worlds = realms.Select(r => new PlayerWorld { Realm = r }).ToArray();
        var players = new List<Player>();
        try
        {
            for (var i = 0; i < 24; i++)
            {
                var world = worlds[i % worlds.Length];
                var (player, _) = await world.LogInAsync().ConfigureAwait(false);
                player.Account = new Model.Account { Id = Guid.NewGuid(), LoginName = $"cap_user_{i}" };
                players.Add(player);
            }

            // Race 24 distinct players across 4 realms against a hard cap of 5 seats.
            var results = new bool[players.Count];
            Parallel.For(0, players.Count, i => results[i] = places.TryAcquire(players[i], maxLicensedPlaces: 5));

            Assert.Multiple(() =>
            {
                Assert.That(results.Count(x => x), Is.EqualTo(5));
                Assert.That(places.TotalActiveCount, Is.EqualTo(5));
            });

            // Re-acquiring an already-seated account does not double-count.
            var firstWinner = players[Array.IndexOf(results, true)];
            Assert.That(places.TryAcquire(firstWinner, maxLicensedPlaces: 5), Is.True);
            Assert.That(places.TotalActiveCount, Is.EqualTo(5));

            // Releasing all players leaves strictly 0 seats.
            foreach (var p in players)
            {
                places.Release(p);
            }

            Assert.That(places.TotalActiveCount, Is.Zero);
        }
        finally
        {
            foreach (var p in players)
            {
                await p.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    /// <summary>Verifies LoginAction rejects wrong passwords, locks out repeated failures, rejects empty credentials, refuses blocked accounts, and leaks zero seats.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LoginActionWrongPasswordLockoutBlockAndEmptyCredentialsLeakZeroSeatsAsync()
    {
        var world = new PlayerWorld();
        var blocks = new AccountBlocks();
        world.AccountBlocks = blocks;
        world.LoginRules = new LoginRules();
        world.Servers.Answers[nameof(ILoginServer.TryLoginAsync)] = _ => true;
        var activeSeats = new LicensedPlaces();
        world.LicensedPlaces = activeSeats;

        var passwordHash = BCrypt.Net.BCrypt.HashPassword("StrongPass1!", 4);
        using (var ctx = world.PersistenceContextProvider.CreateNewPlayerContext(world.Configuration))
        {
            var normal = ctx.CreateNew<Account>();
            normal.LoginName = "split_ok";
            normal.PasswordHash = passwordHash;
            normal.State = AccountState.Normal;

            var banned = ctx.CreateNew<Account>();
            banned.LoginName = "split_ban";
            banned.PasswordHash = passwordHash;
            banned.State = AccountState.Normal;
            await ctx.SaveChangesAsync().ConfigureAwait(false);
        }

        await blocks.AddRecordAsync("split_ban", new AccountBlock("Banned", "Bị khóa", "gm", world.Clock.UtcNow.AddHours(2)) { Kind = BlockKind.Account }, world.Clock.UtcNow).ConfigureAwait(false);

        var action = new LoginAction();

        // Empty / invalid credentials fail cleanly with zero seats leaked.
        var (pEmpty, vEmpty) = await ConnectAtLoginScreenAsync(world).ConfigureAwait(false);
        await using (pEmpty.ConfigureAwait(false))
        {
            await action.LoginAsync(pEmpty, string.Empty, string.Empty).ConfigureAwait(false);
            Assert.That(pEmpty.Account, Is.Null);
            Assert.That(activeSeats.TotalActiveCount, Is.Zero);
            _ = vEmpty;
        }

        // Blocked account is refused cleanly with zero seats leaked.
        var (pBan, vBan) = await ConnectAtLoginScreenAsync(world).ConfigureAwait(false);
        await using (pBan.ConfigureAwait(false))
        {
            await action.LoginAsync(pBan, "split_ban", "StrongPass1!").ConfigureAwait(false);
            Assert.That(pBan.Account, Is.Null);
            Assert.That(pBan.PlayerState.CurrentState, Is.EqualTo(PlayerState.LoginScreen));
            Assert.That(activeSeats.TotalActiveCount, Is.Zero);
            _ = vBan;
        }

        // Repeated wrong passwords trigger LoginRules lockout.
        var (pLock, _) = await ConnectAtLoginScreenAsync(world).ConfigureAwait(false);
        await using (pLock.ConfigureAwait(false))
        {
            for (var i = 0; i < 6; i++)
            {
                await action.LoginAsync(pLock, "split_ok", "WrongPass!").ConfigureAwait(false);
            }

            Assert.That(world.LoginRules.IsLocked(pLock, "split_ok"), Is.True);
            await action.LoginAsync(pLock, "split_ok", "StrongPass1!").ConfigureAwait(false);
            Assert.That(pLock.Account, Is.Null);
            Assert.That(activeSeats.TotalActiveCount, Is.Zero);
        }
    }

    /// <summary>Verifies rapid concurrent login, double-login refusal, failure, disconnect, and re-login cycles always return LicensedPlaces and session state to 0.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RapidLoginLogoutReLoginCyclesNeverLeakSeatsOrSessionsAsync()
    {
        var world = new PlayerWorld();
        var activeSeats = new LicensedPlaces();
        world.LicensedPlaces = activeSeats;
        var activeSessions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var sessionLock = new object();

        world.Servers.Answers[nameof(ILoginServer.TryLoginAsync)] = args =>
        {
            var login = (string)args[0]!;
            lock (sessionLock)
            {
                return activeSessions.Add(login);
            }
        };
        world.Servers.Answers[nameof(ILoginServer.LogOffAsync)] = args =>
        {
            var login = (string)args[0]!;
            lock (sessionLock)
            {
                activeSessions.Remove(login);
            }

            return ValueTask.CompletedTask;
        };

        var hash = BCrypt.Net.BCrypt.HashPassword("CyclePass1!", 4);
        using (var ctx = world.PersistenceContextProvider.CreateNewPlayerContext(world.Configuration))
        {
            for (var i = 0; i < 5; i++)
            {
                var acc = ctx.CreateNew<Account>();
                acc.LoginName = $"cycle_acc_{i}";
                acc.PasswordHash = hash;
                acc.State = AccountState.Normal;
            }

            await ctx.SaveChangesAsync().ConfigureAwait(false);
        }

        var action = new LoginAction();
        for (var round = 0; round < 5; round++)
        {
            var loginName = $"cycle_acc_{round}";
            var (p1, _) = await ConnectAtLoginScreenAsync(world).ConfigureAwait(false);
            var (p2, _) = await ConnectAtLoginScreenAsync(world).ConfigureAwait(false);

            await action.LoginAsync(p1, loginName, "CyclePass1!").ConfigureAwait(false);
            Assert.That(p1.PlayerState.CurrentState, Is.EqualTo(PlayerState.Authenticated));
            Assert.That(activeSeats.TotalActiveCount, Is.EqualTo(1));

            // Concurrent second login for same account is refused without stealing the seat.
            await action.LoginAsync(p2, loginName, "CyclePass1!").ConfigureAwait(false);
            Assert.That(p2.PlayerState.CurrentState, Is.EqualTo(PlayerState.LoginScreen));
            Assert.That(p2.Account, Is.Null);
            Assert.That(activeSeats.TotalActiveCount, Is.EqualTo(1));

            // Disconnecting p1 frees both the LoginServer session and LicensedPlaces seat.
            await p1.DisposeAsync().ConfigureAwait(false);
            await p2.DisposeAsync().ConfigureAwait(false);
            Assert.That(activeSeats.TotalActiveCount, Is.Zero);
            lock (sessionLock)
            {
                Assert.That(activeSessions, Is.Empty);
            }

            // Re-login succeeds immediately after clean release.
            var (p3, _) = await ConnectAtLoginScreenAsync(world).ConfigureAwait(false);
            await action.LoginAsync(p3, loginName, "CyclePass1!").ConfigureAwait(false);
            Assert.That(p3.PlayerState.CurrentState, Is.EqualTo(PlayerState.Authenticated));
            Assert.That(activeSeats.TotalActiveCount, Is.EqualTo(1));
            await p3.DisposeAsync().ConfigureAwait(false);
            Assert.That(activeSeats.TotalActiveCount, Is.Zero);
        }
    }

    private static async Task<(Player Player, Players.PlayerViews Views)> ConnectAtLoginScreenAsync(PlayerWorld world)
    {
        var views = new Players.PlayerViews();
        var player = new Player(world, views, world.Random);
        views.Player = player;
        await player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
        return (player, views);
    }
}
