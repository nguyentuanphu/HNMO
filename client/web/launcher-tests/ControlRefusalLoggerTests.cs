// <copyright file="ControlRefusalLoggerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Launcher.Tests;

using System.Net;
using HNMO.Web;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using NUnit.Framework;

/// <summary>Unit tests for <see cref="ControlRefusalLogger"/> rate limiting and secret hygiene.</summary>
[TestFixture]
public sealed class ControlRefusalLoggerTests
{
    [Test]
    public void LogRefusal_LimitsToOneLinePerAddressAndReasonPerMinute_AndOmitsSecrets()
    {
        var clock = new ManualTimeProvider(new DateTimeOffset(2027, 1, 2, 3, 30, 0, TimeSpan.Zero));
        var refusalLogger = new ControlRefusalLogger(clock);
        var logger = new RecordingLogger();

        var ctx = MakeContext("100.64.0.10", "/api/control/v2/status", "?token=SUPER_SECRET_123", "Bearer TOP_SECRET_TOKEN");

        Assert.That(refusalLogger.LogRefusal(logger, ctx, ControlAccessDenyReason.Unauthorized), Is.True);
        // Same address + same reason inside 1 minute -> suppressed.
        clock.Advance(TimeSpan.FromSeconds(59));
        Assert.That(refusalLogger.LogRefusal(logger, ctx, ControlAccessDenyReason.Unauthorized), Is.False);

        // Different reason for same address -> logged immediately.
        Assert.That(refusalLogger.LogRefusal(logger, ctx, ControlAccessDenyReason.InsufficientRole), Is.True);

        // Same reason for different address -> logged immediately.
        var otherCtx = MakeContext("100.64.0.11", "/api/control/stop", "?code=SECRET_CODE", "Bearer OTHER_SECRET");
        Assert.That(refusalLogger.LogRefusal(logger, otherCtx, ControlAccessDenyReason.Unauthorized), Is.True);

        // Once 1 minute passes since the first Unauthorized log for 100.64.0.10 -> logged again.
        clock.Advance(TimeSpan.FromSeconds(2));
        Assert.That(refusalLogger.LogRefusal(logger, ctx, ControlAccessDenyReason.Unauthorized), Is.True);

        Assert.That(logger.Lines, Has.Count.EqualTo(4));
        Assert.Multiple(() =>
        {
            Assert.That(logger.Lines[0], Does.Contain("Unauthorized").And.Contain("/api/control/v2/status").And.Contain("100.64.0.10"));
            Assert.That(logger.Lines[1], Does.Contain("InsufficientRole").And.Contain("100.64.0.10"));
            Assert.That(logger.Lines[2], Does.Contain("Unauthorized").And.Contain("/api/control/stop").And.Contain("100.64.0.11"));
            foreach (var line in logger.Lines)
            {
                Assert.That(line, Does.Not.Contain("SUPER_SECRET_123"));
                Assert.That(line, Does.Not.Contain("TOP_SECRET_TOKEN"));
                Assert.That(line, Does.Not.Contain("SECRET_CODE"));
                Assert.That(line, Does.Not.Contain("OTHER_SECRET"));
            }
        });
    }

    private static HttpContext MakeContext(string ip, string path, string query, string authHeader)
    {
        var ctx = new DefaultHttpContext();
        ctx.Items[ControlAccessPolicy.RawRemoteIpItemKey] = IPAddress.Parse(ip);
        ctx.Request.Path = path;
        ctx.Request.QueryString = new QueryString(query);
        ctx.Request.Headers.Authorization = authHeader;
        return ctx;
    }

    private sealed class ManualTimeProvider(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;

        public override DateTimeOffset GetUtcNow() => this._now;

        public void Advance(TimeSpan delta) => this._now += delta;
    }

    private sealed class RecordingLogger : ILogger
    {
        public List<string> Lines { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            this.Lines.Add(formatter(state, exception));
        }
    }
}
