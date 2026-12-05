// <copyright file="WebsiteAppearancePageTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using Bunit;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Tests.Mcp;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>
/// The Website appearance page under Admin profile, Brand (i117): previews of the six website themes; saving changes
/// only the theme of the Website plug-in, which the website reads.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class WebsiteAppearancePageTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private BunitContext _context = null!;
    private CultureInfo _oldCulture = null!;
    private InMemoryPersistenceContextProvider _provider = null!;

    /// <summary>The page with a Website plug-in row (Azure, a secret admin path and a Google client id).</summary>
    /// <returns>The task.</returns>
    [SetUp]
    public async Task SetUpAsync()
    {
        this._oldCulture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        this._provider = new InMemoryPersistenceContextProvider();
        GameConfiguration configuration;
        using (var setup = this._provider.CreateNewContext())
        {
            configuration = setup.CreateNew<GameConfiguration>();
            var website = setup.CreateNew<PlugInConfiguration>();
            website.TypeId = typeof(WebsitePlugIn).GUID;
            website.IsActive = true;
            website.CustomConfiguration = JsonSerializer.Serialize(new WebsiteConfiguration { Theme = WebsiteTheme.Azure, AdminPath = "secret-path", GoogleClientId = "client-1", ItemGuideEnabled = false });
            configuration.PlugInConfigurations.Add(website);
            var brand = setup.CreateNew<PlugInConfiguration>();
            brand.TypeId = typeof(GameNamePlugIn).GUID;
            brand.IsActive = true;
            brand.CustomConfiguration = JsonSerializer.Serialize(new GameNameConfiguration { Name = "Henry Realm" });
            configuration.PlugInConfigurations.Add(brand);
            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        var source = new Mock<IDataSource<GameConfiguration>>();
        source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(configuration);
        var manager = new PlugInManager([], NullLoggerFactory.Instance, null, null);
        var writes = new PluginWriteOperations(this._provider, source.Object, manager, AdminOperationTestServices.CreateExecutor(), new AdminChangeConfirmation(TimeProvider.System), new AdminWriteSettings { ReadOnly = false });

        this._context = new BunitContext();
        this._context.JSInterop.Mode = JSRuntimeMode.Loose;
        this._context.Services.AddLogging();
        this._context.Services.AddSingleton<IPersistenceContextProvider>(this._provider);
        this._context.Services.AddSingleton(writes);
        this._context.Services.AddSingleton(Mock.Of<IToastService>());
        this._context.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
    }

    /// <summary>Gives the culture back.</summary>
    [TearDown]
    public void TearDown()
    {
        this._context.Dispose();
        CultureInfo.CurrentUICulture = this._oldCulture;
    }

    /// <summary>All six themes are shown with a preview and their names; the saved one is chosen and marked.</summary>
    /// <param name="language">The interface language.</param>
    /// <param name="inUse">The "in use" badge.</param>
    [TestCase("en", "In use")]
    [TestCase("vi", "Đang dùng")]
    public void ShowsTheSixThemesWithPreviews(string language, string inUse)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        var page = this._context.Render<WebsiteAppearance>();
        page.WaitForState(() => page.FindAll(".wa-option").Count == 6, Timeout);

        Assert.That(page.FindAll(".wa-option").Select(o => o.GetAttribute("data-theme")), Is.EqualTo(new[] { "classic", "azure", "ember", "jade", "violet", "parchment" }));
        Assert.That(page.FindAll(".wa-option .wa-preview"), Has.Count.EqualTo(6));
        Assert.That(page.Find(".wa-option[data-theme=azure] .wa-preview").GetAttribute("style"), Does.Contain("--wa-bg:#091626"));
        Assert.That(page.Find(".wa-option[data-theme=azure] .wa-preview__title").TextContent, Is.EqualTo("Henry Realm"));
        Assert.That(page.Find("#wa-theme-azure").HasAttribute("checked"), Is.True);
        Assert.That(page.Find(".wa-option[data-theme=azure] .wa-current").TextContent, Is.EqualTo(inUse));
        Assert.That(page.FindAll(".wa-current"), Has.Count.EqualTo(1));
        Assert.That(page.Find(".wa-option[data-theme=jade] .form-check-label").TextContent, Is.EqualTo(language == "vi" ? "Ngọc bích" : "Jade"));
        Assert.That(page.Find("#wa-save").HasAttribute("disabled"), Is.True, "nothing to save yet");
        Assert.That(page.FindAll("label.wa-option").All(o => !string.IsNullOrWhiteSpace(o.GetAttribute("title"))), Is.True);
    }

    /// <summary>Saving changes the theme and keeps every other website setting, including the secret admin path.</summary>
    [Test]
    public void SavingChangesOnlyTheTheme()
    {
        var page = this._context.Render<WebsiteAppearance>();
        page.WaitForState(() => page.FindAll(".wa-option").Count == 6, Timeout);

        page.Find("#wa-theme-parchment").Change(true);
        Assert.That(page.FindAll("#wa-unsaved"), Has.Count.EqualTo(1));
        page.Find("#wa-save").Click();

        WebsiteConfiguration? saved = null;
        page.WaitForState(
            () =>
            {
                saved = PlugInSettings.ReadStoredAsync<WebsiteConfiguration>(this._provider, typeof(WebsitePlugIn), default).GetAwaiter().GetResult().Settings;
                return saved?.Theme == WebsiteTheme.Parchment;
            },
            Timeout);
        Assert.That(saved!.AdminPath, Is.EqualTo("secret-path"));
        Assert.That(saved.GoogleClientId, Is.EqualTo("client-1"));
        Assert.That(saved.ItemGuideEnabled, Is.False);
        page.WaitForAssertion(() => Assert.That(page.Find(".wa-option[data-theme=parchment] .wa-current"), Is.Not.Null), Timeout);
        Assert.That(page.Find("#wa-save").HasAttribute("disabled"), Is.True);
    }

    /// <summary>The page is in the menu under Admin profile, Brand, for Administrators, with a hint.</summary>
    [Test]
    public void IsInTheMenuUnderBrand()
    {
        var entry = AdminNavCatalog.FindByRoute("website-appearance")!;
        Assert.That(entry, Is.Not.Null);
        Assert.That(entry.GroupId, Is.EqualTo("profile"));
        var profile = AdminNavCatalog.Groups.Single(g => g.Id == "profile").Entries.ToList();
        Assert.That(profile.IndexOf(entry), Is.EqualTo(profile.FindIndex(e => e.Route == "host-profile") + 1), "right after Host profile, in the Brand section");
        Assert.That(AdminNavAccess.PolicyFor("website-appearance"), Is.EqualTo(AdminPolicies.Administrator));
        Assert.That(AdminNavHints.For(entry), Is.Not.Null.And.Not.Empty);
    }

    /// <summary>The previews use the colours of the website's own theme file, for every theme of the setting.</summary>
    [Test]
    public void PreviewColoursAreThoseOfTheWebsite()
    {
        var css = File.ReadAllText(FindRepositoryFile(Path.Combine("client", "web", "public", "website-themes.css")));
        Assert.That(WebsiteThemePalette.All.Select(p => p.Theme), Is.EqualTo(Enum.GetValues<WebsiteTheme>()));
        foreach (var palette in WebsiteThemePalette.All)
        {
            var rule = Regex.Match(css, ":root\\[data-website-theme=\"" + palette.Id + "\"\\]\\s*\\{([^}]*)\\}").Groups[1].Value;
            Assert.That(rule, Is.Not.Empty, palette.Id);
            string Var(string name) => Regex.Match(rule, "--" + name + ":([^;]+)").Groups[1].Value.Trim();
            Assert.That(
                new[] { palette.Background, palette.Panel, palette.Accent, palette.Text, palette.Muted, palette.Line, palette.Radius },
                Is.EqualTo(new[] { Var("bg"), Var("panel"), Var("gold"), Var("text"), Var("muted"), Var("line"), Var("theme-radius") }),
                palette.Id);
        }
    }

    private static string FindRepositoryFile(string relativePath)
    {
        for (var directory = new DirectoryInfo(NUnit.Framework.TestContext.CurrentContext.TestDirectory); directory is not null; directory = directory.Parent)
        {
            var candidate = Path.Combine(directory.FullName, relativePath);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new FileNotFoundException(relativePath);
    }
}
