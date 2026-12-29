// <copyright file="LoginServerVectorTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.SmallServers.Tests;

using HNMO.LoginServer;
using NUnit.Framework;

[TestFixture]
public sealed class LoginServerVectorTests
{
    public static readonly string[] VectorIds =
    [
        "ls-login-first-succeeds",
        "ls-duplicate-login-same-server-rejected",
        "ls-duplicate-login-other-server-case-insensitive",
        "ls-logoff-wrong-server-keeps-login",
        "ls-logoff-matching-server-allows-relogin",
        "ls-reserve-id-lte-255-throws",
        "ls-reserve-id-256-accepted-and-blocks-login",
        "ls-reserve-same-id-refreshes-ttl",
        "ls-reserve-expiry-boundary-exact-5-min-expired",
        "ls-expired-lease-replaced-and-old-release-ignored",
        "ls-reserve-rejected-when-connected",
        "ls-release-matching-id-clears-immediately",
        "ls-snapshot-is-copy-with-default-comparer",
        "ls-cross-realm-independent-instances",
    ];

    [Test]
    public async Task Vector_LsLoginFirstSucceeds()
    {
        var sut = new LoginServer();
        var loggedIn = await sut.TryLoginAsync("PlayerOne", 1);
        var snapshot = await sut.GetSnapshotAsync();

        Assert.That(loggedIn, Is.True);
        Assert.That(snapshot, Has.Count.EqualTo(1));
        Assert.That(snapshot["PlayerOne"], Is.EqualTo((byte)1));
    }

    [Test]
    public async Task Vector_LsDuplicateLoginSameServerRejected()
    {
        var sut = new LoginServer();
        var first = await sut.TryLoginAsync("account", 1);
        var second = await sut.TryLoginAsync("account", 1);
        var snapshot = await sut.GetSnapshotAsync();

        Assert.That(first, Is.True);
        Assert.That(second, Is.False);
        Assert.That(snapshot["account"], Is.EqualTo((byte)1));
    }

    [Test]
    public async Task Vector_LsDuplicateLoginOtherServerCaseInsensitive()
    {
        var sut = new LoginServer();
        var first = await sut.TryLoginAsync("Account", 1);
        var second = await sut.TryLoginAsync("account", 2);
        var snapshot = await sut.GetSnapshotAsync();

        Assert.That(first, Is.True);
        Assert.That(second, Is.False);
        Assert.That(snapshot["Account"], Is.EqualTo((byte)1));
    }

    [Test]
    public async Task Vector_LsLogoffWrongServerKeepsLogin()
    {
        var sut = new LoginServer();
        Assert.That(await sut.TryLoginAsync("account", 1), Is.True);
        await sut.LogOffAsync("account", 2);
        Assert.That(await sut.TryLoginAsync("account", 2), Is.False);

        var snapshot = await sut.GetSnapshotAsync();
        Assert.That(snapshot["account"], Is.EqualTo((byte)1));
    }

    [Test]
    public async Task Vector_LsLogoffMatchingServerAllowsRelogin()
    {
        var sut = new LoginServer();
        Assert.That(await sut.TryLoginAsync("account", 1), Is.True);
        await sut.LogOffAsync("ACCOUNT", 1);
        Assert.That(await sut.TryLoginAsync("account", 2), Is.True);

        var snapshot = await sut.GetSnapshotAsync();
        Assert.That(snapshot["account"], Is.EqualTo((byte)2));
    }

    [Test]
    public void Vector_LsReserveIdLte255Throws()
    {
        var sut = new LoginServer();
        int[] invalidIds = [-1, 0, 1, 255];
        foreach (var invalidId in invalidIds)
        {
            Assert.ThrowsAsync<ArgumentOutOfRangeException>(async () =>
                await sut.TryReserveAccountAsync("account", invalidId));
        }
    }

