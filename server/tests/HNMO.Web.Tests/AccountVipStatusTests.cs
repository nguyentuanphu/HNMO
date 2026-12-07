// <copyright file="AccountVipStatusTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Globalization;
using Bunit;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Components;
using HNMO.Web.AdminPanel.Operations;

/// <summary>
/// The VIP status on the account page (owner request 6 Dec 2026): the level and end date, or "No VIP"; the "Manage VIP"
/// link only for those who can open the VIP page.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class AccountVipStatusTests
{
    private static readonly IReadOnlySet<string> Administrator = new HashSet<string> { AdminPolicies.Administrator, AdminPolicies.Operator, AdminPolicies.CashShop };
    private static readonly IReadOnlySet<string> Operator = new HashSet<string> { AdminPolicies.Operator };

    private CultureInfo _previous = null!;

    /// <summary>English by default.</summary>
    [SetUp]
    public void SetUp()
    {
        this._previous = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
    }

    /// <summary>Restores the language.</summary>
    [TearDown]
    public void TearDown() => CultureInfo.CurrentUICulture = this._previous;

    /// <summary>An active subscription shows the level and the end date; Administrators get the link to the VIP page.</summary>
    /// <param name="culture">The language.</param>
    /// <param name="level">The expected level name.</param>
    [TestCase("en", "Gold")]
    [TestCase("vi", "Vàng")]
    public void ShowsTheLevelAndTheLinkForAdministrators(string culture, string level)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        using var context = new BunitContext();
        var status = new VipAdminAccount("ann", 2, "Gold", "Vàng", new DateTime(2026, 12, 20, 12, 0, 0, DateTimeKind.Utc));
        var asked = new List<string>();
        var component = context.Render<AccountVipStatus>(parameters => parameters
            .Add(p => p.LoginName, "ann")
            .Add(p => p.AllowedPolicies, Administrator)
            .Add(p => p.Reader, (login, _) => { asked.Add(login); return ValueTask.FromResult<VipAdminAccount?>(status); }));

        Assert.That(asked, Is.EqualTo(new[] { "ann" }));
        Assert.That(component.Find("#account-vip-state").TextContent, Is.EqualTo(level));
        Assert.That(component.Find("#account-vip-until").TextContent, Does.Contain("2026-12-20"));
        var manage = component.Find("#account-vip-manage");
        Assert.That(manage.GetAttribute("href"), Is.EqualTo("vip"));
        Assert.That(manage.TextContent, Is.EqualTo(culture == "vi" ? "Quản lý VIP" : "Manage VIP"));
    }

    /// <summary>Operators see the status but no link to the VIP page, which they can't open.</summary>
    [Test]
    public void OperatorsSeeTheStatusWithoutTheLink()
    {
        using var context = new BunitContext();
        var component = context.Render<AccountVipStatus>(parameters => parameters
            .Add(p => p.LoginName, "ann")
            .Add(p => p.AllowedPolicies, Operator)
            .Add(p => p.Reader, (_, _) => ValueTask.FromResult<VipAdminAccount?>(new("ann", 1, "Silver", "Bạc", DateTime.UtcNow.AddDays(3)))));

        Assert.That(component.Find("#account-vip-state").TextContent, Is.EqualTo("Silver"));
        Assert.That(component.FindAll("#account-vip-manage"), Is.Empty);
    }

    /// <summary>Without a subscription the page says so, in both languages.</summary>
    /// <param name="culture">The language.</param>
    /// <param name="text">The expected text.</param>
    [TestCase("en", "No VIP")]
    [TestCase("vi", "Không có VIP")]
    public void NoSubscriptionSaysNoVip(string culture, string text)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        using var context = new BunitContext();
        var component = context.Render<AccountVipStatus>(parameters => parameters
            .Add(p => p.LoginName, "bob")
            .Add(p => p.AllowedPolicies, Operator)
            .Add(p => p.Reader, (_, _) => ValueTask.FromResult<VipAdminAccount?>(null)));

        Assert.That(component.Find("#account-vip-state").TextContent, Is.EqualTo(text));
        Assert.That(component.FindAll("#account-vip-until, #account-vip-manage"), Is.Empty);
    }
}
