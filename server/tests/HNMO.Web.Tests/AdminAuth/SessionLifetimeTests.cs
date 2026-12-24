// <copyright file="SessionLifetimeTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.AdminAuth;

using System.Security.Claims;
using HNMO.Persistence.AdminAuth;
using HNMO.Web.AdminPanel.Auth;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Net.Http.Headers;

/// <summary>
/// How long the admin panel stays signed in (owner, 2026-12-24): 30 days with Google, 7 days with name and password,
/// counted anew at every visit. The four seasons use the same code.
/// </summary>
[TestFixture]
public class SessionLifetimeTests
{
    /// <summary>The real cookie of a sign-in ends after 30 or 7 days; an unticked box ends it with the browser window.</summary>
    /// <param name="google">Whether the sign-in was with Google.</param>
    /// <param name="secondFactor">Whether the 6-digit code was used.</param>
    /// <param name="keep">Whether "keep me signed in" was ticked (Google has no such box).</param>
    /// <param name="days">The days the cookie lasts; 0: until the browser is closed.</param>
    /// <returns>The task.</returns>
    [TestCase(true, false, false, 30)]
    [TestCase(true, true, false, 30)]
    [TestCase(true, true, true, 30)]
    [TestCase(false, false, true, 7)]
    [TestCase(false, true, true, 7)]
    [TestCase(false, false, false, 0)]
    public async Task CookieLastsAsLongAsTheOwnerDecidedAsync(bool google, bool secondFactor, bool keep, int days)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAdminPanelAuth(new ConfigurationBuilder().Build());
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var http = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        http.Request.Scheme = "http";
        http.Request.Host = new HostString("localhost", 8095);
        var user = new AdminUser { Id = Guid.NewGuid(), LoginName = "admin", NormalizedLoginName = "ADMIN", Roles = AdminRoles.Administrator, SecurityStamp = "stamp" };
        var identity = new ClaimsIdentity(AdminLoginService.CreateClaims(user, secondFactor, usedGoogle: google), CookieAuthenticationDefaults.AuthenticationScheme, ClaimTypes.Name, ClaimTypes.Role);

        await http.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(identity), new AuthenticationProperties { IsPersistent = keep });

        var cookie = SetCookieHeaderValue.ParseList(http.Response.Headers.SetCookie.OfType<string>().ToList()).First(c => c.Name.Value!.StartsWith(AdminAuthenticationDefaults.CookieName, StringComparison.Ordinal));
        if (days == 0)
        {
            Assert.That(cookie.Expires, Is.Null);
        }
        else
        {
            Assert.That(cookie.Expires, Is.EqualTo(DateTimeOffset.UtcNow.AddDays(days)).Within(TimeSpan.FromMinutes(2)));
        }
    }

    /// <summary>A visit after an hour or more starts the time anew, not only after half of it has passed.</summary>
    /// <param name="hoursElapsed">Hours since the last renewal.</param>
    /// <param name="hoursLeft">Hours left.</param>
    /// <param name="renew">Whether the cookie is renewed.</param>
    [TestCase(0.5, 719.5, false)]
    [TestCase(1, 719, true)]
    [TestCase(24, 144, true)]
    [TestCase(0.4, 0.2, true)]
    public void VisitStartsTheTimeAnew(double hoursElapsed, double hoursLeft, bool renew) =>
        Assert.That(AdminPanelAuthExtensions.IsSessionRenewalDue(TimeSpan.FromHours(hoursElapsed), TimeSpan.FromHours(hoursLeft)), Is.EqualTo(renew));
}
