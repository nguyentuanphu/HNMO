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
using Microsoft.AspNetCore.Hosting;
using HNMO.GameLogic;
using HNMO.Integrity;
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
    private string _pictureFolder = null!;
    private WebsiteThemePictures _pictures = null!;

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

        // A picture folder with only two of the website's pictures: the other themes fall back to the colour preview.
        this._pictureFolder = Path.Combine(Path.GetTempPath(), "hnmo-theme-pictures-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(this._pictureFolder);
        File.WriteAllBytes(Path.Combine(this._pictureFolder, "azure.webp"), [1, 2, 3]);
        File.WriteAllBytes(Path.Combine(this._pictureFolder, "ember.webp"), [1, 2, 3]);
        this._pictures = new WebsiteThemePictures(this._pictureFolder);
        this._context.Services.AddSingleton(_ => this._pictures);
        this._context.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
    }

    /// <summary>Gives the culture back.</summary>
    [TearDown]
    public void TearDown()
    {
        this._context.Dispose();
        CultureInfo.CurrentUICulture = this._oldCulture;
        Directory.Delete(this._pictureFolder, true);
    }

    /// <summary>A host without the community pages reads that the website doesn't show them; the settings stay open.</summary>
    [Test]
    public void SaysWhenTheWebsiteDoesNotShowThem()
    {
        HostFeatureSource.Use(now => new HostFeatureRules(false, null, now));
        try
        {
            var cut = this._context.Render<WebsiteAppearance>();
            cut.WaitForAssertion(() => Assert.That(cut.Find("#host-function-community-pages a").GetAttribute("href"), Is.EqualTo("host-profile")), Timeout);
            Assert.That(cut.FindAll("#wa-save"), Is.Not.Empty);
        }
        finally
        {
            HostFeatureSource.Use(null);
        }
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

    /// <summary>The preview shows the chosen theme before it's saved.</summary>
    [Test]
    public void ThePreviewFollowsTheChosenTheme()
    {
        var page = this._context.Render<WebsiteAppearance>();
        page.WaitForState(() => page.FindAll(".wa-option").Count == 6, Timeout);
        Assert.That(page.Find(".banner-preview").GetAttribute("style"), Does.Contain("--bp-bg:#091626"));
        Assert.That(page.Find(".banner-preview__picture").GetAttribute("src"), Is.EqualTo("images/portal-themes/azure.webp"));
        Assert.That(page.Find(".banner-preview__name").TextContent, Does.Contain("Henry Realm"));

        page.Find("#wa-theme-jade").Change(true);
        Assert.That(page.Find(".banner-preview").GetAttribute("style"), Does.Contain("--bp-bg:#081d18"));
        Assert.That(page.FindAll(".banner-preview__picture"), Is.Empty, "This theme's picture is missing.");
    }

    /// <summary>
    /// Each card shows the website's own picture of its theme (Classic uses Ember's, as on the website); a theme
    /// whose picture is missing keeps the colour preview, and a picture that can't load hides itself.
    /// </summary>
    [Test]
    public void ShowsTheWebsitePicturesAndFallsBackToTheColourPreview()
    {
        var page = this._context.Render<WebsiteAppearance>();
        page.WaitForState(() => page.FindAll(".wa-option").Count == 6, Timeout);

        Assert.That(page.Find(".wa-option[data-theme=azure] .wa-preview__picture").GetAttribute("src"), Is.EqualTo("images/portal-themes/azure.webp"));
        Assert.That(page.Find(".wa-option[data-theme=ember] .wa-preview__picture").GetAttribute("src"), Is.EqualTo("images/portal-themes/ember.webp"));
        Assert.That(page.Find(".wa-option[data-theme=classic] .wa-preview__picture").GetAttribute("src"), Is.EqualTo("images/portal-themes/ember.webp"));
        Assert.That(page.FindAll(".wa-preview__picture"), Has.Count.EqualTo(3));
        foreach (var missing in new[] { "jade", "violet", "parchment" })
        {
            Assert.That(page.FindAll($".wa-option[data-theme={missing}] .wa-preview__picture"), Is.Empty, missing);
            Assert.That(page.Find($".wa-option[data-theme={missing}] .wa-preview__title").TextContent, Is.EqualTo("Henry Realm"), missing);
        }

        foreach (var picture in page.FindAll(".wa-preview__picture"))
        {
            Assert.That(picture.GetAttribute("onerror"), Is.EqualTo("this.hidden=true"), "a picture that can't load shows the colour preview");
            Assert.That(picture.GetAttribute("alt"), Is.Empty);
            Assert.That(picture.ParentElement!.ClassList, Does.Contain("wa-preview"));
        }
    }

    /// <summary>Without the website's picture folder every card keeps its colour preview, and the page still saves.</summary>
    [Test]
    public void WithoutThePictureFolderOnlyTheColourPreviewsAreShown()
    {
        this._pictures = new WebsiteThemePictures(null);
        var page = this._context.Render<WebsiteAppearance>();
        page.WaitForState(() => page.FindAll(".wa-option").Count == 6, Timeout);

        Assert.That(page.FindAll(".wa-preview__picture"), Is.Empty);
        Assert.That(page.FindAll(".wa-preview .wa-preview__hero"), Has.Count.EqualTo(6));
        page.Find("#wa-theme-jade").Change(true);
        Assert.That(page.Find("#wa-save").HasAttribute("disabled"), Is.False);
    }

    /// <summary>
    /// The picture of every theme is the website's own (<c>--theme-art</c> of <c>website-themes.css</c>) and is in the
    /// website's folder, which the admin host finds when run from the sources.
    /// </summary>
    [Test]
    public void PicturesAreThoseOfTheWebsite()
    {
        var css = File.ReadAllText(FindRepositoryFile(Path.Combine("client", "web", "public", "website-themes.css")));
        var folder = WebsiteThemePictures.FindDirectory(NUnit.Framework.TestContext.CurrentContext.TestDirectory, NUnit.Framework.TestContext.CurrentContext.TestDirectory, null);
        Assert.That(folder, Is.EqualTo(Path.GetDirectoryName(FindRepositoryFile(Path.Combine("client", "web", "public", "images", "portal-themes", "azure.webp")))));
        var pictures = new WebsiteThemePictures(folder);
        foreach (var theme in Enum.GetValues<WebsiteTheme>())
        {
            var id = theme.ToString().ToLowerInvariant();
            var rule = Regex.Match(css, ":root\\[data-website-theme=\"" + id + "\"\\]\\s*\\{([^}]*)\\}").Groups[1].Value;
            var art = Regex.Match(rule, "--theme-art:url\\('/images/portal-themes/([^']+)'\\)").Groups[1].Value;
            Assert.That(WebsiteThemePictures.FileName(theme), Is.EqualTo(art), id);
            Assert.That(pictures.UrlFor(theme), Is.EqualTo("images/portal-themes/" + art), id);
        }
    }

    /// <summary>In a package the pictures are in <c>web/&lt;WebRoot&gt;</c> next to the server folder.</summary>
    /// <param name="webRoot">The web root of the host settings.</param>
    [TestCase(null)]
    [TestCase("site")]
    public void FindsThePackagedPictureFolder(string? webRoot)
    {
        var root = Path.Combine(Path.GetTempPath(), "hnmo-package-" + Guid.NewGuid().ToString("N"));
        try
        {
            var server = Directory.CreateDirectory(Path.Combine(root, "server")).FullName;
            var folder = Directory.CreateDirectory(Path.Combine(root, "web", webRoot ?? "wwwroot", "images", "portal-themes")).FullName;
            Assert.That(WebsiteThemePictures.FindDirectory(server, server, webRoot), Is.EqualTo(folder));
            Assert.That(WebsiteThemePictures.FindDirectory(server, server, webRoot == null ? "other" : null), Is.Null, "another web root has no pictures");
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    /// <summary>The admin host serves the picture folder at the website's path, and nothing else of the website.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TheAdminHostServesOnlyThePictureFolderAsync()
    {
        File.WriteAllText(Path.Combine(this._pictureFolder, "..", Path.GetFileName(this._pictureFolder) + "-secret.txt"), "not served");
        var builder = Microsoft.AspNetCore.Builder.WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddSingleton(this._pictures);
        await using var app = builder.Build();
        app.UseWebsiteThemePictures();
        await app.StartAsync().ConfigureAwait(false);
        try
        {
            using var client = new System.Net.Http.HttpClient { BaseAddress = new Uri(app.Urls.First()) };
            using var picture = await client.GetAsync(new Uri("images/portal-themes/azure.webp", UriKind.Relative)).ConfigureAwait(false);
            Assert.That(picture.StatusCode, Is.EqualTo(System.Net.HttpStatusCode.OK));
            Assert.That(picture.Content.Headers.ContentType?.MediaType, Is.EqualTo("image/webp"));
            using var missing = await client.GetAsync(new Uri("images/portal-themes/jade.webp", UriKind.Relative)).ConfigureAwait(false);
            Assert.That(missing.StatusCode, Is.EqualTo(System.Net.HttpStatusCode.NotFound));
            using var outside = await client.GetAsync(new Uri("images/portal-themes/..%2F" + Path.GetFileName(this._pictureFolder) + "-secret.txt", UriKind.Relative)).ConfigureAwait(false);
            Assert.That(outside.StatusCode, Is.EqualTo(System.Net.HttpStatusCode.NotFound));
        }
        finally
        {
            await app.StopAsync().ConfigureAwait(false);
            File.Delete(Path.Combine(this._pictureFolder, "..", Path.GetFileName(this._pictureFolder) + "-secret.txt"));
        }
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
        Assert.That(entry.GroupId, Is.EqualTo("identity-website"));
        var identity = AdminNavCatalog.Groups.Single(g => g.Id == "identity-website").Entries.ToList();
        Assert.That(identity.IndexOf(entry), Is.EqualTo(identity.FindIndex(e => e.Route == "host-profile") + 1), "right after Host profile, in Identity & Website");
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
