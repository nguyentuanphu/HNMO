// <copyright file="InternalConnectServerControllerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Api;

using System;
using System.Collections.Generic;
using System.Net;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Auth;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

/// <summary>
/// Security and round-trip tests for <see cref="InternalConnectServerController"/>.
/// </summary>
[TestFixture]
[NonParallelizable]
public class InternalConnectServerControllerTests
{
    private const string TestHostToken = "test-host-token";

    private string? _previousToken;

    /// <summary>Saves the existing host token environment variable and installs a test value.</summary>
    [SetUp]
    public void SetUp()
    {
        this._previousToken = Environment.GetEnvironmentVariable(HostSetupEndpoints.TokenVariableName);
        Environment.SetEnvironmentVariable(HostSetupEndpoints.TokenVariableName, TestHostToken);
    }

    /// <summary>Restores the host token environment variable.</summary>
    [TearDown]
    public void TearDown()
    {
        Environment.SetEnvironmentVariable(HostSetupEndpoints.TokenVariableName, this._previousToken);
    }

    /// <summary>Verifies a valid loopback caller completes register, heartbeat, and unregister round-trips.</summary>
    [Test]
    public void RegisterHeartbeatUnregisterRoundTripSucceeds()
    {
        var registry = new StubRegistry();
        var controller = CreateController(registry, IPAddress.Loopback, TestHostToken);

        var registerResult = controller.Register(new ConnectServerRegisterRequest(1, "Season 6", 5, 100, "203.0.113.10", 55901));
        Assert.That(registerResult, Is.InstanceOf<OkObjectResult>());
        var okRegister = (OkObjectResult)registerResult;
        Assert.That(okRegister.Value, Is.InstanceOf<ConnectServerRegisterResponse>());
        Assert.That(((ConnectServerRegisterResponse)okRegister.Value!).Accepted, Is.True);

        var heartbeatResult = controller.Heartbeat(new ConnectServerHeartbeatRequest(1, 25, 120));
        Assert.That(heartbeatResult, Is.InstanceOf<OkObjectResult>());
        Assert.That(registry.LastHeartbeatConnections, Is.EqualTo(25));

        var unregisterResult = controller.Unregister(new ConnectServerUnregisterRequest(1));
        Assert.That(unregisterResult, Is.InstanceOf<OkObjectResult>());

        Assert.That(controller.Heartbeat(new ConnectServerHeartbeatRequest(1, 1)), Is.InstanceOf<NotFoundObjectResult>());
        Assert.That(controller.Unregister(new ConnectServerUnregisterRequest(1)), Is.InstanceOf<NotFoundObjectResult>());
    }

    /// <summary>Verifies missing or wrong <c>X-HNMO-Host-Token</c> returns 401 Unauthorized.</summary>
    /// <param name="providedToken">Header token to send.</param>
    [TestCase(null)]
    [TestCase("")]
    [TestCase("wrong-host-token")]
    public void MissingOrWrongTokenReturns401(string? providedToken)
    {
        var controller = CreateController(new StubRegistry(), IPAddress.Loopback, providedToken);
        var result = controller.Register(new ConnectServerRegisterRequest(1, "S6", 0, 100, "203.0.113.10", 55901));
        AssertStatusCode(result, StatusCodes.Status401Unauthorized);
    }

    /// <summary>Verifies unset configured host secret fails closed with 403 Forbidden even on loopback.</summary>
    [Test]
    public void UnsetServerTokenFailsClosedWith403()
    {
        Environment.SetEnvironmentVariable(HostSetupEndpoints.TokenVariableName, null);
        var controller = CreateController(new StubRegistry(), IPAddress.Loopback, TestHostToken);
        var result = controller.Register(new ConnectServerRegisterRequest(1, "S6", 0, 100, "203.0.113.10", 55901));
        AssertStatusCode(result, StatusCodes.Status403Forbidden);
    }

    /// <summary>Verifies non-loopback callers are rejected with 403 Forbidden.</summary>
    [Test]
    public void NonLoopbackCallerReturns403()
    {
        var controller = CreateController(new StubRegistry(), IPAddress.Parse("203.0.113.99"), TestHostToken);
        var result = controller.Register(new ConnectServerRegisterRequest(1, "S6", 0, 100, "203.0.113.10", 55901));
        AssertStatusCode(result, StatusCodes.Status403Forbidden);
    }

