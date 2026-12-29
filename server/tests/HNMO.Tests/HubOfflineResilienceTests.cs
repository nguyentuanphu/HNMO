// <copyright file="HubOfflineResilienceTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Tests;

using System;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using HNMO.Interfaces;
using NUnit.Framework;

/// <summary>
/// Deterministic unit tests for <see cref="HubOfflineResilienceClient"/> (<c>HVR-110-OFFLINE-RESILIENCE</c>).
/// </summary>
[TestFixture]
public sealed class HubOfflineResilienceTests
{
    /// <summary>Verifies DNS failure, HTTP 503, and timeout fall back cleanly with cached state and EN/VI indicators.</summary>
    [Test]
    public async Task ProbeAsync_HandlesDnsFailure503AndTimeoutWithCachedFallbackAsync()
    {
        var handler = new StubHubHandler();
        using var http = new HttpClient(handler);
        var resilience = new HubOfflineResilienceClient(TimeSpan.FromMilliseconds(150));

        // 1. Seed cached last-known state via successful 200 response.
        handler.NextBehavior = _ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("{\"status\":\"ok\"}"),
        });
        var online = await resilience.ProbeAsync(http, "https://hub.example.invalid/api/health");
        Assert.That(online.IsOffline, Is.False);
        Assert.That(online.CachedPayloadJson, Is.EqualTo("{\"status\":\"ok\"}"));

        // 2. Simulate DNS failure (HttpRequestException wrapping SocketException).
        handler.NextBehavior = _ => throw new HttpRequestException("No such host is known.", new SocketException((int)SocketError.HostNotFound));
        var dnsFail = await resilience.ProbeAsync(http, "https://hub.example.invalid/api/health");
        Assert.That(dnsFail.IsOffline, Is.True);
        Assert.That(dnsFail.Status, Is.EqualTo(HubProbeStatus.OfflineUnreachable));
        Assert.That(dnsFail.CachedPayloadJson, Is.EqualTo("{\"status\":\"ok\"}"));
        Assert.That(dnsFail.IndicatorEn, Does.Contain("Offline mode"));
        Assert.That(dnsFail.IndicatorVi, Does.Contain("Chế độ ngoại tuyến"));

        // 3. Simulate HTTP 503 Service Unavailable.
        handler.NextBehavior = _ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        var http503 = await resilience.ProbeAsync(http, "https://hub.example.invalid/api/health");
        Assert.That(http503.IsOffline, Is.True);
        Assert.That(http503.Status, Is.EqualTo(HubProbeStatus.OfflineServerError));
        Assert.That(http503.HttpStatusCode, Is.EqualTo(503));
        Assert.That(http503.CachedPayloadJson, Is.EqualTo("{\"status\":\"ok\"}"));

        // 4. Simulate slow/hanging Hub hitting bounded timeout.
        handler.NextBehavior = async ct =>
        {
            await Task.Delay(TimeSpan.FromSeconds(5), ct);
            return new HttpResponseMessage(HttpStatusCode.OK);
        };
        var timedOut = await resilience.ProbeAsync(http, "https://hub.example.invalid/api/health");
        Assert.That(timedOut.IsOffline, Is.True);
        Assert.That(timedOut.Status, Is.EqualTo(HubProbeStatus.OfflineTimeout));
        Assert.That(timedOut.CachedPayloadJson, Is.EqualTo("{\"status\":\"ok\"}"));
        Assert.That(timedOut.IndicatorEn, Does.Contain("timed out"));
        Assert.That(timedOut.IndicatorVi, Does.Contain("quá thời gian"));
    }

    private sealed class StubHubHandler : HttpMessageHandler
    {
        public Func<CancellationToken, Task<HttpResponseMessage>> NextBehavior { get; set; } =
            _ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            this.NextBehavior(cancellationToken);
    }
}
