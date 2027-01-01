// <copyright file="LiveEventStreamEndpointsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Security.Claims;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.LiveEventStream;
using HNMO.PlugIns;
using HNMO.Web.Api;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NUnit.Framework;

/// <summary>
/// Route tests for Row 81 (<c>GET /api/events/live</c>): 401 unauthenticated, 403 when off,
/// and 200 when at least one server has the stream enabled.
/// </summary>
[TestFixture]
public sealed class LiveEventStreamEndpointsTests
{
    [Test]
    public async ValueTask Endpoint_Returns401Unauthenticated_403WhenOff_200WhenSecondServerOnAsync()
    {
        var serverOff = CreateTestContext(enabled: false);
        var serverOn = CreateTestContext(enabled: true);
        var streamService = new LiveEventStreamService();

        var anonHttp = new DefaultHttpContext();
        var r401 = await LiveEventStreamEndpoints.HandleGetLiveEventsAsync(anonHttp, null, null, [serverOff], streamService).ConfigureAwait(false);
        var s401 = (r401 as IStatusCodeHttpResult)?.StatusCode;

        var authedHttp = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim(ClaimTypes.Name, "viewer1")],
                authenticationType: "TestAuth")),
        };

        var r403 = await LiveEventStreamEndpoints.HandleGetLiveEventsAsync(authedHttp, null, null, [serverOff], streamService).ConfigureAwait(false);
        var s403 = (r403 as IStatusCodeHttpResult)?.StatusCode;

        // First server is OFF, second server is ON -> endpoint returns 200 (not 403).
        var r200 = await LiveEventStreamEndpoints.HandleGetLiveEventsAsync(authedHttp, null, null, [serverOff, serverOn], streamService).ConfigureAwait(false);
        var s200 = StatusOf(r200);

        Assert.Multiple(() =>
        {
            Assert.That(s401, Is.EqualTo(401));
            Assert.That(s403, Is.EqualTo(403));
            Assert.That(s200, Is.EqualTo(200));
        });
    }

    [Test]
    public async ValueTask Probe_RequiresAuth_ReturnsNoEvents_AndTakesNoViewerSlotAsync()
    {
        var serverOn = CreateTestContext(enabled: true);
        var streamService = new LiveEventStreamService();

        var anonHttp = new DefaultHttpContext();
        var r401 = await LiveEventStreamEndpoints.HandleGetLiveEventsAsync(anonHttp, null, null, [serverOn], streamService, probe: true).ConfigureAwait(false);
        Assert.That((r401 as IStatusCodeHttpResult)?.StatusCode, Is.EqualTo(401));

        for (var i = 0; i < 10; i++)
        {
            var probeHttp = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(
                    [new Claim(ClaimTypes.Name, $"probe-{i}")],
                    authenticationType: "TestAuth")),
            };

            var res = await LiveEventStreamEndpoints.HandleGetLiveEventsAsync(probeHttp, null, null, [serverOn], streamService, probe: true).ConfigureAwait(false);
            Assert.That(StatusOf(res), Is.EqualTo(200));
        }

        Assert.That(streamService.GetActiveViewerCount(DateTimeOffset.UtcNow), Is.EqualTo(0), "Ten probe calls must leave all viewer slots free.");
    }

    /// <summary>A JSON result without an explicit status code is sent as 200.</summary>
    private static int? StatusOf(IResult result)
        => result is IStatusCodeHttpResult status ? status.StatusCode ?? StatusCodes.Status200OK : null;

    private static IGameContext CreateTestContext(bool enabled)
    {
        var plugInManager = new PlugInManager(null, NullLoggerFactory.Instance, null, null);
        var featurePlugIns = new FeaturePlugInContainer(plugInManager);
        if (enabled)
        {
            featurePlugIns.AddPlugIn(new LiveEventStreamPlugIn
            {
                Configuration = new LiveEventStreamConfiguration { Enabled = true, MaxViewers = 10 },
            }, true);
        }

        var config = new HNMO.Persistence.BasicModel.GameConfiguration();
        var contextMock = new Mock<IGameContext>();
        contextMock.SetupGet(c => c.FeaturePlugIns).Returns(featurePlugIns);
        contextMock.SetupGet(c => c.Configuration).Returns(config);
        return contextMock.Object;
    }
}
