// <copyright file="DownloadAuthorizationTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.AdminAuth;

using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;
using HNMO.Persistence.InMemory;
using HNMO.Web.AdminPanel;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.Shared.Services;
using HNMO.Web.Tests.Mcp;

/// <summary>
/// Tests that the downloads of the admin panel require a logged in user, even when the hosting
/// application doesn't require an authorization for all of its controllers.
/// </summary>
/// <remarks>
/// The admin panel of the distributed deployment maps the controllers without requiring an
/// authorization, because dapr calls some of them, see <c>ConfigureDaprService</c> in
/// <c>HNMO.Dapr.Common</c>. The host of these tests maps them the same way.
/// </remarks>
[TestFixture]
public sealed class DownloadAuthorizationTests : System.IDisposable
{
    private const string TestLoginPath = "/test-login";

    private const string PasswordHash = "secret-password-hash";

    private const string SecurityCode = "secret-security-code";

    private const string VaultPassword = "secret-vault-password";

    private const string PlugInSecret = "secret-sepay-key";

    private static readonly string[] RolesWithoutAccountAccess = [AdminRoles.Viewer, AdminRoles.Operator, AdminRoles.CashShop];

    private WebApplication? _app;
    private HttpClient? _http;
    private string[] _downloadUris = [];
    private Account? _account;
    private string _accountUri = string.Empty;
    private string _configurationUri = string.Empty;
    private AdminUser? _adminUser;
    private InMemoryAdminAuditRepository? _auditRepository;

