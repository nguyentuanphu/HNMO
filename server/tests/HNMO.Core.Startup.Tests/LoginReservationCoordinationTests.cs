// <copyright file="LoginReservationCoordinationTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using HNMO.GameLogic.Tests.Players;
using HNMO.Interfaces;
using HNMO.LoginServer;

/// <summary>Verifies coordination between <see cref="LoginServer"/> and <see cref="InMemoryEventPublisher"/> across duplicate login, logoff, and reservation leases.</summary>
[TestFixture]
internal sealed class LoginReservationCoordinationTests
{
    /// <summary>Duplicate logins publish <c>PlayerAlreadyLoggedInAsync</c>, mismatched logoffs keep sessions active, and admin reservations block login until released or expired.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DuplicateLoginLogOffAndReservationCoordinateAsync()
    {
        var log = new List<string>();
        var clock = new ManualTimeProvider(new DateTimeOffset(2026, 12, 29, 0, 0, 0, TimeSpan.Zero));
        var logins = new LoginServer(clock);
        var others = OtherServers.Create();
        var gs0 = FakeServer<IFakeGameServer>.Make(0, log);
        var gs1 = FakeServer<IFakeGameServer>.Make(1, log);
        var publisher = new InMemoryEventPublisher(
            new Dictionary<int, IGameServer> { [0] = gs0.Server, [1] = gs1.Server },
            others.Friends,
            others.Guilds,
            [],
            new TestLogger<InMemoryEventPublisher>());

        // First login succeeds.
        Assert.That(await logins.TryLoginAsync("hero", 0).ConfigureAwait(false), Is.True);

        // Duplicate login on server 1 fails and broadcasts PlayerAlreadyLoggedInAsync to all servers.
        Assert.That(await logins.TryLoginAsync("HERO", 1).ConfigureAwait(false), Is.False);
        await publisher.PlayerAlreadyLoggedInAsync(1, "hero").ConfigureAwait(false);
        Assert.That(log, Is.EqualTo(new[] { "0: PlayerAlreadyLoggedInAsync 1 hero", "1: PlayerAlreadyLoggedInAsync 1 hero" }));

        // Logoff from wrong server keeps session active; matching server frees account.
        await logins.LogOffAsync("hero", 1).ConfigureAwait(false);
        Assert.That(await logins.TryLoginAsync("hero", 1).ConfigureAwait(false), Is.False);
        await logins.LogOffAsync("hero", 0).ConfigureAwait(false);

        // Admin reservation blocks logins until released, and a second lease expires after 5 minutes.
        Assert.That(await logins.TryReserveAccountAsync("hero", 300).ConfigureAwait(false), Is.True);
        Assert.That(await logins.TryLoginAsync("hero", 1).ConfigureAwait(false), Is.False);
        await logins.ReleaseAccountReservationAsync("hero", 300).ConfigureAwait(false);
        Assert.That(await logins.TryLoginAsync("hero", 1).ConfigureAwait(false), Is.True);
        await logins.LogOffAsync("hero", 1).ConfigureAwait(false);

        Assert.That(await logins.TryReserveAccountAsync("hero", 301).ConfigureAwait(false), Is.True);
        clock.Advance(TimeSpan.FromMinutes(5));
        Assert.That(await logins.TryLoginAsync("hero", 0).ConfigureAwait(false), Is.True);
    }

    private sealed class ManualTimeProvider(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;

        public override DateTimeOffset GetUtcNow() => this._now;

        public void Advance(TimeSpan delta) => this._now += delta;
    }
}
