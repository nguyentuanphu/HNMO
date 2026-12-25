// <copyright file="HostAgreementGuardTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.AdminAuth;

using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Claims;
using System.Text.Json;
using Bunit;
using HNMO.Interfaces;
using HNMO.Persistence.AdminAuth;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Components;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.Tests.Mcp;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

/// <summary>
/// The Administrator of a server whose account existed before the current host agreement is led to the agreement page and
/// can use nothing else of the panel until it is accepted; nobody else notices anything.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class HostAgreementGuardTests
{
    private const string ApiKeyText = "agreement-test-key";

    private DirectoryInfo _save = null!;
    private CultureInfo _oldCulture = null!;

    /// <summary>A save folder without an acceptance.</summary>
    [SetUp]
    public void SetUp()
    {
        this._save = Directory.CreateTempSubdirectory("hnmo-agreement-guard-");
        this._oldCulture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
    }

    /// <summary>Removes it.</summary>
    [TearDown]
    public void TearDown()
    {
        CultureInfo.CurrentUICulture = this._oldCulture;
        this._save.Delete(recursive: true);
    }

    /// <summary>Pages lead to the agreement, changing requests are refused; another season's acceptance opens all at once.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AnAdministratorIsHeldUntilTheAgreementIsAcceptedAsync()
    {
        await using var app = await this.StartAsync(AdminRoles.Administrator).ConfigureAwait(false);
        using var http = await SignedInAsync(app).ConfigureAwait(false);

        using (var page = await GetPageAsync(http, "/accounts?page=2").ConfigureAwait(false))
        {
            Assert.That(page.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
            Assert.That(page.Headers.Location!.ToString(), Is.EqualTo("/host-agreement?returnUrl=accounts%3Fpage%3D2"));
        }

        using (var change = await http.PostAsync("/api/change", null).ConfigureAwait(false))
        {
            Assert.That(change.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            var json = JsonDocument.Parse(await change.Content.ReadAsStringAsync().ConfigureAwait(false)).RootElement;
            Assert.That(json.GetProperty("status").GetString(), Is.EqualTo("HostAgreementRequired"));
        }

        foreach (var download in new[] { "/logs/server.log", "/logs/app.js", "/accounts" })
        {
            using var refused = await http.GetAsync(download).ConfigureAwait(false);
            Assert.That(refused.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden), download);
        }

        foreach (var open in new[] { "/host-agreement", "/login", "/Culture/Set", "/auth/signout", "/css/site.css", "/favicon.ico", "/_blazor/negotiate" })
        {
            using var answer = await GetPageAsync(http, open).ConfigureAwait(false);
            Assert.That(answer.StatusCode, Is.EqualTo(HttpStatusCode.OK), open);
        }

        // Another season's process writes the acceptance: this one sees it with the next request.
        HostAgreementLog.Append(this._save.FullName, HostAgreementAcceptance.OfCurrentText("vi", HostAgreementVia.Update, "admin"));
        using var released = await GetPageAsync(http, "/accounts").ConfigureAwait(false);
        Assert.That(released.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        using var changed = await http.PostAsync("/api/change", null).ConfigureAwait(false);
        Assert.That(changed.StatusCode, Is.EqualTo(HttpStatusCode.OK));
    }

    /// <summary>Other staff, the website's API key, health checks and the launcher's control requests go on as before.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task NobodyElseIsHeldAsync()
    {
        await using var app = await this.StartAsync(AdminRoles.Viewer).ConfigureAwait(false);
        using var staff = await SignedInAsync(app).ConfigureAwait(false);
        using (var page = await GetPageAsync(staff, "/accounts").ConfigureAwait(false))
        {
            Assert.That(page.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        }

        using var anonymous = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
        foreach (var path in new[] { "/health", "/api/control/status", "/api/players" })
        {
            Assert.That((await anonymous.GetAsync(path).ConfigureAwait(false)).StatusCode, Is.EqualTo(HttpStatusCode.OK), path);
        }

        foreach (var path in new[] { "/api/with-key", "/tool" })
        {
            using var keyed = new HttpRequestMessage(HttpMethod.Post, path);
            keyed.Headers.Add("X-Api-Key", ApiKeyText);
            Assert.That((await anonymous.SendAsync(keyed).ConfigureAwait(false)).StatusCode, Is.EqualTo(HttpStatusCode.OK), path);
        }
    }

    /// <summary>The public demo never asks.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TheDemoIsNotHeldAsync()
    {
        await using var app = await this.StartAsync(AdminRoles.Administrator, isDemo: true).ConfigureAwait(false);
        using var http = await SignedInAsync(app).ConfigureAwait(false);
        using var page = await GetPageAsync(http, "/accounts").ConfigureAwait(false);
        Assert.That(page.StatusCode, Is.EqualTo(HttpStatusCode.OK));
    }

    /// <summary>The page shows the whole text, needs the tick, records the acceptance and goes where the host wanted.</summary>
    /// <param name="language">The language.</param>
    [TestCase("en")]
    [TestCase("vi")]
    public void ThePageRecordsTheAcceptance(string language)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        using var ctx = this.CreateContext(AdminRoles.Administrator);
        var navigation = ctx.Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo("host-agreement?returnUrl=accounts");
        var page = this.RenderPage(ctx);
        var text = HostAgreement.Text(language);
        Assert.That(page.Find(".host-agreement__heading").TextContent, Is.EqualTo(text.Heading));
        Assert.That(page.FindAll("li").Select(li => li.TextContent), Is.EqualTo(text.Points));
        Assert.That(page.Find("label[for=agreement-check]").TextContent, Is.EqualTo(text.AcceptSentence));

        // Folded up once the page is live; the tick waits until the text was opened, also when it is folded up again.
        Assert.That(page.Find("details.host-agreement").HasAttribute("open"), Is.False);
        Assert.That(page.Find("#agreement-check").HasAttribute("disabled"), Is.True);
        Assert.That(page.FindAll("#agreement-hint"), Has.Count.EqualTo(1));
        page.Find("#agreement-check").Change(true);
        page.Find("#agreement-accept").Click();
        Assert.That(page.Find("#agreement-error").TextContent, Is.EqualTo(HostAgreementPage.OpenFirstText(language == "vi")));
        Assert.That(HostAgreementLog.Read(this._save.FullName), Is.Empty);
        page.Find("#agreement-check").Change(false);
        page.Find("details.host-agreement summary").Click();
        page.Find("details.host-agreement summary").Click();
        Assert.That(page.Find("#agreement-check").HasAttribute("disabled"), Is.False);
        Assert.That(page.FindAll("#agreement-hint"), Is.Empty);
        page.Find("#agreement-accept").Click();
        Assert.That(page.Find("#agreement-error").TextContent, Is.Not.Empty.And.Not.EqualTo(HostAgreementPage.OpenFirstText(language == "vi")));
        Assert.That(HostAgreementLog.Read(this._save.FullName), Is.Empty);

        page.Find("#agreement-check").Change(true);
        page.Find("#agreement-accept").Click();
        var acceptance = HostAgreementLog.Read(this._save.FullName).Single();
        Assert.That((acceptance.Via, acceptance.Language, acceptance.AccountName, acceptance.TextHash), Is.EqualTo((HostAgreementVia.Update, language, "owner", text.Hash)));
        Assert.That(acceptance.IsOpened, Is.True);
        Assert.That(navigation.ToBaseRelativePath(navigation.Uri), Is.EqualTo("accounts"));
    }

    /// <summary>
    /// When the acceptance can't be written, the panel opens all the same: it counts in memory and is written later, once.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AnUnwritableSaveFolderLocksNobodyOutAsync()
    {
        Directory.CreateDirectory(HostAgreementLog.PathIn(this._save.FullName));
        using var ctx = this.CreateContext(AdminRoles.Administrator);
        var navigation = ctx.Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo("host-agreement?returnUrl=accounts");
        var page = this.RenderPage(ctx);
        page.Find("details.host-agreement summary").Click();
        page.Find("#agreement-check").Change(true);
        page.Find("#agreement-accept").Click();
        Assert.That(navigation.ToBaseRelativePath(navigation.Uri), Is.EqualTo("accounts"));

        var service = ctx.Services.GetRequiredService<HostAgreementService>();
        var owner = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Role, AdminRoles.Administrator)], "cookie"));
        Assert.That(service.IsUnsaved, Is.True);
        Assert.That(await service.IsRequiredForAsync(owner).ConfigureAwait(false), Is.False);
        Assert.That(HostAgreementService.KeptInMemoryMessage(false), Does.Contain("could not be saved"));
        Assert.That(HostAgreementService.KeptInMemoryMessage(true), Does.Contain("Chưa lưu được"));
        using (var restarted = this.CreateContext(AdminRoles.Administrator))
        {
            Assert.That(await restarted.Services.GetRequiredService<HostAgreementService>().IsRequiredForAsync(owner).ConfigureAwait(false), Is.True, "never written: asked again after a restart");
        }

        Assert.That(service.TrySaveKept(), Is.False);
        Directory.Delete(HostAgreementLog.PathIn(this._save.FullName));
        Assert.That(service.TrySaveKept(), Is.True);
        Assert.That(service.IsUnsaved, Is.False);
        Assert.That(HostAgreementLog.Read(this._save.FullName).Single().AccountName, Is.EqualTo("owner"));
        Assert.That(await service.IsRequiredForAsync(owner).ConfigureAwait(false), Is.False);
    }

    /// <summary>A log that is held for a moment is waited for; one that stays unreadable is asked about in the end.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AnUnreadableLogIsWaitedForAsync()
    {
        HostAgreementLog.Append(this._save.FullName, HostAgreementAcceptance.OfCurrentText("en", HostAgreementVia.Update, "owner"));
        var owner = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Role, AdminRoles.Administrator)], "cookie"));
        var file = HostAgreementLog.PathIn(this._save.FullName);
        using var ctx = this.CreateContext(AdminRoles.Administrator);
        var service = ctx.Services.GetRequiredService<HostAgreementService>();
        Task<bool> waiting;
        using (new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            waiting = service.IsRequiredForAsync(owner).AsTask();
            await Task.Delay(300).ConfigureAwait(false);
            Assert.That(waiting.IsCompleted, Is.False);
        }

        Assert.That(await waiting.ConfigureAwait(false), Is.False);

        var other = Directory.CreateTempSubdirectory("hnmo-agreement-damaged-");
        var patience = HostAgreementService.ReadPatience;
        try
        {
            HostAgreementService.ReadPatience = TimeSpan.FromMilliseconds(200);
            FolderIdentity.CodeForSaveDirectory(other.FullName);
            await File.WriteAllTextAsync(HostAgreementLog.PathIn(other.FullName), "{\"id\":").ConfigureAwait(false);
            using var damaged = new ServiceCollection().AddLogging().AddSingleton(HostAgreementTestSettings.In(other.FullName)).AddSingleton<HostAgreementService>().BuildServiceProvider();
            Assert.That(await damaged.GetRequiredService<HostAgreementService>().IsRequiredForAsync(owner).ConfigureAwait(false), Is.True);
        }
        finally
        {
            HostAgreementService.ReadPatience = patience;
            other.Delete(recursive: true);
        }
    }

    /// <summary>The refusal of a request comes in the language the host chose, else in the browser's.</summary>
    /// <param name="cookie">The chosen language.</param>
    /// <param name="browser">The browser's.</param>
    /// <param name="expected">A part of the message.</param>
    /// <returns>The task.</returns>
    [TestCase("vi", "en", "Hãy mở trang quản trị")]
    [TestCase(null, "vi-VN", "Hãy mở trang quản trị")]
    [TestCase("en", "vi", "Open the admin panel")]
    [TestCase(null, null, "Open the admin panel")]
    public async Task TheRefusalSpeaksTheHostsLanguageAsync(string? cookie, string? browser, string expected)
    {
        await using var app = await this.StartAsync(AdminRoles.Administrator).ConfigureAwait(false);
        using var http = await SignedInAsync(app).ConfigureAwait(false);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/change");
        if (cookie is not null)
        {
            request.Headers.Add("Cookie", ".AspNetCore.Culture=" + Uri.EscapeDataString($"c={cookie}|uic={cookie}"));
        }

        if (browser is not null)
        {
            request.Headers.AcceptLanguage.ParseAdd(browser);
        }

        using var answer = await http.SendAsync(request).ConfigureAwait(false);
        Assert.That(answer.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        Assert.That(JsonDocument.Parse(await answer.Content.ReadAsStringAsync().ConfigureAwait(false)).RootElement.GetProperty("message").GetString(), Does.StartWith(expected));
    }

    /// <summary>An address outside the panel is no place to go back to.</summary>
    [Test]
    public void ThePageLeadsNowhereElse()
    {
        using var ctx = this.CreateContext(AdminRoles.Administrator);
        var navigation = ctx.Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo("host-agreement?returnUrl=https%3A%2F%2Fother.example%2F");
        var page = this.RenderPage(ctx);
        page.Find("details.host-agreement summary").Click();
        page.Find("#agreement-check").Change(true);
        page.Find("#agreement-accept").Click();
        Assert.That(navigation.Uri, Is.EqualTo(navigation.BaseUri));
    }

    /// <summary>A page reached over an open connection, without a request, is held too; staff and accepted hosts pass.</summary>
    /// <param name="role">The role.</param>
    /// <param name="accepted">Whether the agreement was accepted.</param>
    /// <param name="passes">Whether the page shows.</param>
    [TestCase("Administrator", false, false)]
    [TestCase("Administrator", true, true)]
    [TestCase("Viewer", false, true)]
    public void TheGateHoldsPagesWithoutARequest(string role, bool accepted, bool passes)
    {
        if (accepted)
        {
            HostAgreementLog.Append(this._save.FullName, HostAgreementAcceptance.OfCurrentText("en", HostAgreementVia.Offline, "owner"));
        }

        using var ctx = this.CreateContext(role);
        var navigation = ctx.Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo("accounts");
        var gate = ctx.Render<CascadingAuthenticationState>(p => p.AddChildContent<HostAgreementGate>(g => g
            .Add(x => x.PageType, typeof(AdminGuide))
            .AddChildContent("<p id=\"inside\">inside</p>")));
        Assert.That(gate.FindAll("#inside"), Has.Count.EqualTo(passes ? 1 : 0));
        Assert.That(navigation.ToBaseRelativePath(navigation.Uri), Is.EqualTo(passes ? "accounts" : "host-agreement?returnUrl=accounts"));
    }

    private static async Task<HttpResponseMessage> GetPageAsync(HttpClient http, string path)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Accept.ParseAdd("text/html");
        return await http.SendAsync(request).ConfigureAwait(false);
    }

    private static async Task<HttpClient> SignedInAsync(WebApplication app)
    {
        var http = new HttpClient(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false }) { BaseAddress = new Uri(app.Urls.Single()) };
        (await http.GetAsync("/auth/test-sign-in").ConfigureAwait(false)).EnsureSuccessStatusCode();
        return http;
    }

    private async Task<WebApplication> StartAsync(string role, bool isDemo = false)
    {
        var user = new AdminUser { Id = Guid.NewGuid(), LoginName = "owner", NormalizedLoginName = "OWNER", Roles = role, SecurityStamp = Guid.NewGuid().ToString() };
        var users = new InMemoryAdminUserRepository();
        await users.AddAsync(user).ConfigureAwait(false);
        var keys = new InMemoryApiKeyRepository();
        await keys.AddAsync(new ApiKey { Id = Guid.NewGuid(), Name = "website", KeyHash = ApiKeyGenerator.Hash(ApiKeyText), Roles = AdminRoles.Administrator }).ConfigureAwait(false);

        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["AdminPanel:Auth:DataProtectionKeyPath"] = Path.Combine(this._save.FullName, "test-keys"),
        });
        builder.Services.AddSingleton<IAdminUserRepository>(users);
        builder.Services.AddSingleton<IApiKeyRepository>(keys);
        builder.Services.AddSingleton(HostAgreementTestSettings.In(this._save.FullName));
        builder.Services.AddSingleton(new AdminAuditSettings { IsDemo = isDemo });
        builder.Services.AddAdminPanelAuth(builder.Configuration);

        var app = builder.Build();
        app.UseRouting();
        app.Use(async (http, next) =>
        {
            // As the tools' endpoint does: the key's user is known before the sign-in cookie is looked at.
            if (http.Request.Path == "/tool")
            {
                http.User = (await http.AuthenticateAsync(ApiKeyAuthenticationDefaults.AuthenticationScheme).ConfigureAwait(false)).Principal ?? http.User;
            }

            await next(http).ConfigureAwait(false);
        });
        app.UseAdminPanelAuth();
        app.MapTestSignIn("/auth/test-sign-in", user);
        app.MapPost("/api/with-key", () => "ok").RequireAuthorization(new Microsoft.AspNetCore.Authorization.AuthorizeAttribute(AdminPolicies.AuthenticatedOperator) { AuthenticationSchemes = ApiKeyAuthenticationDefaults.ApiSchemes });
        app.MapPost("/api/change", () => "ok");
        app.MapPost("/tool", (HttpContext http) => http.User.IsInRole(AdminRoles.Administrator) ? Results.Ok() : Results.Unauthorized());
        app.MapFallback("{**path}", () => "ok");
        await app.StartAsync().ConfigureAwait(false);
        return app;
    }

    private BunitContext CreateContext(string role)
    {
        var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddLogging();
        ctx.Services.AddSingleton(HostAgreementTestSettings.In(this._save.FullName));
        ctx.Services.AddSingleton<HostAgreementService>();
        var authorization = ctx.AddAuthorization();
        authorization.SetAuthorized("owner");
        authorization.SetRoles(role);
        return ctx;
    }

    private IRenderedComponent<HostAgreementPage> RenderPage(BunitContext ctx)
        => ctx.Render<CascadingAuthenticationState>(p => p.AddChildContent<HostAgreementPage>()).FindComponent<HostAgreementPage>();
}