    /// <summary>Stops the host of the test.</summary>
    [TearDown]
    public async Task TearDownAsync()
    {
        this.Dispose();
        this._downloadUris = [];
        this._accountUri = string.Empty;
        this._configurationUri = string.Empty;
        this._auditRepository = null;
        if (this._app is { } app)
        {
            this._app = null;
            await app.StopAsync().ConfigureAwait(false);
            await app.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Disposes the HTTP client owned by this fixture.</summary>
    public void Dispose()
    {
        this._http?.Dispose();
        this._http = null;
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// Once an admin user exists, a download without a login is redirected to the login page.
    /// </summary>
    [Test]
    public async Task DownloadsRequireLoginAsync()
    {
        var http = await this.StartHostAsync(AdminRoles.Administrator).ConfigureAwait(false);

        var responses = await GetAllAsync(http, this._downloadUris).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            foreach (var (uri, status, location, content) in responses)
            {
                Assert.That(status, Is.EqualTo(HttpStatusCode.Redirect), $"{uri} answered without a login: {content}");
                Assert.That(location, Is.EqualTo(AdminAuthenticationDefaults.LoginPath), uri);
                Assert.That(content, Does.Not.Contain(PasswordHash), uri);
            }
        });
    }

    /// <summary>
    /// An administrator gets all downloads; an operator gets only the non-restricted downloads (not configuration
    /// or account JSON). Before the first admin user is created, anonymous downloads are blocked until setup completes.
    /// </summary>
    /// <param name="role">The role of the admin user which logs in, or <c>null</c> for setup mode without an admin user.</param>
    [TestCase(nameof(AdminRole.Administrator), TestName = "DownloadsWorkForAnAdministrator")]
    [TestCase(nameof(AdminRole.Operator), TestName = "DownloadsWorkForAnOperator")]
    [TestCase(null, TestName = "DownloadsWorkWithoutLoginInSetupMode")]
    public async Task DownloadsWorkAsync(string? role)
    {
        var http = await this.StartHostAsync(role).ConfigureAwait(false);
        if (role is not null)
        {
            await LogInAsync(http).ConfigureAwait(false);
        }

        var responses = await GetAllAsync(http, role == nameof(AdminRole.Operator) ? this._downloadUris.Except([this._configurationUri, this._accountUri]) : this._downloadUris).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            foreach (var (uri, status, _, content) in responses)
            {
                if (role is null)
                {
                    Assert.That(status, Is.EqualTo(HttpStatusCode.Found), uri);
                    Assert.That(content, Does.Not.Contain(PlugInSecret), uri);
                }
                else
                {
                    Assert.That(status, Is.EqualTo(HttpStatusCode.OK), uri);
                    if (uri == this._configurationUri)
                    {
                        // Proves that the download has the plug-in settings, which the roles below administrator mustn't get.
                        Assert.That(content, Does.Contain(PlugInSecret), uri);
                    }
                }
            }
        });
    }

    /// <summary>
    /// The game configuration contains the settings of all plug-ins, e.g. the keys of the bank webhooks. Only an
    /// administrator gets it, a viewer, an operator or a cash shop user doesn't see any of them.
    /// </summary>
    /// <param name="role">The role of the admin user which logs in.</param>
    [TestCase(nameof(AdminRole.Viewer))]
    [TestCase(nameof(AdminRole.Operator))]
    [TestCase("CashShop")]
    public async Task ConfigurationDownloadRequiresAdministratorAsync(string role)
    {
        var http = await this.StartHostAsync(role).ConfigureAwait(false);
        await LogInAsync(http).ConfigureAwait(false);

        var configuration = (await GetAllAsync(http, [this._configurationUri]).ConfigureAwait(false)).Single();

        Assert.Multiple(() =>
        {
            Assert.That(configuration.Status, Is.EqualTo(HttpStatusCode.Redirect), $"{configuration.Uri} answered for a {role}: {configuration.Content}");
            Assert.That(configuration.Location, Is.EqualTo(AdminAuthenticationDefaults.AccessDeniedPath), configuration.Uri);
            Assert.That(configuration.Content, Does.Not.Contain(PlugInSecret), configuration.Uri);
        });
    }

    /// <summary>
    /// The account download leaves the credentials of the account out, doesn't remove them from the account itself,
    /// and writes a hash-chained audit entry.
    /// </summary>
    [Test]
    public async Task AccountDownloadLeavesCredentialsOutAsync()
    {
        var http = await this.StartHostAsync(nameof(AdminRole.Administrator)).ConfigureAwait(false);
        await LogInAsync(http).ConfigureAwait(false);

        var account = (await GetAllAsync(http, [this._accountUri]).ConfigureAwait(false)).Single();
        var (entries, _) = await this._auditRepository!.ReadAsync(0, 10, default).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(account.Status, Is.EqualTo(HttpStatusCode.OK), account.Uri);
            Assert.That(account.Content, Does.Contain("tester"));
            Assert.That(account.Content, Does.Not.Contain(PasswordHash));
            Assert.That(account.Content, Does.Not.Contain(SecurityCode));
            Assert.That(account.Content, Does.Not.Contain(VaultPassword));
            Assert.That(this._account?.PasswordHash, Is.EqualTo(PasswordHash));
            Assert.That(this._account?.SecurityCode, Is.EqualTo(SecurityCode));
            Assert.That(this._account?.VaultPassword, Is.EqualTo(VaultPassword));
            Assert.That(entries, Has.Count.EqualTo(1));
            Assert.That(entries[0].Operation, Is.EqualTo("account_json_export"));
            Assert.That(entries[0].PrincipalName, Is.EqualTo("admin"));
            Assert.That(entries[0].Outcome, Is.EqualTo("Succeeded"));
            Assert.That(entries[0].ArgumentsJson, Does.Contain("\"entityType\":\"Account\""));
            Assert.That(entries[0].ArgumentsJson, Does.Contain(this._account!.GetId().ToString("D")));
            Assert.That(entries[0].ArgumentsJson, Does.Contain("\"realm\":"));
        });
    }

    /// <summary>
    /// A viewer, operator, or cash shop user gets the non-restricted downloads, except the account JSON download,
    /// which requires an administrator.
    /// </summary>
    /// <param name="role">The role of the admin user which logs in.</param>
    [TestCaseSource(nameof(RolesWithoutAccountAccess))]
    public async Task AccountDownloadRequiresAdministratorAsync(string role)
    {
        var http = await this.StartHostAsync(role).ConfigureAwait(false);
        await LogInAsync(http).ConfigureAwait(false);

        var account = (await GetAllAsync(http, [this._accountUri]).ConfigureAwait(false)).Single();
        var others = await GetAllAsync(http, this._downloadUris.Except([this._accountUri, this._configurationUri])).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(account.Status, Is.EqualTo(HttpStatusCode.Redirect), $"{account.Uri} answered for a {role}: {account.Content}");
            Assert.That(account.Location, Is.EqualTo(AdminAuthenticationDefaults.AccessDeniedPath), account.Uri);
            Assert.That(account.Content, Does.Not.Contain(PasswordHash), account.Uri);
            foreach (var (uri, status, _, _) in others)
            {
                Assert.That(status, Is.EqualTo(HttpStatusCode.OK), uri);
            }
        });
    }

    /// <summary>
    /// An id which is not a guid, or the empty guid, finds nothing. It must not return the first owner of the data source.
    /// </summary>
    /// <param name="id">The id in the address.</param>
    [TestCase("not-a-guid")]
    [TestCase("00000000-0000-0000-0000-000000000000")]
    public async Task DownloadWithInvalidIdIsNotFoundAsync(string id)
    {
        var http = await this.StartHostAsync(nameof(AdminRole.Administrator)).ConfigureAwait(false);
        await LogInAsync(http).ConfigureAwait(false);

        var responses = await GetAllAsync(
            http,
            [$"/download/{nameof(Account)}/{nameof(Account)}_{id}.json", $"/download/{nameof(GameConfiguration)}/{nameof(GameConfiguration)}_{id}.json"]).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            foreach (var (uri, status, _, content) in responses)
            {
                Assert.That(status, Is.EqualTo(HttpStatusCode.NotFound), $"{uri}: {content}");
            }
        });
    }

    /// <summary>
    /// A well-formed id which doesn't exist is "not found" and not a server error, and it doesn't break the
    /// next download of the real object.
    /// </summary>
    [Test]
    public async Task DownloadOfUnknownObjectIsNotFoundAndKeepsWorkingAsync()
    {
        var http = await this.StartHostAsync(nameof(AdminRole.Administrator)).ConfigureAwait(false);
        await LogInAsync(http).ConfigureAwait(false);
        var unknownId = Guid.NewGuid();

        var unknown = await GetAllAsync(
            http,
            [$"/download/{nameof(Account)}/{nameof(Account)}_{unknownId}.json", $"/download/{nameof(GameConfiguration)}/{nameof(GameConfiguration)}_{unknownId}.json"]).ConfigureAwait(false);
        var real = await GetAllAsync(http, [this._configurationUri, this._accountUri]).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            foreach (var (uri, status, _, content) in unknown)
            {
                Assert.That(status, Is.EqualTo(HttpStatusCode.NotFound), $"{uri}: {content}");
            }

            foreach (var (uri, status, _, content) in real)
            {
                Assert.That(status, Is.EqualTo(HttpStatusCode.OK), $"{uri}: {content}");
            }
        });
    }

    /// <summary>
    /// The unknown id gives "not found" to every role which may call the download, and the roles which may not
    /// call it still get refused for the real object afterwards.
    /// </summary>
    /// <param name="role">The role of the admin user.</param>
    [TestCase(nameof(AdminRole.Viewer))]
    [TestCase(nameof(AdminRole.Operator))]
    public async Task UnknownObjectDoesNotOpenTheDownloadForLowerRolesAsync(string role)
    {
        var http = await this.StartHostAsync(role).ConfigureAwait(false);
        await LogInAsync(http).ConfigureAwait(false);

        await GetAllAsync(http, [$"/download/{nameof(GameConfiguration)}/{nameof(GameConfiguration)}_{Guid.NewGuid()}.json"]).ConfigureAwait(false);
        var configuration = (await GetAllAsync(http, [this._configurationUri]).ConfigureAwait(false)).Single();

        Assert.That(configuration.Status, Is.EqualTo(HttpStatusCode.Redirect), configuration.Content);
        Assert.That(configuration.Content, Does.Not.Contain(PlugInSecret));
    }

    /// <summary>
    /// An administrator who was demoted to an operator loses the account download with the next request, without a new login.
    /// </summary>
    [Test]
    public async Task DemotedAdministratorLosesAccountDownloadAccessOnTheNextRequestAsync()
    {
        var http = await this.StartHostAsync(nameof(AdminRole.Administrator)).ConfigureAwait(false);
        await LogInAsync(http).ConfigureAwait(false);
        var before = (await GetAllAsync(http, [this._accountUri]).ConfigureAwait(false)).Single();

        this._adminUser!.Roles = nameof(AdminRole.Operator);
        var after = (await GetAllAsync(http, [this._accountUri]).ConfigureAwait(false)).Single();
        var stillOperator = (await GetAllAsync(http, [this._downloadUris[2]]).ConfigureAwait(false)).Single();

        Assert.Multiple(() =>
        {
            Assert.That(before.Status, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(after.Status, Is.EqualTo(HttpStatusCode.Redirect), after.Content);
            Assert.That(after.Location, Is.EqualTo(AdminAuthenticationDefaults.AccessDeniedPath));
            Assert.That(after.Content, Does.Not.Contain(PasswordHash));
            Assert.That(stillOperator.Status, Is.EqualTo(HttpStatusCode.OK), "An operator is still logged in.");
        });
    }

    /// <summary>
    /// A user who was disabled, or whose security stamp changed, is signed out with the next request.
    /// </summary>
    [Test]
    public async Task DisabledUserIsRejectedOnTheNextRequestAsync()
    {
        var http = await this.StartHostAsync(nameof(AdminRole.Administrator)).ConfigureAwait(false);
        await LogInAsync(http).ConfigureAwait(false);
        var before = (await GetAllAsync(http, [this._accountUri]).ConfigureAwait(false)).Single();

        this._adminUser!.IsDisabled = true;
        var after = (await GetAllAsync(http, [this._accountUri]).ConfigureAwait(false)).Single();

        Assert.Multiple(() =>
        {
            Assert.That(before.Status, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(after.Status, Is.EqualTo(HttpStatusCode.Redirect), after.Content);
            Assert.That(after.Location, Is.EqualTo(AdminAuthenticationDefaults.LoginPath));
            Assert.That(after.Content, Does.Not.Contain(PasswordHash));
        });
    }

    /// <summary>
    /// A user whose account didn't change keeps its access over many requests.
    /// </summary>
    [Test]
    public async Task UnchangedUserKeepsAccessAsync()
    {
        var http = await this.StartHostAsync(nameof(AdminRole.Administrator)).ConfigureAwait(false);
        await LogInAsync(http).ConfigureAwait(false);

        for (var i = 0; i < 3; i++)
        {
            var responses = await GetAllAsync(http, this._downloadUris).ConfigureAwait(false);
            Assert.That(responses.Select(r => r.Status), Is.All.EqualTo(HttpStatusCode.OK));
        }
    }

    /// <summary>
    /// A controller which fails to load discards the shared data source, so that the failure isn't kept for everybody.
    /// </summary>
    [Test]
    public async Task FailedLoadDiscardsTheDataSourceAsync()
    {
        var dataSource = new Mock<IDataSource<Account>>();
        dataSource.Setup(source => source.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .Returns((Guid _, CancellationToken _) => throw new InvalidOperationException("cannot be tracked"));
        var controller = new JsonDownloadController<Account, Account>(dataSource.Object);

        Assert.ThrowsAsync<InvalidOperationException>(async () => await controller.GetConfigurationByIdAsync(Guid.NewGuid(), CancellationToken.None).ConfigureAwait(false));

        dataSource.Verify(source => source.ForceDiscardChangesAsync(), Times.Once);
        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    /// Every controller action of the admin panel declares whether it requires an authorization,
    /// because a host may map the controllers without requiring it.
    /// </summary>
    [Test]
    public async Task EveryControllerActionDeclaresItsAuthorizationAsync()
    {
        // The endpoints are known as soon as the controllers are mapped, so the host doesn't need to run.
        await using var app = CreateBuilder(new InMemoryAdminUserRepository()).Build();
        app.MapControllers();

        var actions = ((IEndpointRouteBuilder)app).DataSources
            .SelectMany(source => source.Endpoints)
            .Where(endpoint => endpoint.Metadata.GetMetadata<ControllerActionDescriptor>() is not null)
            .ToList();
        var undeclared = actions
            .Where(endpoint => !endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>().Any()
                               && endpoint.Metadata.GetMetadata<IAllowAnonymous>() is null)
            .Select(endpoint => endpoint.DisplayName)
            .ToList();

        Assert.That(actions, Is.Not.Empty);
        Assert.That(undeclared, Is.Empty, "These actions need an [Authorize] or [AllowAnonymous].");
    }

    private static async Task<List<(string Uri, HttpStatusCode Status, string? Location, string Content)>> GetAllAsync(HttpClient http, IEnumerable<string> uris)
    {
        var result = new List<(string, HttpStatusCode, string?, string)>();
        foreach (var uri in uris)
        {
            using var response = await http.GetAsync(uri).ConfigureAwait(false);
            var content = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
            result.Add((uri, response.StatusCode, response.Headers.Location?.AbsolutePath, content));
        }

        return result;
    }

    private static IDataSource<T> CreateDataSource<T>(T owner)
        where T : class
    {
        var dataSource = new Mock<IDataSource<T>>();
        dataSource.Setup(source => source.GetOwnerAsync(owner.GetId(), It.IsAny<CancellationToken>())).ReturnsAsync(owner);

        // Like the real data source, an empty id returns the first owner.
        dataSource.Setup(source => source.GetOwnerAsync(Guid.Empty, It.IsAny<CancellationToken>())).ReturnsAsync(owner);

        // Like the real data source, an id which doesn't exist throws.
        dataSource.Setup(source => source.GetOwnerAsync(It.Is<Guid>(id => id != Guid.Empty && id != owner.GetId()), It.IsAny<CancellationToken>()))
            .Returns((Guid id, CancellationToken _) => throw new OwnerNotFoundException(typeof(T), id));
        return dataSource.Object;
    }

    private static async Task LogInAsync(HttpClient http)
    {
        using var login = await http.GetAsync(TestLoginPath).ConfigureAwait(false);
        login.EnsureSuccessStatusCode();
    }

    private static WebApplicationBuilder CreateBuilder(IAdminUserRepository users)
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["AdminPanel:Auth:DataProtectionKeyPath"] = Path.Combine(Path.GetTempPath(), "hnmo-download-test-keys"),
        });
        builder.Services.AddSingleton<IAdminUserRepository>(users);
        builder.Services.AddSingleton<IApiKeyRepository>(new InMemoryApiKeyRepository());
        builder.Services.AddSingleton<IAdminAuditRepository, InMemoryAdminAuditRepository>();
        builder.Services.AddSingleton<HNMO.Web.AdminPanel.Operations.AdminWriteSettings>();
        builder.Services.AddSingleton<HNMO.Web.AdminPanel.Operations.AdminAuditSettings>();
        builder.Services.AddScoped<HNMO.Web.AdminPanel.Operations.AdminOperationExecutor>();
        builder.Services.AddSingleton(HostAgreementTestSettings.Accepted());
        builder.Services.AddAdminPanelAuth(builder.Configuration);

        // The same controllers as AddAdminPanel adds. A hosting application finds their assemblies through its references.
        builder.Services.AddAdminPanelControllers()
            .AddApplicationPart(typeof(AccountController).Assembly)
            .AddApplicationPart(typeof(JsonDownloadController<,>).Assembly);

        return builder;
    }

    private async Task<HttpClient> StartHostAsync(string? adminUserRole)
    {
        var adminUser = new AdminUser { Id = Guid.NewGuid(), LoginName = "admin", NormalizedLoginName = "ADMIN", Roles = adminUserRole ?? string.Empty, SecurityStamp = Guid.NewGuid().ToString() };
        this._adminUser = adminUser;
        var users = new InMemoryAdminUserRepository();
        if (adminUserRole is not null)
        {
            await users.AddAsync(adminUser).ConfigureAwait(false);
        }

        var builder = CreateBuilder(users);
        var persistence = new InMemoryPersistenceContextProvider();
        using var context = persistence.CreateNewContext();
        var configuration = context.CreateNew<GameConfiguration>();
        var client = context.CreateNew<GameClientDefinition>();
        client.Serial = [1, 2, 3];
        var account = context.CreateNew<Account>();
        account.LoginName = "tester";
        account.PasswordHash = PasswordHash;
        account.SecurityCode = SecurityCode;
        account.VaultPassword = VaultPassword;
        await context.SaveChangesAsync().ConfigureAwait(false);
        builder.Services.AddSingleton<IPersistenceContextProvider>(persistence);
        builder.Services.AddSingleton(CreateDataSource(configuration));
        builder.Services.AddSingleton(CreateDataSource(account));
        this._account = account;

        var plugIn = context.CreateNew<HNMO.PlugIns.PlugInConfiguration>();
        plugIn.CustomConfiguration = $"{{\"SepayApiKey\":\"{PlugInSecret}\"}}";
        configuration.PlugInConfigurations.Add(plugIn);
        await context.SaveChangesAsync().ConfigureAwait(false);

        this._accountUri = $"/download/{nameof(Account)}/{nameof(Account)}_{account.GetId()}.json";
        this._configurationUri = $"/download/{nameof(GameConfiguration)}/{nameof(GameConfiguration)}_{configuration.GetId()}.json";
        this._downloadUris =
        [
            this._configurationUri,
            this._accountUri,
            $"/download/{client.GetType()}/{client.GetId()}/{nameof(GameClientDefinition.Serial)}",
        ];

        var app = builder.Build();
        this._app = app;
        this._auditRepository = (InMemoryAdminAuditRepository)app.Services.GetRequiredService<IAdminAuditRepository>();

        // The tests change a user and expect the next request to see it.
        app.Services.GetRequiredService<AdminPrincipalValidator>().CacheDuration = TimeSpan.Zero;

        // Like ConfigureDaprService and the Program.cs of the admin panel of the distributed deployment.
        app.MapControllers();
        app.UseRouting();
        app.UseAdminPanelAuth();
        app.MapTestSignIn(TestLoginPath, adminUser);
        await app.StartAsync().ConfigureAwait(false);

        this._http = new HttpClient(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false }) { BaseAddress = new Uri(app.Urls.Single()) };
        return this._http;
    }
}