    [Test]
    public async Task Vector_LsReserveId256AcceptedAndBlocksLogin()
    {
        var clock = new AdjustableClock(DateTimeOffset.Parse("2026-12-21T00:00:00Z"));
        var sut = new LoginServer(clock);

        Assert.That(await sut.TryReserveAccountAsync("account", 256), Is.True);
        clock.Advance(TimeSpan.FromMinutes(1));
        Assert.That(await sut.TryLoginAsync("account", 1), Is.False);
        Assert.That(await sut.GetSnapshotAsync(), Is.Empty);
    }

    [Test]
    public async Task Vector_LsReserveSameIdRefreshesTtl()
    {
        var clock = new AdjustableClock(DateTimeOffset.Parse("2026-12-21T00:00:00Z"));
        var sut = new LoginServer(clock);

        Assert.That(await sut.TryReserveAccountAsync("account", 1000), Is.True);
        clock.Advance(TimeSpan.FromMinutes(4));
        Assert.That(await sut.TryReserveAccountAsync("account", 1000), Is.True);
        clock.Advance(TimeSpan.FromMinutes(4));
        Assert.That(await sut.TryLoginAsync("account", 1), Is.False);
        clock.Advance(TimeSpan.FromMinutes(1));
        Assert.That(await sut.TryLoginAsync("account", 1), Is.True);
    }

    [Test]
    public async Task Vector_LsReserveExpiryBoundaryExact5MinExpired()
    {
        var clock = new AdjustableClock(DateTimeOffset.Parse("2026-12-21T00:00:00Z"));
        var sut = new LoginServer(clock);

        Assert.That(await sut.TryReserveAccountAsync("account", 1000), Is.True);
        clock.Advance(TimeSpan.FromMinutes(5));
        Assert.That(await sut.TryLoginAsync("account", 1), Is.True);
    }

    [Test]
    public async Task Vector_LsExpiredLeaseReplacedAndOldReleaseIgnored()
    {
        var t0 = DateTimeOffset.Parse("2026-12-21T00:00:00Z");
        var clock = new AdjustableClock(t0);
        var sut = new LoginServer(clock);

        Assert.That(await sut.TryReserveAccountAsync("account", 1000), Is.True);

        clock.SetUtc(t0.AddMinutes(1));
        Assert.That(await sut.TryLoginAsync("account", 1), Is.False);

        clock.SetUtc(t0.AddMinutes(6));
        Assert.That(await sut.TryReserveAccountAsync("account", 1001), Is.True);
        await sut.ReleaseAccountReservationAsync("account", 1000);
        Assert.That(await sut.TryLoginAsync("account", 1), Is.False);

        clock.SetUtc(t0.AddMinutes(12));
        Assert.That(await sut.TryLoginAsync("account", 1), Is.True);

        clock.SetUtc(t0.AddMinutes(22));
        Assert.That(await sut.TryLoginAsync("account", 2), Is.False);
    }

    [Test]
    public async Task Vector_LsReserveRejectedWhenConnected()
    {
        var sut = new LoginServer();
        Assert.That(await sut.TryLoginAsync("account", 1), Is.True);
        Assert.That(await sut.TryReserveAccountAsync("account", 500), Is.False);
    }

    [Test]
    public async Task Vector_LsReleaseMatchingIdClearsImmediately()
    {
        var clock = new AdjustableClock(DateTimeOffset.Parse("2026-12-21T00:00:00Z"));
        var sut = new LoginServer(clock);

        Assert.That(await sut.TryReserveAccountAsync("account", 500), Is.True);
        await sut.ReleaseAccountReservationAsync("ACCOUNT", 500);
        Assert.That(await sut.TryLoginAsync("account", 1), Is.True);
    }

    [Test]
    public async Task Vector_LsSnapshotIsCopyWithDefaultComparer()
    {
        var sut = new LoginServer();
        Assert.That(await sut.TryLoginAsync("Alice", 3), Is.True);

        var snapshot = await sut.GetSnapshotAsync();
        Assert.That(snapshot.ContainsKey("Alice"), Is.True);
        Assert.That(snapshot.ContainsKey("alice"), Is.False);

        snapshot["Injected"] = 9;
        snapshot.Remove("Alice");

        var secondSnapshot = await sut.GetSnapshotAsync();
        Assert.That(secondSnapshot.ContainsKey("Alice"), Is.True);
        Assert.That(secondSnapshot.ContainsKey("Injected"), Is.False);
    }

