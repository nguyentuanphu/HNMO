// <copyright file="UpnpPortForwardingServiceTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Http;
using NUnit.Framework;

/// <summary>
/// Unit tests for the AdminPanel <see cref="UpnpPortForwardingService"/> Bridge loopback client.
/// </summary>
[TestFixture]
public sealed class UpnpPortForwardingServiceTests
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>Missing HNMO_LAUNCHER_WEB_PORT or token returns upnpLauncherUnavailable snapshot in EN and VI.</summary>
    [Test]
    public async Task MissingBridgeEnvReturnsLauncherUnavailableAsync()
    {
        var service = new UpnpPortForwardingService(
            CreateHostAccessor(),
            handlerFactory: () => new StubHandler((_, _) => throw new AssertionException("Should not call HTTP")),
            envReader: _ => null);

        var status = await service.GetStatusAsync();
        var ports = await service.ResolveEligiblePortsAsync();
        var applied = await service.ApplyAsync(new UpnpApplyOptions(true, AcknowledgeIpExposure: true));

        Assert.That(status.ErrorCode, Is.EqualTo(UpnpErrorCodes.LauncherUnavailable));
        Assert.That(status.State, Is.EqualTo(UpnpServiceState.Unavailable));
        Assert.That(status.MessageEn, Is.Not.Null.And.Not.Empty);
        Assert.That(status.MessageVi, Is.Not.Null.And.Not.Empty);
        Assert.That(ports, Is.Empty);
        Assert.That(applied.ErrorCode, Is.EqualTo(UpnpErrorCodes.LauncherUnavailable));
    }

    /// <summary>Unreachable Bridge loopback request returns upnpLauncherUnavailable without throwing.</summary>
    [Test]
    public async Task UnreachableBridgeReturnsLauncherUnavailableAsync()
    {
        var env = new Dictionary<string, string?>
        {
            [HostSettingsStore.LauncherWebPortVariableName] = "8080",
            ["HNMO_HOST_SETUP_TOKEN"] = "test-token",
        };
        var service = new UpnpPortForwardingService(
            CreateHostAccessor(),
            handlerFactory: () => new StubHandler((_, _) => throw new HttpRequestException("Connection refused")),
            envReader: key => env.TryGetValue(key, out var val) ? val : null);

        var status = await service.RefreshAsync();

        Assert.That(status.ErrorCode, Is.EqualTo(UpnpErrorCodes.LauncherUnavailable));
        Assert.That(status.State, Is.EqualTo(UpnpServiceState.Unavailable));
    }

    /// <summary>Forwarded/non-host requests are refused with upnpHostOnly before making any Bridge call.</summary>
    [Test]
    public async Task NonHostRequestReturnsHostOnlyWithoutCallingBridgeAsync()
    {
        var ctx = new DefaultHttpContext();
        ctx.Connection.RemoteIpAddress = IPAddress.Loopback;
        ctx.Request.Host = new HostString("localhost", 8095);
        ctx.Request.Headers["X-Forwarded-For"] = "203.0.113.10";
        var accessor = new HttpContextAccessor { HttpContext = ctx };

        var env = new Dictionary<string, string?>
        {
            [HostSettingsStore.LauncherWebPortVariableName] = "8080",
            ["HNMO_HOST_SETUP_TOKEN"] = "test-token",
        };
        var service = new UpnpPortForwardingService(
            accessor,
            handlerFactory: () => new StubHandler((_, _) => throw new AssertionException("Should not call Bridge for non-host request")),
            envReader: key => env.TryGetValue(key, out var val) ? val : null);

        var statusResult = await service.GetStatusAsync();
        var portsResult = await service.ResolveEligiblePortsAsync();
        var applyResult = await service.ApplyAsync(new UpnpApplyOptions(true, AcknowledgeIpExposure: true));
        var refreshResult = await service.RefreshAsync();
        var clearResult = await service.ClearMappingsAsync();

        Assert.That(statusResult.ErrorCode, Is.EqualTo(UpnpErrorCodes.HostOnly));
        Assert.That(portsResult, Is.Empty);
        Assert.That(applyResult.ErrorCode, Is.EqualTo(UpnpErrorCodes.HostOnly));
        Assert.That(refreshResult.ErrorCode, Is.EqualTo(UpnpErrorCodes.HostOnly));
        Assert.That(clearResult.ErrorCode, Is.EqualTo(UpnpErrorCodes.HostOnly));
    }

    /// <summary>Missing HttpContext fails closed with upnpHostOnly / empty port list before making any Bridge call.</summary>
    [Test]
    public async Task NullHttpContextFailsClosedWithHostOnlyAsync()
    {
        var env = new Dictionary<string, string?>
        {
            [HostSettingsStore.LauncherWebPortVariableName] = "8080",
            ["HNMO_HOST_SETUP_TOKEN"] = "test-token",
        };
        using var serviceFromNullAccessor = new UpnpPortForwardingService(
            httpContextAccessor: null,
            handlerFactory: () => new StubHandler((_, _) => throw new AssertionException("Should not call Bridge when accessor is null")),
            envReader: key => env.TryGetValue(key, out var val) ? val : null);
        using var serviceFromNullContext = new UpnpPortForwardingService(
            new HttpContextAccessor { HttpContext = null },
            handlerFactory: () => new StubHandler((_, _) => throw new AssertionException("Should not call Bridge when HttpContext is null")),
            envReader: key => env.TryGetValue(key, out var val) ? val : null);

        foreach (var service in new[] { serviceFromNullAccessor, serviceFromNullContext })
        {
            Assert.That((await service.GetStatusAsync()).ErrorCode, Is.EqualTo(UpnpErrorCodes.HostOnly));
            Assert.That(await service.ResolveEligiblePortsAsync(), Is.Empty);
            Assert.That((await service.ApplyAsync(new UpnpApplyOptions(true, AcknowledgeIpExposure: true))).ErrorCode, Is.EqualTo(UpnpErrorCodes.HostOnly));
            Assert.That((await service.RefreshAsync()).ErrorCode, Is.EqualTo(UpnpErrorCodes.HostOnly));
            Assert.That((await service.ClearMappingsAsync()).ErrorCode, Is.EqualTo(UpnpErrorCodes.HostOnly));
        }
    }

    /// <summary>Caller cancellation is rethrown rather than converted into upnpLauncherUnavailable.</summary>
    [Test]
    public void CallerCancellationIsRethrown()
    {
        var env = new Dictionary<string, string?>
        {
            [HostSettingsStore.LauncherWebPortVariableName] = "18080",
            ["HNMO_HOST_SETUP_TOKEN"] = "test-token",
        };
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        using var service = new UpnpPortForwardingService(
            CreateHostAccessor(),
            handlerFactory: () => new StubHandler((_, ct) => Task.FromCanceled<HttpResponseMessage>(ct)),
            envReader: key => env.TryGetValue(key, out var val) ? val : null);

        Assert.ThrowsAsync<TaskCanceledException>(async () => await service.GetStatusAsync(cts.Token));
        Assert.ThrowsAsync<TaskCanceledException>(async () => await service.ResolveEligiblePortsAsync(cts.Token));
        Assert.ThrowsAsync<TaskCanceledException>(async () => await service.ApplyAsync(new UpnpApplyOptions(true, AcknowledgeIpExposure: true), cts.Token));
        Assert.ThrowsAsync<TaskCanceledException>(async () => await service.RefreshAsync(cts.Token));
    }

    /// <summary>Verifies loopback URL, X-HNMO-Host-Token header, and JSON round-trip across all service methods.</summary>
    [Test]
    public async Task JsonRoundTripSendsHostTokenAndParsesSnapshotsAsync()
    {
        const string expectedToken = "secret-loopback-token";
        var seenPaths = new List<string>();
        var env = new Dictionary<string, string?>
        {
            [HostSettingsStore.LauncherWebPortVariableName] = "18080",
            ["HNMO_HOST_SETUP_TOKEN"] = expectedToken,
        };

        var activeSnapshot = new UpnpStatusSnapshot(
            Enabled: true,
            State: UpnpServiceState.Active,
            ActiveProtocol: UpnpProtocolKind.UpnpIgdV2,
            GatewayAddress: "192.168.1.1",
            ExternalIpAddress: "203.0.113.42",
            IsCgnatOrDoubleNat: false,
            LastSyncUtc: DateTimeOffset.UtcNow,
            ErrorCode: null,
            MessageEn: "Forwarded 1 port(s) via UpnpIgdV2.",
            MessageVi: "Đã mở 1 cổng qua UpnpIgdV2.",
            Mappings:
            [
                new UpnpPortMappingStatus(18080, 18080, "TCP", "Web", null, true, 3600, DateTimeOffset.UtcNow.AddHours(1), null, null),
            ]);
        var ports = new List<UpnpPortMappingRequest>
        {
            new(18080, 18080, "TCP", "Web", null, "HNMO Web"),
        };

        using var service = new UpnpPortForwardingService(
            CreateHostAccessor(),
            handlerFactory: () => new StubHandler((req, _) =>
            {
                Assert.That(req.RequestUri!.Host, Is.EqualTo("127.0.0.1"));
                Assert.That(req.RequestUri.Port, Is.EqualTo(18080));
                Assert.That(req.Headers.TryGetValues("X-HNMO-Host-Token", out var vals), Is.True);
                Assert.That(vals, Is.EqualTo(new[] { expectedToken }));
                seenPaths.Add($"{req.Method} {req.RequestUri.AbsolutePath}");

                return req.RequestUri.AbsolutePath switch
                {
                    "/api/control/upnp/ports" => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = JsonContent.Create(ports, options: JsonOptions),
                    }),
                    _ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = JsonContent.Create(activeSnapshot, options: JsonOptions),
                    }),
                };
            }),
            envReader: key => env.TryGetValue(key, out var val) ? val : null);

        var s1 = await service.GetStatusAsync();
        var p = await service.ResolveEligiblePortsAsync();
        var s2 = await service.ApplyAsync(new UpnpApplyOptions(true, true, false, 3600, true));
        var s3 = await service.RefreshAsync();
        var s4 = await service.ClearMappingsAsync();

        Assert.That(s1.State, Is.EqualTo(UpnpServiceState.Active));
        Assert.That(s1.ActiveProtocol, Is.EqualTo(UpnpProtocolKind.UpnpIgdV2));
        Assert.That(s1.Mappings, Has.Count.EqualTo(1));
        Assert.That(p, Has.Count.EqualTo(1));
        Assert.That(p[0].Role, Is.EqualTo("Web"));
        Assert.That(s2.ExternalIpAddress, Is.EqualTo("203.0.113.42"));
        Assert.That(s3.Enabled, Is.True);
        Assert.That(s4.State, Is.EqualTo(UpnpServiceState.Active));
        Assert.That(seenPaths, Is.EqualTo(new[]
        {
            "GET /api/control/upnp/status",
            "GET /api/control/upnp/ports",
            "POST /api/control/upnp/apply",
            "POST /api/control/upnp/refresh",
            "POST /api/control/upnp/clear",
        }));
    }

    private static IHttpContextAccessor CreateHostAccessor()
    {
        var ctx = new DefaultHttpContext();
        ctx.Connection.RemoteIpAddress = IPAddress.Loopback;
        ctx.Request.Host = new HostString("localhost", 8095);
        return new HttpContextAccessor { HttpContext = ctx };
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _handler;

        public StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler)
        {
            this._handler = handler;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => this._handler(request, cancellationToken);
    }
}