    /// <summary>Verifies proxied or browser-originated loopback requests are rejected with 403 Forbidden.</summary>
    /// <param name="headerName">Forbidden header name.</param>
    /// <param name="headerValue">Header value.</param>
    [TestCase("X-Forwarded-For", "203.0.113.5")]
    [TestCase("Origin", "https://example.com")]
    [TestCase("Sec-Fetch-Site", "cross-site")]
    public void ForwardedOrBrowserRequestsReturn403(string headerName, string headerValue)
    {
        var controller = CreateController(new StubRegistry(), IPAddress.Loopback, TestHostToken);
        controller.HttpContext.Request.Headers[headerName] = headerValue;

        AssertMultipleAuthRejections(controller);
    }

    /// <summary>Verifies invalid payloads return 400 Bad Request and missing registry returns 503.</summary>
    [Test]
    public void ValidationAndMissingRegistryReturnExpectedStatusCodes()
    {
        var controller = CreateController(new StubRegistry(), IPAddress.Loopback, TestHostToken);
        Assert.That(controller.Register(new ConnectServerRegisterRequest(1, "S6", 0, 0, "not-an-ip", 0)), Is.InstanceOf<BadRequestObjectResult>());
        Assert.That(controller.Heartbeat(new ConnectServerHeartbeatRequest(1, -1)), Is.InstanceOf<BadRequestObjectResult>());
        Assert.That(controller.Unregister(null), Is.InstanceOf<BadRequestObjectResult>());

        var unwired = CreateController(null, IPAddress.Loopback, TestHostToken);
        AssertStatusCode(
            unwired.Register(new ConnectServerRegisterRequest(1, "S6", 0, 100, "203.0.113.10", 55901)),
            StatusCodes.Status503ServiceUnavailable);

        var throwing = new ThrowingConnectServerRegistry();
        var throwingController = CreateController(throwing, IPAddress.Loopback, TestHostToken);
        AssertStatusCode(
            throwingController.Register(new ConnectServerRegisterRequest(1, "S6", 0, 100, "203.0.113.10", 55901)),
            StatusCodes.Status503ServiceUnavailable);
    }

    /// <summary>Verifies ConnectServer fallback adapter propagates updated MaximumConnections during heartbeat.</summary>
    [Test]
    public void ConnectServerAdapterHeartbeatUpdatesMaximumConnections()
    {
        var connectServer = new Moq.Mock<IConnectServer>();
        ServerInfo? lastInfo = null;
        connectServer
            .Setup(c => c.RegisterGameServer(Moq.It.IsAny<ServerInfo>(), Moq.It.IsAny<IPEndPoint>()))
            .Callback<ServerInfo, IPEndPoint>((info, _) => lastInfo = info);

        var httpContext = new DefaultHttpContext();
        httpContext.Connection.RemoteIpAddress = IPAddress.Loopback;
        httpContext.Request.Host = new HostString("127.0.0.1", 5000);
        httpContext.Request.Headers[HostSetupEndpoints.TokenHeaderName] = TestHostToken;
        var controller = new InternalConnectServerController(registry: null, connectServer: connectServer.Object)
        {
            ControllerContext = new ControllerContext { HttpContext = httpContext },
        };

        Assert.That(controller.Register(new ConnectServerRegisterRequest(3, "Classic", 2, 100, "203.0.113.3", 55903)), Is.InstanceOf<OkObjectResult>());
        Assert.That(controller.Heartbeat(new ConnectServerHeartbeatRequest(3, 12, 250)), Is.InstanceOf<OkObjectResult>());
        Assert.Multiple(() =>
        {
            Assert.That(lastInfo, Is.Not.Null);
            Assert.That(lastInfo!.CurrentConnections, Is.EqualTo(12));
            Assert.That(lastInfo.MaximumConnections, Is.EqualTo(250));
        });
    }

