// <copyright file="LicencePickupServiceTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using HNMO.Interfaces;
using HNMO.Startup;
using Microsoft.Extensions.Logging;
using Moq;

/// <summary>
/// Verifies that <see cref="LicencePickupService"/> checks the licence file silently and applies once per real change.
/// </summary>
[TestFixture]
public sealed class LicencePickupServiceTests
{
    /// <summary>10 ticks with missing file and 10 ticks with unchanged file produce 0 applies and 0 log lines.</summary>
    [Test]
    public async Task MissingAndUnchangedFileDoNotApplyOrLogAsync()
    {
        var clock = new FakeClock(new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero));
        var state = LicencePickupService.LicenceFileState.Missing();
        var logger = new RecordingLogger();
        var licences = new Mock<IHostLicenseProvider>();
        licences.Setup(l => l.GetStatus(It.IsAny<string?>()))
            .Returns(new LicenseStatusInfo(10, "none", "machine", "license.hnmo", false));
        licences.Setup(l => l.Apply(It.IsAny<string?>()))
            .Returns(new LicenseStatusInfo(50, "ok", "machine", "license.hnmo", true, true, "Test"));

        var service = new LicencePickupService(licences.Object, logger, clock, _ => state);

        for (var i = 0; i < 10; i++)
        {
            await service.RunOnceAsync(clock.GetUtcNow().UtcDateTime).ConfigureAwait(false);
            clock.Advance(TimeSpan.FromSeconds(20));
        }

        licences.Verify(l => l.Apply(It.IsAny<string?>()), Times.Never);
        Assert.That(logger.Entries, Is.Empty);

        // Create file -> applies once, then 10 unchanged ticks -> 0 extra applies and 0 log lines.
        state = LicencePickupService.LicenceFileState.Present("HASH-1");
        await service.RunOnceAsync(clock.GetUtcNow().UtcDateTime).ConfigureAwait(false);
        licences.Verify(l => l.Apply(It.IsAny<string?>()), Times.Once);

        for (var i = 0; i < 10; i++)
        {
            clock.Advance(TimeSpan.FromSeconds(20));
            await service.RunOnceAsync(clock.GetUtcNow().UtcDateTime).ConfigureAwait(false);
        }

        licences.Verify(l => l.Apply(It.IsAny<string?>()), Times.Once);
        Assert.That(logger.Entries, Is.Empty);
    }

    /// <summary>Create, change, delete, and read-error each apply exactly once, and failed Apply retries.</summary>
    [Test]
    public async Task CreateChangeDeleteAndReadErrorEachApplyOnceAsync()
    {
        var clock = new FakeClock(new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero));
        var state = LicencePickupService.LicenceFileState.Missing();
        var logger = new RecordingLogger();
        var licences = new Mock<IHostLicenseProvider>();
        licences.Setup(l => l.GetStatus(It.IsAny<string?>()))
            .Returns(new LicenseStatusInfo(10, "none", "machine", "license.hnmo", false));
        var throwOnApply = false;
        licences.Setup(l => l.Apply(It.IsAny<string?>()))
            .Returns(() =>
            {
                if (throwOnApply)
                {
                    throw new IOException("locked");
                }

                return new LicenseStatusInfo(50, "ok", "machine", "license.hnmo", true, true, "Test");
            });

        var service = new LicencePickupService(licences.Object, logger, clock, _ => state);
        await service.RunOnceAsync(clock.GetUtcNow().UtcDateTime).ConfigureAwait(false);

        // Create
        state = LicencePickupService.LicenceFileState.Present("HASH-1");
        await service.RunOnceAsync(clock.GetUtcNow().UtcDateTime).ConfigureAwait(false);
        licences.Verify(l => l.Apply(It.IsAny<string?>()), Times.Exactly(1));

        // Change with transient Apply failure -> retries on next tick and succeeds once
        throwOnApply = true;
        state = LicencePickupService.LicenceFileState.Present("HASH-2");
        Assert.ThrowsAsync<IOException>(async () => await service.RunOnceAsync(clock.GetUtcNow().UtcDateTime).ConfigureAwait(false));
        throwOnApply = false;
        await service.RunOnceAsync(clock.GetUtcNow().UtcDateTime).ConfigureAwait(false);
        await service.RunOnceAsync(clock.GetUtcNow().UtcDateTime).ConfigureAwait(false);
        licences.Verify(l => l.Apply(It.IsAny<string?>()), Times.Exactly(3));

        // Delete
        state = LicencePickupService.LicenceFileState.Missing();
        await service.RunOnceAsync(clock.GetUtcNow().UtcDateTime).ConfigureAwait(false);
        await service.RunOnceAsync(clock.GetUtcNow().UtcDateTime).ConfigureAwait(false);
        licences.Verify(l => l.Apply(It.IsAny<string?>()), Times.Exactly(4));

        // Read error
        state = LicencePickupService.LicenceFileState.ReadError();
        await service.RunOnceAsync(clock.GetUtcNow().UtcDateTime).ConfigureAwait(false);
        await service.RunOnceAsync(clock.GetUtcNow().UtcDateTime).ConfigureAwait(false);
        licences.Verify(l => l.Apply(It.IsAny<string?>()), Times.Exactly(5));
        Assert.That(logger.Entries, Is.Empty);
    }

    private sealed class FakeClock(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;

        public override DateTimeOffset GetUtcNow() => this._now;

        public void Advance(TimeSpan delta) => this._now += delta;
    }

    private sealed class RecordingLogger : ILogger<LicencePickupService>
    {
        public List<string> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => this.Entries.Add(formatter(state, exception));
    }
}
