// <copyright file="WebsiteTestSpeedTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Net;
using System.Security.Claims;
using HNMO.Interfaces;
using HNMO.Persistence.InMemory;
using HNMO.Web.AdminPanel;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

/// <summary>
/// Web API and TestToolsService coverage for i230: test-mode-only speed (<c>x2..x100</c>) and fast click-to-move,
/// host-only enforcement, audit logging, and real-account exclusion.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class WebsiteTestSpeedTests
{
    private bool _previousTestTools;

    [SetUp]
    public void SetUp()
    {
        this._previousTestTools = AdminPanelEnvironment.AreTestToolsAvailable;
        TestModeSpeedController.Default.ClearForTests();
        TestModeSpeedController.Default.ConfigureTestMode(false);
        AdminPanelEnvironment.AreTestToolsAvailable = false;
    }

    [TearDown]
    public void TearDown()
    {
        AdminPanelEnvironment.AreTestToolsAvailable = this._previousTestTools;
        TestModeSpeedController.Default.ClearForTests();
        TestModeSpeedController.Default.ConfigureTestMode(false);
    }

    [Test]
    public void ControllerRefusesWhenTestModeIsOffOrCallerIsRemote()
    {
        var persistence = new InMemoryPersistenceContextProvider();
        using var service = new TestToolsService(persistence);

        Assert.Throws<InvalidOperationException>(() => service.SetTestSpeed(10, true, isHostCaller: true));

        var offController = CreateController(isDemo: false, remoteIp: IPAddress.Loopback);
        var offPost = offController.Update(new TestSpeedUpdateRequest(10, true, "test0")) as ObjectResult;
        Assert.That(offPost?.StatusCode, Is.EqualTo(StatusCodes.Status403Forbidden));

        AdminPanelEnvironment.AreTestToolsAvailable = true;
        TestModeSpeedController.Default.ConfigureTestMode(true);

        var remoteController = CreateController(isDemo: true, remoteIp: IPAddress.Parse("198.51.100.44"));
        var remoteGet = remoteController.GetStatus("test0") as ObjectResult;
        var remotePost = remoteController.Update(new TestSpeedUpdateRequest(10, true, "test0")) as ObjectResult;
        Assert.Multiple(() =>
        {
            Assert.That(remoteGet?.StatusCode, Is.EqualTo(StatusCodes.Status403Forbidden));
            Assert.That(remotePost?.StatusCode, Is.EqualTo(StatusCodes.Status403Forbidden));
        });
    }

    [Test]
    public void HostTestModeSupportsMultiplierRange2To100AndBlocksRealAccounts()
    {
        AdminPanelEnvironment.AreTestToolsAvailable = true;
        TestModeSpeedController.Default.ConfigureTestMode(true);

        var persistence = new InMemoryPersistenceContextProvider();
        using var service = new TestToolsService(persistence);
        var hostController = CreateController(isDemo: true, remoteIp: IPAddress.Loopback);

        // Host update out-of-range fails with 400.
        Assert.That(hostController.Update(new TestSpeedUpdateRequest(101, false, "test0")), Is.InstanceOf<BadRequestObjectResult>());

        // Host update with a real account is strictly forbidden (403).
        var realPost = hostController.Update(new TestSpeedUpdateRequest(25, true, "alice")) as ObjectResult;
        Assert.That(realPost?.StatusCode, Is.EqualTo(StatusCodes.Status403Forbidden));

        // Host service update to x40 + fast click-to-move succeeds and persists in memory until reset.
        var snap = service.SetTestSpeed(40, fastClickToMove: true, isHostCaller: true, actor: "host-panel");
        Assert.Multiple(() =>
        {
            Assert.That(snap.SpeedMultiplier, Is.EqualTo(40));
            Assert.That(snap.FastClickToMove, Is.True);
        });

        // GET for seeded test account returns eligible + 40x; GET for real account fails closed.
        var testStatus = hostController.GetStatus("test0") as OkObjectResult;
        var realStatus = hostController.GetStatus("alice") as OkObjectResult;
        Assert.That(testStatus?.Value?.ToString(), Does.Contain("eligible = True"));
        Assert.That(testStatus?.Value?.ToString(), Does.Contain("speedMultiplier = 40"));
        Assert.That(realStatus?.Value?.ToString(), Does.Contain("eligible = False"));
        Assert.That(realStatus?.Value?.ToString(), Does.Contain("speedMultiplier = 1"));
    }

    private static WebsiteTestSpeedController CreateController(bool isDemo, IPAddress remoteIp)
    {
        var controller = new WebsiteTestSpeedController(
            NullLogger<WebsiteTestSpeedController>.Instance,
            new AdminAuditSettings { IsDemo = isDemo });
        var http = new DefaultHttpContext();
        http.Connection.RemoteIpAddress = remoteIp;
        http.Request.Host = new HostString("localhost", 8095);
        http.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "host")], "TestAuth"));
        controller.ControllerContext = new ControllerContext { HttpContext = http };
        return controller;
    }
}
