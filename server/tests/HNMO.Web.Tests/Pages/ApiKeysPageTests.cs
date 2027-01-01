// <copyright file="ApiKeysPageTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System.Globalization;
using Bunit;
using HNMO.Persistence.AdminAuth;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Properties;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Tests.AdminAuth;
using HNMO.Web.Tests.NetworkAnalyzer;
using Microsoft.Extensions.DependencyInjection;
using Moq;

/// <summary>
/// Tests the API keys page's localized help and action hints.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class ApiKeysPageTests
{
    private BunitContext _context = null!;
    private CultureInfo _previousUiCulture = null!;
    private InMemoryApiKeyRepository _keys = null!;

    /// <summary>
    /// Sets up a host with an enabled key and a disabled key.
    /// </summary>
    /// <returns>The setup task.</returns>
    [SetUp]
    public async Task SetUpAsync()
    {
        this._previousUiCulture = CultureInfo.CurrentUICulture;
        var users = new InMemoryAdminUserRepository();
        await users.AddAsync(AdminPanelSetupModeTests.CreateUser("admin")).ConfigureAwait(false);
        var keys = this._keys = new InMemoryApiKeyRepository();
        await keys.AddAsync(new ApiKey { Id = Guid.NewGuid(), Name = "Website", KeyPrefix = "enabled", Roles = "Viewer" }).ConfigureAwait(false);
        await keys.AddAsync(new ApiKey { Id = Guid.NewGuid(), Name = "Bot", KeyPrefix = "disabled", Roles = "Viewer", IsDisabled = true }).ConfigureAwait(false);
        var setupMode = AdminPanelSetupModeTests.CreateSetupMode(users, keys);
        var toasts = Mock.Of<IToastService>();
        var service = new ApiKeyManagementService(keys, new TestModalService(), toasts, setupMode);

        this._context = new BunitContext();
        this._context.JSInterop.Mode = JSRuntimeMode.Loose;
        this._context.Services.AddSingleton(service);
        this._context.Services.AddSingleton(setupMode);
        this._context.Services.AddSingleton(toasts);
        this._context.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
    }

    /// <summary>
    /// Disposes the page and restores the test culture.
    /// </summary>
    [TearDown]
    public void TearDown()
    {
        this._context.Dispose();
        CultureInfo.CurrentUICulture = this._previousUiCulture;
    }

    /// <summary>
    /// The help is the page's one collapsible section (i051): closed by default, with the whole explanation inside.
    /// </summary>
    /// <param name="culture">The selected language.</param>
    /// <param name="label">The expected localized help label.</param>
    [TestCase("en", "Help")]
    [TestCase("vi", "Trợ giúp")]
    public void HelpIsOneClosedSection(string culture, string label)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        var cut = this._context.Render<ApiKeys>();
        var help = cut.Find("details.page-help");
        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("#api-keys-help-toggle"), Is.Empty);
            Assert.That(help.HasAttribute("open"), Is.False);
            Assert.That(help.QuerySelector(".page-help__label")!.TextContent, Is.EqualTo(label));
            Assert.That(help.TextContent, Does.Contain(Resources.ApiKeysHelpWhat));
            Assert.That(help.TextContent, Does.Contain(Resources.ApiKeysHelpWhen));
            Assert.That(help.TextContent, Does.Contain(Resources.ApiKeysHelpCreate));
            Assert.That(help.TextContent, Does.Contain(Resources.ApiKeysHelpButtons));
            Assert.That(help.TextContent, Does.Contain(Resources.ApiKeysHelpSafety));
        });
    }

    /// <summary>
    /// Every action has a localized hint, including copy and close after a key is created.
    /// </summary>
    /// <param name="culture">The selected language.</param>
    [TestCase("en")]
    [TestCase("vi")]
    public void AllActionsHaveHints(string culture)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        var cut = this._context.Render<ApiKeys>();
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("tbody tr"), Has.Count.EqualTo(2)));
        var create = cut.Find($"button[title='{Resources.ApiKeysHintCreate}']");
        create.Click();
        cut.WaitForAssertion(() => Assert.That(cut.FindAll(".alert-warning input[readonly]"), Has.Count.EqualTo(1)));
        var hints = cut.FindAll("button, .hn-on-off").Select(control => control.GetAttribute("title")).ToArray();
        Assert.Multiple(() =>
        {
            Assert.That(hints.All(hint => !string.IsNullOrWhiteSpace(hint)), Is.True);
            Assert.That(hints, Does.Not.Contain(Resources.ApiKeysHintHelp), "the old help button is gone (i051)");
            Assert.That(hints, Does.Contain(Resources.ApiKeysHintCreate));
            Assert.That(hints, Does.Contain(Resources.ApiKeysHintChange));
            Assert.That(hints, Does.Contain(Resources.ApiKeysHintEnable));
            Assert.That(hints, Does.Contain(Resources.ApiKeysHintDisable));
            Assert.That(hints, Does.Contain(Resources.ApiKeysHintDelete));
            Assert.That(hints, Does.Contain(Resources.ApiKeysHintCopy));
            Assert.That(hints, Does.Contain(Resources.ApiKeysHintClose));
        });

        cut.Find($"button[title='{Resources.ApiKeysHintClose}']").Click();
        Assert.That(cut.FindAll(".alert-warning input[readonly]"), Is.Empty);
    }

    /// <summary>Each key shows whether it is on, and its switch changes exactly this key.</summary>
    [Test]
    public void SwitchShowsAndChangesTheStateOfItsKey()
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        var cut = this._context.Render<ApiKeys>();
        string[] States() => cut.FindAll(".hn-on-off").Select(s => $"{s.QuerySelector("input")!.GetAttribute("aria-label")}: {s.TextContent.Trim()}").ToArray();
        cut.WaitForAssertion(() => Assert.That(States(), Is.EquivalentTo(new[] { "Website: On", "Bot: Off" })));

        cut.Find("input[aria-label='Bot']").Change(true);
        cut.WaitForAssertion(() => Assert.That(States(), Is.EquivalentTo(new[] { "Website: On", "Bot: On" })));
        cut.Find("input[aria-label='Website']").Change(false);
        cut.WaitForAssertion(() => Assert.That(States(), Is.EquivalentTo(new[] { "Website: Off", "Bot: On" })));
    }

    /// <summary>The page shows when a key ends, warns before the end and marks a key whose time is over.</summary>
    /// <param name="culture">The language.</param>
    /// <param name="noEnd">The text for no end.</param>
    /// <param name="soon">The text for an end soon.</param>
    /// <param name="expired">The text for a key whose time is over.</param>
    /// <returns>The task.</returns>
    [TestCase("en", "No end", "Ends soon", "Expired")]
    [TestCase("vi", "Không thời hạn", "Sắp hết hạn", "Đã hết hạn")]
    public async Task ShowsTheEndOfTheKeysAsync(string culture, string noEnd, string soon, string expired)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        Assert.That(this._context.Render<ApiKeys>().FindAll("#api-keys-end-soon"), Is.Empty);

        var end = DateTime.UtcNow.AddDays(13);
        await this._keys.AddAsync(new ApiKey { Id = Guid.NewGuid(), Name = "Launcher", KeyPrefix = "soon", ExpiresAt = end }).ConfigureAwait(false);
        await this._keys.AddAsync(new ApiKey { Id = Guid.NewGuid(), Name = "Partner", KeyPrefix = "over", ExpiresAt = DateTime.UtcNow.AddSeconds(-1) }).ConfigureAwait(false);
        await this._keys.AddAsync(new ApiKey { Id = Guid.NewGuid(), Name = "Tool", KeyPrefix = "later", ExpiresAt = DateTime.UtcNow.AddDays(15) }).ConfigureAwait(false);

        var cut = this._context.Render<ApiKeys>();
        string Row(string name) => cut.FindAll("tbody tr").Single(row => row.TextContent.Contains(name)).QuerySelector(".api-key-end")!.TextContent;
        Assert.Multiple(() =>
        {
            Assert.That(Row("Website"), Does.Contain(noEnd));
            Assert.That(Row("Launcher"), Does.Contain(soon).And.Contain(HNMO.Interfaces.HostSettings.ConvertFromUtc(end).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)));
            Assert.That(Row("Partner"), Does.Contain(expired));
            Assert.That(Row("Tool"), Does.Not.Contain(soon).And.Not.Contain(expired));
            Assert.That(cut.FindAll("#api-keys-end-soon"), Has.Count.EqualTo(1));
        });
    }
}
