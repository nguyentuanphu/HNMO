// <copyright file="RouterPortsCardTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Bunit;
using HNMO.GameLogic;
using HNMO.Interfaces;
using HNMO.Persistence.AdminAuth;
using HNMO.Web.AdminPanel.Components;
using HNMO.Web.AdminPanel.Services;
using Microsoft.Extensions.DependencyInjection;
using Moq;

/// <summary>The card which opens the ports of the running seasons in the router.</summary>
[TestFixture]
[NonParallelizable]
public sealed class RouterPortsCardTests
{
    private CultureInfo _culture = null!;

    /// <summary>Sets English.</summary>
    [SetUp]
    public void SetUp()
    {
        this._culture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
    }

    /// <summary>Restores the language.</summary>
    [TearDown]
    public void TearDown() => CultureInfo.CurrentUICulture = this._culture;

    /// <summary>Nothing opens before the host confirmed what players can see; the web game stays closed unless it was chosen.</summary>
    [Test]
    public void OpensOnlyAfterTheConfirmationAndClosesAgain()
    {
        UpnpApplyOptions? asked = null;
        var ports = new Mock<IUpnpPortForwardingService>();
        ports.Setup(p => p.GetStatusAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Status(false, UpnpServiceState.Disabled, UpnpErrorCodes.Disabled));
        ports.Setup(p => p.ApplyAsync(It.IsAny<UpnpApplyOptions>(), It.IsAny<CancellationToken>()))
            .Callback<UpnpApplyOptions, CancellationToken>((o, _) => asked = o)
            .ReturnsAsync((UpnpApplyOptions o, CancellationToken _) => o.Enabled
                ? Status(true, UpnpServiceState.Partial, UpnpErrorCodes.PartialMapping, Port(44406, "ConnectServer", "s6", null), Port(46201, "GameServer", "classic", UpnpErrorCodes.PortConflict))
                : Status(false, UpnpServiceState.Disabled, UpnpErrorCodes.Disabled));
        using var context = Context(ports.Object);
        var cut = context.Render<RouterPortsCard>();

        Assert.That(cut.Find("#router-ports-open").HasAttribute("disabled"), Is.True);
        cut.Find("#router-ports-understood").Change(true);
        cut.Find("#router-ports-open").Click();
        cut.WaitForElement("#router-ports-list");
        Assert.That(asked, Is.EqualTo(new UpnpApplyOptions(true, IncludeWebPort: false, IncludeGamePorts: true, AcknowledgeIpExposure: true)));
        var rows = cut.FindAll("#router-ports-list tbody tr").Select(r => r.TextContent).ToList();
        Assert.That(rows[0], Does.Contain("Season 6.3").And.Contain("44406").And.Contain("Open"));
        Assert.That(rows[1], Does.Contain("Classic").And.Contain("already uses this port"));

        cut.Find("#router-ports-close").Click();
        cut.WaitForElement("#router-ports-open");
        Assert.That(asked!.Enabled, Is.False);
        Assert.That(cut.Find("#router-ports-open").HasAttribute("disabled"), Is.True, "asked again the next time");
    }

    /// <summary>Another computer can look, but not change, and a shared address is explained in both languages.</summary>
    /// <param name="code">The answer.</param>
    /// <param name="english">A part of the English text.</param>
    /// <param name="vietnamese">A part of the Vietnamese text.</param>
    /// <param name="canChange">Whether the button may be used.</param>
    [TestCase(UpnpErrorCodes.HostOnly, "on the computer on which HNMO runs", "trên máy đang chạy HNMO", false)]
    [TestCase(UpnpErrorCodes.LauncherUnavailable, "launcher does not answer", "không trả lời", false)]
    [TestCase(UpnpErrorCodes.CgnatDetected, "shares one public address", "dùng chung một địa chỉ", true)]
    [TestCase(UpnpErrorCodes.PermanentOnly, "by hand in the router's settings", "tự mở cổng trong cài đặt", true)]
    [TestCase(UpnpErrorCodes.NoGateway, "No router was found", "Không tìm thấy router", true)]
    public void ProblemsAreExplained(string code, string english, string vietnamese, bool canChange)
    {
        var ports = new Mock<IUpnpPortForwardingService>();
        ports.Setup(p => p.GetStatusAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Status(true, UpnpServiceState.Unavailable, code));
        foreach (var (language, text) in new[] { ("en", english), ("vi", vietnamese) })
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
            using var context = Context(ports.Object);
            var cut = context.Render<RouterPortsCard>();
            Assert.That(cut.Find("#router-ports-problem").TextContent, Does.Contain(text));
            Assert.That(cut.Find("#router-ports-close").HasAttribute("disabled"), Is.EqualTo(!canChange));
        }
    }

    /// <summary>Ports opened before are not shown as surely open when the router didn't answer the last time.</summary>
    /// <param name="language">The language.</param>
    /// <param name="badge">The state of the card.</param>
    /// <param name="row">The state of the port.</param>
    [TestCase("en", "Not certain", "May still be open")]
    [TestCase("vi", "Chưa chắc chắn", "Có thể vẫn đang mở")]
    public void PortsAreNotCertainWithoutTheRouter(string language, string badge, string row)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        var ports = new Mock<IUpnpPortForwardingService>();
        ports.Setup(p => p.GetStatusAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Status(true, UpnpServiceState.Unavailable, UpnpErrorCodes.NoGateway, Port(44406, "ConnectServer", "s6", null)));
        using var context = Context(ports.Object);
        var cut = context.Render<RouterPortsCard>();
        Assert.That(cut.Find("#router-ports-state").TextContent, Is.EqualTo(badge));
        Assert.That(cut.Find("#router-ports-list tbody tr").TextContent, Does.Contain(row));
    }

    /// <summary>Others than the administrator don't see it, and nothing is asked for them.</summary>
    [Test]
    public void OthersDoNotSeeIt()
    {
        var ports = new Mock<IUpnpPortForwardingService>(MockBehavior.Strict);
        using var context = new BunitContext();
        context.Services.AddSingleton(ports.Object);
        var auth = context.AddAuthorization();
        auth.SetAuthorized("operator");
        auth.SetRoles(AdminRoles.Operator);
        Assert.That(context.Render<RouterPortsCard>().FindAll("section"), Is.Empty);
    }

    private static BunitContext Context(IUpnpPortForwardingService ports)
    {
        var context = CloudflareTunnelCardTests.CreateAdminContext(true, Mock.Of<IControlBridgeClient>(), Mock.Of<IHubFeatureGate>());
        context.Services.AddSingleton(ports);
        return context;
    }

    private static UpnpPortMappingStatus Port(int port, string role, string season, string? error) =>
        new(port, port, "TCP", role, season, error is null, 3600, null, error, null);

    private static UpnpStatusSnapshot Status(bool enabled, UpnpServiceState state, string? error, params UpnpPortMappingStatus[] ports) =>
        new(enabled, state, UpnpProtocolKind.UpnpIgdV2, null, null, false, DateTimeOffset.UtcNow, error, null, null, ports);
}
