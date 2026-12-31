// <copyright file="AccountGuessGuardTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Bridge;

/// <summary>Password guessing on the website is stopped per account, not only per address (audit 2.8).</summary>
[TestFixture]
public class AccountGuessGuardTests
{
    /// <summary>Ten refused passwords lock the account for 15 minutes; it unlocks on its own.</summary>
    [Test]
    public void TenFailuresLockTheAccountForAWhile()
    {
        var clock = new ManualClock(new DateTimeOffset(2026, 11, 19, 14, 0, 0, TimeSpan.Zero));
        var guard = new AccountGuessGuard(clock);
        for (var i = 1; i < AccountGuessGuard.MaximumFailures; i++)
        {
            Assert.That(guard.RecordFailure("test1"), Is.False);
        }

        Assert.That(guard.IsLocked("TEST1"), Is.False);
        Assert.That(guard.RecordFailure("test1"), Is.True);
        Assert.That(guard.IsLocked("test1"), Is.True);
        Assert.That(guard.IsLocked("test2"), Is.False, "other accounts are not affected");

        guard.RecordSuccess("test1");
        Assert.That(guard.IsLocked("test1"), Is.True, "a right password during the lock doesn't lift it");

        clock.Now += AccountGuessGuard.LockTime + TimeSpan.FromSeconds(1);
        Assert.That(guard.IsLocked("test1"), Is.False);
    }

    /// <summary>Failures spread over more than the window don't add up; a right password forgets them.</summary>
    [Test]
    public void OldFailuresAndARightPasswordDontCount()
    {
        var clock = new ManualClock(new DateTimeOffset(2026, 11, 19, 14, 0, 0, TimeSpan.Zero));
        var guard = new AccountGuessGuard(clock);
        for (var i = 0; i < AccountGuessGuard.MaximumFailures - 1; i++)
        {
            guard.RecordFailure("a");
        }

        clock.Now += AccountGuessGuard.Window + TimeSpan.FromSeconds(1);
        Assert.That(guard.RecordFailure("a"), Is.False, "the window started again");

        for (var i = 0; i < AccountGuessGuard.MaximumFailures - 2; i++)
        {
            guard.RecordFailure("a");
        }

        guard.RecordSuccess("a");
        Assert.That(guard.RecordFailure("a"), Is.False, "forgotten after a right password");
    }

    /// <summary>Guessing from other addresses doesn't lock out the owner, whose address is counted on its own.</summary>
    [Test]
    public void GuessingByOthersDoesntLockTheOwnerOut()
    {
        var clock = new ManualClock(new DateTimeOffset(2026, 11, 19, 14, 0, 0, TimeSpan.Zero));
        var guard = new AccountGuessGuard(clock);
        var owner = System.Net.IPAddress.Parse("192.0.2.1");
        var other = System.Net.IPAddress.Parse("198.51.100.1");
        guard.RecordSuccess("a", owner);
        for (var i = 0; i < AccountGuessGuard.MaximumFailures; i++)
        {
            guard.RecordFailure("a", other);
        }

        Assert.That(guard.IsLocked("a", other), Is.True);
        Assert.That(guard.IsLocked("a", System.Net.IPAddress.Parse("203.0.113.1")), Is.True, "the lock counts for all unknown addresses");
        Assert.That(guard.IsLocked("a", owner), Is.False);
        Assert.That(guard.IsLocked("b", owner), Is.False);

        for (var i = 0; i < AccountGuessGuard.MaximumFailures; i++)
        {
            guard.RecordFailure("a", owner);
        }

        Assert.That(guard.IsLocked("a", owner), Is.True, "the owner's address can't guess endlessly either");
        clock.Now += AccountGuessGuard.KnownAddressTime + TimeSpan.FromSeconds(1);
        guard.RecordFailure("a", owner);
        Assert.That(guard.IsLocked("a", owner), Is.False);
    }

    /// <summary>A sign-in with Google doesn't prove the password of the login name in the request.</summary>
    /// <param name="path">The path of the request.</param>
    /// <param name="isLocked">Whether the account is locked after nine failures, this request and one more failure.</param>
    [TestCase("/portal/google", true)]
    [TestCase("/portal/account/overview", false)]
    public async Task OnlyTheRightPasswordForgetsFailuresAsync(string path, bool isLocked)
    {
        var guard = new AccountGuessGuard(TimeProvider.System);
        for (var i = 1; i < AccountGuessGuard.MaximumFailures; i++)
        {
            guard.RecordFailure("a");
        }

        var context = new Microsoft.AspNetCore.Http.DefaultHttpContext();
        var body = "{\"loginName\":\"a\"}"u8.ToArray();
        context.Request.Method = "POST";
        context.Request.Path = path;
        context.Request.ContentType = "application/json";
        context.Request.ContentLength = body.Length;
        context.Request.Body = new System.IO.MemoryStream(body);
        await AccountGuessGuard.InvokeWithBodyLimitAsync(context, () => Task.CompletedTask, guard: guard).ConfigureAwait(false);

        Assert.That(guard.RecordFailure("a"), Is.EqualTo(isLocked));
    }

    private sealed class ManualClock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;

        public override DateTimeOffset GetUtcNow() => this.Now;
    }
}
