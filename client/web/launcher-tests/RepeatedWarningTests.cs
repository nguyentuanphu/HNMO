using NUnit.Framework;

namespace HNMO.Launcher.Tests;

/// <summary>The log of a host with closed seasons must not fill up with the same warning.</summary>
[TestFixture]
public class RepeatedWarningTests
{
    /// <summary>The same warning is written once per hour, a different one at once.</summary>
    [Test]
    public void SameWarningIsWrittenOncePerInterval()
    {
        var clock = new Clock();
        var warning = new RepeatedWarning(clock, TimeSpan.FromHours(1));

        Assert.That(warning.ShouldLog(44506, "closed"), Is.True);
        clock.Now += TimeSpan.FromSeconds(7);
        Assert.That(warning.ShouldLog(44506, "closed"), Is.False);
        Assert.That(warning.ShouldLog(44706, "closed"), Is.True);
        Assert.That(warning.ShouldLog(44506, "another reason"), Is.True);
        clock.Now += TimeSpan.FromHours(1);
        Assert.That(warning.ShouldLog(44506, "closed"), Is.True);
        Assert.That(warning.ShouldLog(44506, "closed"), Is.False);
    }

    /// <summary>Somebody who asks for every port can't fill the memory, and new warnings are still written.</summary>
    [Test]
    public void MemoryHasAnEnd()
    {
        var warning = new RepeatedWarning(new Clock(), TimeSpan.FromHours(1));
        for (var port = 1; port <= RepeatedWarning.MaximumRemembered * 3; port++)
        {
            Assert.That(warning.ShouldLog(port, "closed"), Is.True);
        }
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UnixEpoch;

        public override DateTimeOffset GetUtcNow() => this.Now;
    }
}
