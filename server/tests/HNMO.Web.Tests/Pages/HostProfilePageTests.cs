// <copyright file="HostProfilePageTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
using System.Threading;
using Bunit;
using Bunit.TestDoubles;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Tests.AdminAuth;
using HNMO.Web.Tests.Mcp;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>
/// The host profile page: the public fields go into the Game name plug-in (which the website reads), the private
/// e-mail into the host's admin user, and nothing private reaches the website.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class HostProfilePageTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private BunitContext _context = null!;
    private CultureInfo _oldCulture = null!;
    private InMemoryPersistenceContextProvider _provider = null!;
    private InMemoryAdminUserRepository _users = null!;
    private AdminUser _user = null!;

    /// <summary>The page with a Game name plug-in row and a stored host account.</summary>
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
            var plugin = setup.CreateNew<PlugInConfiguration>();
            plugin.TypeId = typeof(GameNamePlugIn).GUID;
            plugin.IsActive = true;
            plugin.CustomConfiguration = JsonSerializer.Serialize(new GameNameConfiguration { Name = "Old name", AccentColor = "#112233", ZaloLink = "https://zalo.example/x" });
            configuration.PlugInConfigurations.Add(plugin);
            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        var source = new Mock<IDataSource<GameConfiguration>>();
        source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(configuration);
        var manager = new PlugInManager([], NullLoggerFactory.Instance, null, null);
        var writes = new PluginWriteOperations(this._provider, source.Object, manager, AdminOperationTestServices.CreateExecutor(), new AdminChangeConfirmation(TimeProvider.System), new AdminWriteSettings { ReadOnly = false });

        this._users = new InMemoryAdminUserRepository();
        this._user = AdminPanelSetupModeTests.CreateUser("henry");
        this._user.PasswordHash = "x";
        this._user.SecurityStamp = "s";
        await this._users.AddAsync(this._user).ConfigureAwait(false);

        var settings = new Mock<IHostSettingsService>();
        settings.Setup(s => s.Load()).Returns(new HostSettings { PublicAddress = "play.example.com", GameAddress = "public", GameAddressRefreshSeconds = 300 });

        this._context = new BunitContext();
        this._context.JSInterop.Mode = JSRuntimeMode.Loose;
        var services = this._context.Services;
        services.AddLogging();
        services.AddDataProtection();
        services.AddSingleton<IPersistenceContextProvider>(this._provider);
        services.AddSingleton(writes);
        services.AddSingleton(settings.Object);
        services.AddSingleton(Mock.Of<IToastService>());
        services.AddSingleton<IAdminUserRepository>(this._users);
        services.AddSingleton(Microsoft.Extensions.Options.Options.Create(new AdminPanelAuthOptions()));
        services.AddSingleton<AdminUserSecretProtector>();
        services.AddSingleton<IPasswordHasher<AdminUser>, BCryptPasswordHasher>();
        services.AddSingleton<BootstrapAdminUserProvider>();
        services.AddScoped<AdminUserStore>();
        services.AddScoped<IUserStore<AdminUser>>(provider => provider.GetRequiredService<AdminUserStore>());
        services.AddIdentityCore<AdminUser>().AddDefaultTokenProviders();
        services.AddScoped<CurrentAdminUserService>();
        var authorization = this._context.AddAuthorization();
        authorization.SetAuthorized("henry");
        authorization.SetRoles(AdminRoles.Administrator);
        authorization.SetPolicies(AdminPolicies.Administrator);
        authorization.SetClaims(new Claim(ClaimTypes.NameIdentifier, this._user.Id.ToString()));
        services.AddScoped<AdminPolicyGuard>();
        this._context.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
    }

    /// <summary>Gives the culture back.</summary>
    [TearDown]
    public void TearDown()
    {
        this._context.Dispose();
        CultureInfo.CurrentUICulture = this._oldCulture;
    }

    /// <summary>The public fields are saved into the plug-in; colors and other links stay as they were.</summary>
    [Test]
    public async Task SavesThePublicFieldsAndKeepsTheRestAsync()
    {
        var page = this._context.Render<HostProfile>();
        page.WaitForState(() => page.FindAll("#profile-save").Count == 1, Timeout);
        Assert.That(page.Find("#profile-name").GetAttribute("value"), Is.EqualTo("Old name"));

        page.Find("#profile-name").Input("New name");
        page.Find("#profile-description").Input("A server for friends.");
        page.Find("#profile-website").Input("https://example.test/");
        page.Find("#profile-discord").Input("https://discord.gg/abc");
        page.Find("#profile-save").Click();

        GameNameConfiguration? saved = null;
        page.WaitForState(
            () =>
            {
                saved = PlugInSettings.ReadStoredAsync<GameNameConfiguration>(this._provider, typeof(GameNamePlugIn), default).GetAwaiter().GetResult().Settings;
                return saved?.Name == "New name";
            },
            Timeout);
        Assert.That(saved!.ShortDescription, Is.EqualTo("A server for friends."));
        Assert.That(saved.WebsiteLink, Is.EqualTo("https://example.test/"));
        Assert.That(saved.DiscordLink, Is.EqualTo("https://discord.gg/abc"));
        Assert.That(saved.AccentColor, Is.EqualTo("#112233"), "other brand settings stay");
        Assert.That(saved.ZaloLink, Is.EqualTo("https://zalo.example/x"));
        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>A link that isn't HTTPS is refused with a message and nothing is saved.</summary>
    [Test]
    public void RefusesALinkThatIsNotHttps()
    {
        var page = this._context.Render<HostProfile>();
        page.WaitForState(() => page.FindAll("#profile-save").Count == 1, Timeout);

        page.Find("#profile-website").Input("http://example.test/");
        page.Find("#profile-save").Click();

        Assert.That(page.Find("#profile-errors").TextContent, Does.Contain("HTTPS"));
        var stored = PlugInSettings.ReadStoredAsync<GameNameConfiguration>(this._provider, typeof(GameNamePlugIn), default).GetAwaiter().GetResult().Settings;
        Assert.That(stored!.Name, Is.EqualTo("Old name"));
    }

    /// <summary>Invalid or non-HTTPS Zalo/Facebook links are refused with an error and not saved; valid HTTPS links and hex colors save cleanly.</summary>
    [Test]
    public void ValidatesZaloFacebookAndColorsBeforeSaving()
    {
        var page = this._context.Render<HostProfile>();
        page.WaitForState(() => page.FindAll("#profile-save").Count == 1, Timeout);

        page.Find("#profile-zalo").Input("http://zalo.me/bad");
        page.Find("#profile-facebook").Input("not-a-url");
        page.Find("#profile-save").Click();

        var errors = page.Find("#profile-errors").TextContent;
        Assert.That(errors, Does.Contain("Zalo").And.Contain("HTTPS"));
        Assert.That(errors, Does.Contain("Facebook").And.Contain("HTTPS"));
        var unchanged = PlugInSettings.ReadStoredAsync<GameNameConfiguration>(this._provider, typeof(GameNamePlugIn), default).GetAwaiter().GetResult().Settings;
        Assert.That(unchanged!.ZaloLink, Is.EqualTo("https://zalo.example/x"));

        page.Find("#profile-zalo").Input("https://zalo.me/g/valid");
        page.Find("#profile-facebook").Input("https://facebook.com/hnmo");
        page.Find("#profile-color-accent").Input("#ABCDEF");
        page.Find("#profile-save").Click();

        GameNameConfiguration? saved = null;
        page.WaitForState(
            () =>
            {
                saved = PlugInSettings.ReadStoredAsync<GameNameConfiguration>(this._provider, typeof(GameNamePlugIn), default).GetAwaiter().GetResult().Settings;
                return saved?.FacebookLink == "https://facebook.com/hnmo";
            },
            Timeout);
        Assert.That(saved!.ZaloLink, Is.EqualTo("https://zalo.me/g/valid"));
        Assert.That(saved.AccentColor, Is.EqualTo("#ABCDEF"));
    }

    /// <summary>The private e-mail is kept in the host's admin user, checked for its shape.</summary>
    [Test]
    public async Task SavesThePrivateEmailAsync()
    {
        var page = this._context.Render<HostProfile>();
        page.WaitForState(() => page.FindAll("#profile-save").Count == 1, Timeout);
        page.WaitForState(() => page.FindAll("#profile-email-save").Count == 1, Timeout);
        Assert.That(page.Find("#profile-login").TextContent, Is.EqualTo("henry"));

        page.Find("#profile-email").Input("nope");
        page.Find("#profile-email-save").Click();
        Assert.That(page.Find("#profile-email-error").TextContent, Does.Contain("e-mail"));
        Assert.That((await this._users.GetByIdAsync(this._user.Id).ConfigureAwait(false))!.Email, Is.Null);

        page.Find("#profile-email").Input("me@example.com");
        page.Find("#profile-email-save").Click();
        page.WaitForState(() => this._users.GetByIdAsync(this._user.Id).AsTask().GetAwaiter().GetResult()!.Email == "me@example.com", Timeout);
    }

    /// <summary>What the website gets holds the public fields only, and never the e-mail or the address.</summary>
    [Test]
    public void TheWebsiteGetsOnlyThePublicFields()
    {
        var brand = WebsiteBrand.FromConfiguration(new GameNameConfiguration
        {
            ShortDescription = " Hello\u0001 world ",
            WebsiteLink = "https://example.test/",
            DiscordLink = "http://not-https.test",
            LogoUrl = "/images/logo.png",
        });

        Assert.That(brand.ShortDescription, Is.EqualTo("Hello world"));
        Assert.That(brand.WebsiteLink, Is.EqualTo("https://example.test/"));
        Assert.That(brand.DiscordLink, Is.Null, "an http link is dropped");
        var json = JsonSerializer.Serialize(brand);
        Assert.That(json.ToLowerInvariant(), Does.Not.Contain("email").And.Not.Contain("publicaddress").And.Not.Contain("adminpath"));
        Assert.That(WebsiteBrand.FromConfiguration(new GameNameConfiguration { ShortDescription = new string('x', 500) }).ShortDescription, Has.Length.EqualTo(200));
    }

    /// <summary>i251 A2: HostProfile shows GameAddress and its refresh interval with link to host settings.</summary>
    [Test]
    public void ShowsConfiguredGameAddressOnProfile()
    {
        var page = this._context.Render<HostProfile>();
        page.WaitForState(() => page.FindAll("#profile-game-address").Count == 1, Timeout);
        Assert.That(page.Find("#profile-public-address").TextContent, Is.EqualTo("play.example.com"));
        Assert.That(page.Find("#profile-game-address").TextContent, Is.EqualTo("public"));
    }

    /// <summary>Phone-reach renders QR code + play URL and validates/persists tunnel and directory opt-in settings.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PhoneReachGeneratesQrCodeAndPersistsTunnelAndDirectoryOptInAsync()
    {
        var stateFile = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"hnmo-host-phone-{Guid.NewGuid():N}.json");
        HostProfile.StateFilePathForTests = () => stateFile;
        try
        {
            var page = this._context.Render<HostProfile>();
            page.WaitForState(() => page.FindAll("#profile-phone-reach").Count == 1, Timeout);

            Assert.That(page.Find("#profile-phone-url").GetAttribute("value"), Does.StartWith("http://play.example.com"));
            Assert.That(page.Find("#profile-phone-qr").InnerHtml, Does.Contain("<svg"));

            page.Find("#profile-tunnel-url").Input("ftp://bad.example.com");
            await page.Find("#profile-phone-save").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
            Assert.That(page.FindAll("#profile-phone-error"), Has.Count.EqualTo(1));

            page.Find("#profile-tunnel-url").Input("https://user:secret@tunnel.example.com/mu");
            await page.Find("#profile-phone-save").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
            Assert.That(page.FindAll("#profile-phone-error"), Has.Count.EqualTo(1));
            Assert.That(page.Find("#profile-phone-url").GetAttribute("value"), Does.Not.Contain("secret"));

            page.Find("#profile-tunnel-url").Input("https://tunnel.example.com/with space");
            await page.Find("#profile-phone-save").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
            Assert.That(page.FindAll("#profile-phone-error"), Has.Count.EqualTo(1));

            page.Find("#profile-tunnel-url").Input("https://tunnel.example.com/mu");
            page.Find("#profile-directory-label").Input("SEA");
            page.Find("#profile-directory-opt-in").Change(true);
            await page.Find("#profile-phone-save").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

            page.WaitForState(() => page.FindAll("#profile-phone-error").Count == 0
                && page.Find("#profile-phone-url").GetAttribute("value") == "https://tunnel.example.com/mu", Timeout);
            Assert.That(page.Find("#profile-phone-qr").InnerHtml, Does.Contain("<svg"));

            var savedJson = await System.IO.File.ReadAllTextAsync(stateFile).ConfigureAwait(false);
            Assert.That(savedJson, Does.Contain("https://tunnel.example.com/mu"));
            Assert.That(savedJson, Does.Contain("PublicDirectoryOptIn"));
        }
        finally
        {
            HostProfile.StateFilePathForTests = null;
            if (System.IO.File.Exists(stateFile))
            {
                System.IO.File.Delete(stateFile);
            }

            if (System.IO.File.Exists(stateFile + ".bak"))
            {
                System.IO.File.Delete(stateFile + ".bak");
            }
        }
    }

    /// <summary>Saving host profile strips ASCII control characters and bidi format controls from the saved name.</summary>
    [Test]
    public void StripsControlAndBidiCharactersWhenSavingHostName()
    {
        var page = this._context.Render<HostProfile>();
        page.WaitForState(() => page.FindAll("#profile-save").Count == 1, Timeout);

        page.Find("#profile-name").Input("Dark\u0001\u0007 MU\u202E\u2066");
        page.Find("#profile-save").Click();

        GameNameConfiguration? saved = null;
        page.WaitForState(
            () =>
            {
                saved = PlugInSettings.ReadStoredAsync<GameNameConfiguration>(this._provider, typeof(GameNamePlugIn), default).GetAwaiter().GetResult().Settings;
                return saved?.Name == "Dark MU";
            },
            Timeout);
        Assert.That(saved!.Name, Is.EqualTo("Dark MU"));
    }
}