    /// <summary>Verifies fallback adapter isolates S6, S9, and Classic server 0 registrations and unregistrations.</summary>
    [Test]
    public void ConnectServerAdapterCoexistsAcrossRealmsSharingServerIdZero()
    {
        var connectServer = new Moq.Mock<IConnectServer>();
        var registered = new Dictionary<ushort, ServerInfo>();
        connectServer
            .Setup(c => c.RegisterGameServer(Moq.It.IsAny<ServerInfo>(), Moq.It.IsAny<IPEndPoint>()))
            .Callback<ServerInfo, IPEndPoint>((info, _) => registered[info.Id] = info);
        connectServer
            .Setup(c => c.UnregisterGameServer(Moq.It.IsAny<ushort>()))
            .Callback<ushort>(id => registered.Remove(id));

        var httpContext = new DefaultHttpContext();
        httpContext.Connection.RemoteIpAddress = IPAddress.Loopback;
        httpContext.Request.Host = new HostString("127.0.0.1", 5000);
        httpContext.Request.Headers[HostSetupEndpoints.TokenHeaderName] = TestHostToken;
        var controller = new InternalConnectServerController(registry: null, connectServer: connectServer.Object)
        {
            ControllerContext = new ControllerContext { HttpContext = httpContext },
        };

        var rS6 = (ConnectServerRegisterResponse)((OkObjectResult)controller.Register(new ConnectServerRegisterRequest(0, "S6", 1, 100, "203.0.113.10", 55901, Realm: "s6", ClientKey: "s106.e3"))).Value!;
        var rS9 = (ConnectServerRegisterResponse)((OkObjectResult)controller.Register(new ConnectServerRegisterRequest(0, "S9", 2, 100, "203.0.113.10", 56001, Realm: "s9", ClientKey: "s106.e3"))).Value!;
        var rClassic = (ConnectServerRegisterResponse)((OkObjectResult)controller.Register(new ConnectServerRegisterRequest(0, "Classic", 3, 100, "203.0.113.10", 56201, Realm: "classic", ClientKey: "s0.e97"))).Value!;

        Assert.Multiple(() =>
        {
            Assert.That(registered, Has.Count.EqualTo(3));
            Assert.That(new[] { rS6.ServerId, rS9.ServerId, rClassic.ServerId }.Distinct().Count(), Is.EqualTo(3));
            Assert.That(controller.Unregister(new ConnectServerUnregisterRequest(0, Realm: "s9", ClientKey: "s106.e3")), Is.InstanceOf<OkObjectResult>());
            Assert.That(registered.ContainsKey(rS9.ServerId), Is.False);
            Assert.That(registered.ContainsKey(rS6.ServerId), Is.True);
            Assert.That(registered.ContainsKey(rClassic.ServerId), Is.True);
        });
    }

    /// <summary>Verifies trimmed host setup tokens match and fallback adapter caps allocated IDs at byte.MaxValue.</summary>
    [Test]
    public void TokenTrimmingAndByteMaxValueCapAreEnforced()
    {
        Environment.SetEnvironmentVariable(HostSetupEndpoints.TokenVariableName, $"  {TestHostToken}\r\n");

        var connectServer = new Moq.Mock<IConnectServer>();
        var httpContext = new DefaultHttpContext();
        httpContext.Connection.RemoteIpAddress = IPAddress.Loopback;
        httpContext.Request.Host = new HostString("127.0.0.1", 5000);
        httpContext.Request.Headers[HostSetupEndpoints.TokenHeaderName] = $" {TestHostToken} ";
        var controller = new InternalConnectServerController(registry: null, connectServer: connectServer.Object)
        {
            ControllerContext = new ControllerContext { HttpContext = httpContext },
        };

        for (var i = 0; i <= byte.MaxValue; i++)
        {
            var res = controller.Register(new ConnectServerRegisterRequest(0, $"GS-{i}", 0, 100, "203.0.113.10", 55901 + (i % 1000), Realm: "classic", ClientKey: $"s0.e{i}"));
            Assert.That(res, Is.InstanceOf<OkObjectResult>(), $"Expected slot allocation #{i} to succeed.");
            var payload = (ConnectServerRegisterResponse)((OkObjectResult)res).Value!;
            Assert.That(payload.ServerId, Is.LessThanOrEqualTo(byte.MaxValue));
        }

        var overflow = controller.Register(new ConnectServerRegisterRequest(0, "Overflow", 0, 100, "203.0.113.10", 55999, Realm: "classic", ClientKey: "s0.overflow"));
        Assert.That(overflow, Is.InstanceOf<ObjectResult>());
        Assert.That(((ObjectResult)overflow).StatusCode, Is.EqualTo(StatusCodes.Status503ServiceUnavailable));
    }

