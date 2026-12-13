// <copyright file="ControlEndpointsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Launcher.Tests;

using NUnit.Framework;

/// <summary>
/// R2 tests for <c>/control</c> routing: first-run setup, redirect when host account exists and admin panel is up,
/// and rescue page when admin panel is down.
/// </summary>
[TestFixture]
public class ControlEndpointsTests
{
    [Test]
    public async Task FirstRunServesControlSetupPageAsync()
    {
        var decision = await ControlEndpoints.ResolveControlPageAsync(
            launcherEnabled: true,
            setupMarkerExists: false,
            adminUrl: "http://127.0.0.1:8095/",
            _ => Task.FromResult(true));

        Assert.That(decision.RedirectUrl, Is.Null);
        Assert.That(decision.HtmlFile, Is.EqualTo("control.html"));
    }

    [Test]
    public async Task RedirectsToAdminServerControlWhenHostAccountExistsAndAdminIsUpAsync()
    {
        var decision = await ControlEndpoints.ResolveControlPageAsync(
            launcherEnabled: true,
            setupMarkerExists: true,
            adminUrl: "http://127.0.0.1:8095/",
            _ => Task.FromResult(true));

        Assert.That(decision.RedirectUrl, Is.EqualTo("http://127.0.0.1:8095/server-control"));
        Assert.That(decision.HtmlFile, Is.Null);
    }

    [Test]
    public async Task ServesRescuePageWhenHostAccountExistsAndAdminIsDownAsync()
    {
        var decision = await ControlEndpoints.ResolveControlPageAsync(
            launcherEnabled: true,
            setupMarkerExists: true,
            adminUrl: "http://127.0.0.1:8095/",
            _ => Task.FromResult(false));

        Assert.That(decision.RedirectUrl, Is.Null);
        Assert.That(decision.HtmlFile, Is.EqualTo("control-recovery.html"));
    }
}