    [Test]
    public async Task Vector_LsCrossRealmIndependentInstances()
    {
        var s6 = new LoginServer();
        var s9 = new LoginServer();
        var arena = new LoginServer();
        var classic = new LoginServer();

        Assert.That(await s6.TryLoginAsync("shared", 0), Is.True);
        Assert.That(await s9.TryLoginAsync("shared", 0), Is.True);
        Assert.That(await arena.TryLoginAsync("shared", 0), Is.True);
        Assert.That(await classic.TryLoginAsync("shared", 0), Is.True);
    }

    [Test]
    public async Task Concurrency_ParallelLoginsAndReservationsAllowExactlyOneWinner()
    {
        var sut = new LoginServer();
        using var gate = new ManualResetEventSlim(false);

        var loginTasks = Enumerable.Range(0, 32).Select(idx => Task.Run(async () =>
        {
            gate.Wait();
            return await sut.TryLoginAsync(idx % 2 == 0 ? "HeroAcct" : "heroacct", (byte)(idx % 4));
        }));

        var reserveTasks = Enumerable.Range(0, 32).Select(idx => Task.Run(async () =>
        {
            gate.Wait();
            return await sut.TryReserveAccountAsync("HEROACCT", 300 + idx);
        }));

        var allTasks = loginTasks.Concat(reserveTasks).ToArray();
        gate.Set();

        var outcomes = await Task.WhenAll(allTasks);
        Assert.That(outcomes.Count(static won => won), Is.EqualTo(1));
    }

    [Test]
    public async Task LogOff_DoesNotClearActiveReservation()
    {
        var clock = new AdjustableClock(DateTimeOffset.Parse("2026-12-21T00:00:00Z"));
        var sut = new LoginServer(clock);

        Assert.That(await sut.TryReserveAccountAsync("AdminTarget", 777), Is.True);
        await sut.LogOffAsync("AdminTarget", 1);
        Assert.That(await sut.TryLoginAsync("AdminTarget", 1), Is.False);
    }

    [Test]
    public async Task MultiCycleReserveReleaseAndExpiryAreIdempotentAsync()
    {
        var clock = new AdjustableClock(DateTimeOffset.Parse("2026-12-21T00:00:00Z"));
        var sut = new LoginServer(clock);

        // Releasing an unknown reservation is a safe no-op.
        await sut.ReleaseAccountReservationAsync("nobody", 999);
        Assert.That(await sut.TryLoginAsync("nobody", 1), Is.True);
        await sut.LogOffAsync("nobody", 1);

        // Cycle 1: reserve -> release twice (idempotent) -> login -> logoff.
        Assert.That(await sut.TryReserveAccountAsync("cycleAcct", 400), Is.True);
        await sut.ReleaseAccountReservationAsync("cycleAcct", 400);
        await sut.ReleaseAccountReservationAsync("cycleAcct", 400);
        Assert.That(await sut.TryLoginAsync("cycleAcct", 2), Is.True);
        await sut.LogOffAsync("cycleAcct", 2);

        // Cycle 2: reserve -> expire at 5m -> release expired (no-op) -> re-reserve with new id.
        Assert.That(await sut.TryReserveAccountAsync("cycleAcct", 401), Is.True);
        clock.Advance(TimeSpan.FromMinutes(5));
        await sut.ReleaseAccountReservationAsync("cycleAcct", 401);
        Assert.That(await sut.TryReserveAccountAsync("cycleAcct", 402), Is.True);
        Assert.That(await sut.TryLoginAsync("cycleAcct", 3), Is.False);

        // Cycle 3: release active lease -> login allowed.
        await sut.ReleaseAccountReservationAsync("CYCLEACCT", 402);
        Assert.That(await sut.TryLoginAsync("cycleAcct", 3), Is.True);
    }
}
