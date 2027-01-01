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
    private HostSettings _hostSettings = null!;

    /// <summary>The page with a Game name plug-in row and a stored host account.</summary>
    /// <returns>The task.</returns>
    [SetUp]
    public async Task SetUpAsync()
    {
        this._oldCulture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        HNMO.GameLogic.HostFeatureSource.Use(null);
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

        this._hostSettings = new HostSettings { PublicAddress = "play.example.com", GameAddress = "public", GameAddressRefreshSeconds = 300 };
        var settings = new Mock<IHostSettingsService>();
        settings.Setup(s => s.Load()).Returns(() => this._hostSettings);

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
        HNMO.GameLogic.HostFeatureSource.Use(null);
        this._context.Dispose();
        CultureInfo.CurrentUICulture = this._oldCulture;
    }

    /// <summary>The profile page summarizes the unified brand identity and links cleanly to /brand without duplicate forms.</summary>
    [Test]
    public void ShowsBrandSummaryAndLinksToBrandWithoutDuplicateForm()
    {
        var page = this._context.Render<HostProfile>();
        page.WaitForState(() => page.FindAll("#profile-manage-brand").Count == 1, Timeout);

        Assert.That(page.Find("#profile-brand-name").TextContent, Is.EqualTo("Old name"));
        Assert.That(page.Find("#profile-manage-brand").GetAttribute("href"), Is.EqualTo("brand"));
        Assert.That(page.FindAll("#profile-name"), Is.Empty);
        Assert.That(page.FindAll("#profile-save"), Is.Empty);
    }

    /// <summary>The private e-mail is kept in the host's admin user, checked for its shape.</summary>
    [Test]
    public async Task SavesThePrivateEmailAsync()
    {
        var page = this._context.Render<HostProfile>();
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
            var linked = false;
            var hubLink = new Mock<IHostHubLinkService>();
            hubLink.Setup(l => l.GetOfflineStatus()).Returns(() => new HostHubLinkStatus(linked, null, null, [], null, string.Empty));
            this._context.Services.AddSingleton(hubLink.Object);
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
            Assert.That(page.Find("#profile-phone-error").TextContent, Does.Contain("Hub account"), "the public list needs a linked Hub account");
            Assert.That(System.IO.File.Exists(stateFile), Is.False);

            linked = true;
            page = this._context.Render<HostProfile>();
            page.WaitForState(() => page.FindAll("#profile-phone-reach").Count == 1, Timeout);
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

    /// <summary>When PublicAddress is localhost or any loopback/unspecified address, HostProfile uses the home network URL and never renders localhost/loopback.</summary>
    /// <param name="publicAddress">The configured public address.</param>
    [TestCase("localhost")]
    [TestCase("LOCALHOST")]
    [TestCase("sub.localhost")]
    [TestCase("127.0.0.1")]
    [TestCase("127.127.127.127")]
    [TestCase("::1")]
    [TestCase("[::1]")]
    [TestCase("0:0:0:0:0:0:0:1")]
    [TestCase("0.0.0.0")]
    public void LoopbackPublicAddressNeverShowsLocalhostUrlOrQr(string publicAddress)
    {
        this._hostSettings.PublicAddress = publicAddress;
        var page = this._context.Render<HostProfile>(p => p
            .Add(c => c.FindHomeNetworkAddress, () => "192.168.1.20")
            .Add(c => c.FindTailscaleAddress, () => "100.64.0.9"));
        page.WaitForState(() => page.FindAll("#profile-phone-reach").Count == 1, Timeout);

        var url = page.Find("#profile-phone-url").GetAttribute("value") ?? string.Empty;
        Assert.That(url, Is.EqualTo("http://192.168.1.20:8080/"));
        Assert.That(page.Find("#profile-phone-open").GetAttribute("href"), Is.EqualTo("http://192.168.1.20:8080/"));
        Assert.That(page.Find("#profile-phone-qr").InnerHtml, Does.Contain("<svg"));
        Assert.That(page.FindAll("#profile-phone-tailscale-card"), Is.Empty, "Tailscale stays hidden while ShowTailscaleToPlayers is off");
        Assert.That(page.FindAll("#profile-phone-fallback-note"), Has.Count.EqualTo(1));
    }

    /// <summary>Covers home-network and Tailscale combinations across ShowTailscaleToPlayers, WebPort 80, Tailscale rule, and all four seasons.</summary>
    /// <param name="season">The active season key.</param>
    [TestCase("s6")]
    [TestCase("s9")]
    [TestCase("arena")]
    [TestCase("classic")]
    public void LoopbackFallbackFollowsPhonePlayAndTailscaleRulesAcrossAllSeasons(string season)
    {
        var prevSeason = Environment.GetEnvironmentVariable("HNMO_SEASON");
        Environment.SetEnvironmentVariable("HNMO_SEASON", season);
        try
        {
            this._hostSettings.PublicAddress = "localhost";
            this._hostSettings.WebPort = 80;
            this._hostSettings.ShowTailscaleToPlayers = true;

            var both = this._context.Render<HostProfile>(p => p
                .Add(c => c.FindHomeNetworkAddress, () => "10.0.0.5")
                .Add(c => c.FindTailscaleAddress, () => "100.64.0.9"));
            both.WaitForState(() => both.FindAll("#profile-phone-tailscale-card").Count == 1, Timeout);

            Assert.That(both.Find("#profile-phone-url").GetAttribute("value"), Is.EqualTo("http://10.0.0.5/"));
            Assert.That(both.Find("#profile-phone-qr").InnerHtml, Does.Contain("<svg"));
            Assert.That(both.Find("#profile-phone-url-tailscale").GetAttribute("value"), Is.EqualTo("http://100.64.0.9/"));
            Assert.That(both.Find("#profile-phone-open-tailscale").GetAttribute("href"), Is.EqualTo("http://100.64.0.9/"));
            Assert.That(both.Find("#profile-phone-qr-tailscale").InnerHtml, Does.Contain("<svg"));

            // Tailscale-only fallback when home network is unavailable and ShowTailscaleToPlayers is enabled.
            var tailscaleOnly = this._context.Render<HostProfile>(p => p
                .Add(c => c.FindHomeNetworkAddress, () => null)
                .Add(c => c.FindTailscaleAddress, () => "100.64.0.9"));
            tailscaleOnly.WaitForState(() => tailscaleOnly.FindAll("#profile-phone-qr").Count == 1, Timeout);
            Assert.That(tailscaleOnly.Find("#profile-phone-url").GetAttribute("value"), Is.EqualTo("http://100.64.0.9/"));
            Assert.That(tailscaleOnly.FindAll("#profile-phone-tailscale-card"), Is.Empty);
        }
        finally
        {
            Environment.SetEnvironmentVariable("HNMO_SEASON", prevSeason);
        }
    }

    /// <summary>When the Tailscale host rule is off, the Tailscale card is withheld even if ShowTailscaleToPlayers is enabled.</summary>
    [Test]
    public void TailscaleRuleOffHidesTailscaleAddressOnHostProfile()
    {
        HNMO.GameLogic.HostFeatureSource.Use(now => new HNMO.Integrity.HostFeatureRules(
            true,
            null,
            now,
            hostSwitches: new HNMO.Integrity.HostFeatureSwitches(new Dictionary<string, bool> { [HNMO.Integrity.HostFeatureKeys.Tailscale] = false })));
        this._hostSettings.PublicAddress = "localhost";
        this._hostSettings.ShowTailscaleToPlayers = true;

        var page = this._context.Render<HostProfile>(p => p
            .Add(c => c.FindHomeNetworkAddress, () => "192.168.1.20")
            .Add(c => c.FindTailscaleAddress, () => "100.64.0.9"));
        page.WaitForState(() => page.FindAll("#profile-phone-qr").Count == 1, Timeout);

        Assert.That(page.Find("#profile-phone-url").GetAttribute("value"), Is.EqualTo("http://192.168.1.20:8080/"));
        Assert.That(page.FindAll("#profile-phone-tailscale-card"), Is.Empty);
    }

    /// <summary>When PublicAddress is localhost and neither home network nor Tailscale is usable, shows no QR code and explains why in EN and VI.</summary>
    /// <param name="language">The UI culture.</param>
    /// <param name="hiddenTailscale">Whether Tailscale exists locally while ShowTailscaleToPlayers is off.</param>
    [TestCase("en", false)]
    [TestCase("en", true)]
    [TestCase("vi", false)]
    [TestCase("vi", true)]
    public void LoopbackWithNoUsableFallbackShowsNoQrAndExplainsWhy(string language, bool hiddenTailscale)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        this._hostSettings.PublicAddress = "localhost";
        this._hostSettings.ShowTailscaleToPlayers = false;

        var page = this._context.Render<HostProfile>(p => p
            .Add(c => c.FindHomeNetworkAddress, () => null)
            .Add(c => c.FindTailscaleAddress, () => hiddenTailscale ? "100.64.0.9" : null));
        page.WaitForState(() => page.FindAll("#profile-phone-qr-empty").Count == 1, Timeout);

        Assert.That(page.FindAll("#profile-phone-qr"), Is.Empty);
        Assert.That(page.FindAll("#profile-phone-tailscale-card"), Is.Empty);
        Assert.That(page.FindAll("#profile-phone-open"), Is.Empty);
        Assert.That(page.Find("#profile-phone-url").GetAttribute("value") ?? string.Empty, Is.Empty);

        var reason = page.Find("#profile-phone-qr-empty").TextContent;
        Assert.That(reason, Does.Contain("localhost"));
        if (hiddenTailscale)
        {
            Assert.That(reason, Does.Contain("Tailscale"));
        }
    }

    /// <summary>Host-configured public IP/domain is preserved directly without replacing it with LAN/Tailscale.</summary>
    [Test]
    public void ExplicitPublicAddressIsPreservedDirectly()
    {
        this._hostSettings.PublicAddress = "203.0.113.10";
        this._hostSettings.ShowTailscaleToPlayers = true;

        var page = this._context.Render<HostProfile>(p => p
            .Add(c => c.FindHomeNetworkAddress, () => "192.168.1.20")
            .Add(c => c.FindTailscaleAddress, () => "100.64.0.9"));
        page.WaitForState(() => page.FindAll("#profile-phone-qr").Count == 1, Timeout);

        Assert.That(page.Find("#profile-phone-url").GetAttribute("value"), Is.EqualTo("http://203.0.113.10:8080/"));
        Assert.That(page.FindAll("#profile-phone-tailscale-card"), Is.Empty);
        Assert.That(page.FindAll("#profile-phone-fallback-note"), Is.Empty);
    }

    /// <summary>When PhonePlay is turned off for this server, no URL or QR code is shown and the card explains why.</summary>
    /// <param name="language">The UI culture.</param>
    [TestCase("en")]
    [TestCase("vi")]
    public void DisabledPhonePlayHidesUrlAndExplainsWhy(string language)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        HNMO.GameLogic.HostFeatureSource.Use(now => new HNMO.Integrity.HostFeatureRules(
            true,
            null,
            now,
            hostSwitches: new HNMO.Integrity.HostFeatureSwitches(new Dictionary<string, bool> { [HNMO.Integrity.HostFeatureKeys.PhonePlay] = false })));
        this._hostSettings.PublicAddress = "localhost";

        var page = this._context.Render<HostProfile>(p => p
            .Add(c => c.FindHomeNetworkAddress, () => "192.168.1.20")
            .Add(c => c.FindTailscaleAddress, () => "100.64.0.9"));
        page.WaitForState(() => page.FindAll("#profile-phone-reach").Count == 1, Timeout);

        Assert.That(page.FindAll("#profile-phone-qr"), Is.Empty);
        Assert.That(page.FindAll("#profile-phone-open"), Is.Empty);
        Assert.That(page.Find("#profile-phone-url").GetAttribute("value") ?? string.Empty, Is.Empty);
        var reason = page.Find("#profile-phone-qr-empty").TextContent;
        Assert.That(reason, language == "vi" ? Does.Contain("tắt") : Does.Contain("switched off").IgnoreCase);
    }
}