    /// <summary>Verifies remote ConnectServer register and heartbeat forward HumanConnections for load calculations.</summary>
    [Test]
    public void RegisterAndHeartbeatForwardHumanConnectionsToConnectServer()
    {
        ServerInfo? lastRegistered = null;
        (ushort ServerId, int Total, int Humans)? lastUpdate = null;

        var connectServer = new Moq.Mock<IConnectServer>();
        connectServer
            .Setup(c => c.RegisterGameServer(Moq.It.IsAny<ServerInfo>(), Moq.It.IsAny<IPEndPoint>()))
            .Callback<ServerInfo, IPEndPoint>((info, _) => lastRegistered = info);
        connectServer
            .Setup(c => c.CurrentConnectionsChanged(Moq.It.IsAny<ushort>(), Moq.It.IsAny<int>(), Moq.It.IsAny<int>()))
            .Callback<ushort, int, int>((id, total, humans) => lastUpdate = (id, total, humans));

        var httpContext = new DefaultHttpContext();
        httpContext.Connection.RemoteIpAddress = IPAddress.Loopback;
        httpContext.Request.Host = new HostString("127.0.0.1", 5000);
        httpContext.Request.Headers[HostSetupEndpoints.TokenHeaderName] = TestHostToken;
        var controller = new InternalConnectServerController(registry: null, connectServer: connectServer.Object)
        {
            ControllerContext = new ControllerContext { HttpContext = httpContext },
        };

        var reg = controller.Register(new ConnectServerRegisterRequest(1, "S6", 10, 10, "203.0.113.10", 55901, Realm: "s6", ClientKey: "s106.e3", HumanConnections: 0));
        Assert.That(reg, Is.InstanceOf<OkObjectResult>());
        var assignedId = ((ConnectServerRegisterResponse)((OkObjectResult)reg).Value!).ServerId;
        Assert.That(lastRegistered?.CurrentConnections, Is.EqualTo(10));
        Assert.That(lastRegistered?.HumanConnections, Is.EqualTo(0));

        var hb = controller.Heartbeat(new ConnectServerHeartbeatRequest(1, 10, Realm: "s6", ClientKey: "s106.e3", HumanConnections: 3));
        Assert.That(hb, Is.InstanceOf<OkObjectResult>());
        Assert.That(lastUpdate, Is.EqualTo((assignedId, 10, 3)));
    }

    private sealed class ThrowingConnectServerRegistry : IRemoteConnectServerRegistry
    {
        public ConnectServerRegisterResponse Register(ConnectServerRegisterRequest request)
            => throw new InvalidOperationException("No active ConnectServer is available.");

        public bool Heartbeat(ConnectServerHeartbeatRequest request) => false;

        public bool Unregister(ConnectServerUnregisterRequest request) => false;
    }

    private static void AssertMultipleAuthRejections(InternalConnectServerController controller)
    {
        Assert.Multiple(() =>
        {
            AssertStatusCode(controller.Register(new ConnectServerRegisterRequest(1, "S6", 0, 100, "203.0.113.10", 55901)), StatusCodes.Status403Forbidden);
            AssertStatusCode(controller.Heartbeat(new ConnectServerHeartbeatRequest(1, 0)), StatusCodes.Status403Forbidden);
            AssertStatusCode(controller.Unregister(new ConnectServerUnregisterRequest(1)), StatusCodes.Status403Forbidden);
        });
    }

    private static void AssertStatusCode(IActionResult result, int expectedStatusCode)
    {
        Assert.That(result, Is.InstanceOf<StatusCodeResult>().Or.InstanceOf<ObjectResult>());
        var actual = result switch
        {
            StatusCodeResult sc => sc.StatusCode,
            ObjectResult obj => obj.StatusCode,
            _ => null,
        };
        Assert.That(actual, Is.EqualTo(expectedStatusCode));
    }

    private static InternalConnectServerController CreateController(
        IRemoteConnectServerRegistry? registry,
        IPAddress remoteIp,
        string? headerToken)
    {
        var httpContext = new DefaultHttpContext();
        httpContext.Connection.RemoteIpAddress = remoteIp;
        httpContext.Request.Host = new HostString("127.0.0.1", 5000);
        if (headerToken is not null)
        {
            httpContext.Request.Headers[HostSetupEndpoints.TokenHeaderName] = headerToken;
        }

        return new InternalConnectServerController(registry)
        {
            ControllerContext = new ControllerContext { HttpContext = httpContext },
        };
    }

    private sealed class StubRegistry : IRemoteConnectServerRegistry
    {
        private readonly HashSet<ushort> _registered = new();

        public int? LastHeartbeatConnections { get; private set; }

        public ConnectServerRegisterResponse Register(ConnectServerRegisterRequest request)
        {
            this._registered.Add(request.ServerId);
            return new ConnectServerRegisterResponse(true, request.ServerId, DateTime.UtcNow, 30);
        }

        public bool Heartbeat(ConnectServerHeartbeatRequest request)
        {
            if (!this._registered.Contains(request.ServerId))
            {
                return false;
            }

            this.LastHeartbeatConnections = request.CurrentConnections;
            return true;
        }

        public bool Unregister(ConnectServerUnregisterRequest request)
        {
            return this._registered.Remove(request.ServerId);
        }
    }
}
