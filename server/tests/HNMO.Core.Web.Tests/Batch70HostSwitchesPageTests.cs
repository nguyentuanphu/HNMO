// <copyright file="Batch70HostSwitchesPageTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Reflection;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Pages;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;

/// <summary>Tests Batch #70 Point 7: HostSwitches page route and Administrator authorization.</summary>
[TestFixture]
internal sealed class Batch70HostSwitchesPageTests
{
    /// <summary>Verifies /host-switches requires Administrator policy.</summary>
    [Test]
    public void HostSwitchesPageRequiresAdministratorPolicy()
    {
        var route = typeof(HostSwitches).GetCustomAttribute<RouteAttribute>();
        var auth = typeof(HostSwitches).GetCustomAttribute<AuthorizeAttribute>();

        Assert.Multiple(() =>
        {
            Assert.That(route?.Template, Is.EqualTo("/host-switches"));
            Assert.That(auth?.Policy, Is.EqualTo(AdminPolicies.Administrator));
        });
    }
}
