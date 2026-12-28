// <copyright file="ConnectionPointTestDoublesAndPageMatrixTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Globalization;
using System.Security.Claims;
using System.Threading;
using Bunit;
using HNMO.DataModel.Configuration;
using HNMO.Persistence.AdminAuth;
using HNMO.Web.AdminPanel;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Components.Layout;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Models;
using HNMO.Web.Shared.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>Verifies external connection-point interfaces/test doubles and Viewer/Operator/Administrator + EN/VI page access matrix.</summary>
[TestFixture]
internal sealed class ConnectionPointTestDoublesAndPageMatrixTests
{
    private static IEnumerable<Type> AllAdminPageTypes()
        => typeof(HNMO.Web.AdminPanel.Pages.Home).Assembly.GetTypes()
            .Where(t => t.Namespace == "HNMO.Web.AdminPanel.Pages"
                && t.IsSubclassOf(typeof(ComponentBase)))
            .OrderBy(t => t.Name, StringComparer.Ordinal);

    /// <summary>Every external connection point interface/service can be backed by an in-memory test double.</summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    public async Task ExternalConnectionPointTestDoublesWorkEndToEnd()
    {
        IModalService modal = new FakeModalService();
        IToastService toast = new ToastService();
        IGuildService guild = new FakeGuildService();
        IGuildMemberEnricher enricher = new CharacterGuildMemberEnricher(() => new HashSet<Guid>());
        IAdminAuditRepository audit = new FakeAuditRepo();
        IAdminOperationContext opContext = new FakeOpContext(new AdminActor("u-1", "admin", "panel", [nameof(AdminRole.Administrator)]));
        IDataService<GuildListItem> dataSvc = new FakeDataService<GuildListItem>([new GuildListItem(Guid.NewGuid(), "Alpha", "Master", 10, 500)]);
        INavigationHistory navHistory = new NavigationHistory();
        IAdminUserStore userStore = new AdminUserStore();
        IApiKeyRegistry keyRegistry = new ApiKeyRegistry();
        IDiscordConfigurationService discordCfg = new FakeDiscordConfigService();
        ILookupController lookupCtrl = new EnumerableLookupController(new[] { "Alpha", "Beta" });
        ILoggedInAccountService loggedInSvc = new LoggedInAccountService([new LoggedInAccount("p1", "Char1", "gs1", 1, 5)]);
        IConfigurationSearchIndexCache searchCache = new FakeSearchIndexCache();
        IBootstrapAdminUserProvider bootstrapAdmin = new FakeBootstrapAdminUserProvider();

        navHistory.Push("/accounts", "Accounts");
        Assert.That(navHistory.Entries, Has.Count.EqualTo(1));
        Assert.That(await userStore.AnyExistsAsync().ConfigureAwait(false), Is.False);
        Assert.That(await keyRegistry.FindAsync("missing").ConfigureAwait(false), Is.Null);
        Assert.That((await discordCfg.ReadAsync().ConfigureAwait(false)).Enabled, Is.False);
        Assert.That(await lookupCtrl.GetSuggestionsAsync<string>("a", null).ConfigureAwait(false), Has.Count.EqualTo(2));
        Assert.That((await loggedInSvc.DisconnectAsync("p1").ConfigureAwait(false)).Outcome, Is.EqualTo(DisconnectAccountOutcome.Disconnected));
        await searchCache.EnsureLoadedAsync(new GameConfiguration()).ConfigureAwait(false);
        Assert.That(searchCache.IsLoaded, Is.True);
        Assert.That(bootstrapAdmin.User, Is.Not.Null);
        Assert.That(bootstrapAdmin.TryAdvanceTotpStep(10), Is.True);
        Assert.That(bootstrapAdmin.TryAdvanceTotpStep(10), Is.False);

        toast.ShowSuccess("Ready");
        Assert.That(toast.Toasts, Has.Count.EqualTo(1));
        Assert.That(await guild.GetGuildsAsync().ConfigureAwait(false), Has.Count.EqualTo(1));
        Assert.That(await enricher.EnrichAsync([new GuildMemberViewItem(Guid.NewGuid(), "Hero", "Master", false)]).ConfigureAwait(false), Has.Count.EqualTo(1));
        Assert.That(await dataSvc.GetAsync(0, 10).ConfigureAwait(false), Has.Count.EqualTo(1));
        Assert.That(modal.States, Is.Empty);

        var executor = new AdminOperationExecutor(opContext, audit, new AdminWriteSettings { ReadOnly = false }, new AdminAuditSettings(), NullLogger<AdminOperationExecutor>.Instance);
        var cfg = new HNMO.Persistence.BasicModel.GameConfiguration { ExperienceRate = 2.0f, MasterExperienceRate = 3.0f };
        var cfgRead = new ConfigurationReadOperations(executor, cfg);
        Assert.That(await cfgRead.GetRatesAsync().ConfigureAwait(false), Is.Not.Null);
    }

    /// <summary>Every AdminPanel page enforces Viewer, Operator, CashShop, or Administrator policies and supports EN/VI cultures.</summary>
    /// <param name="pageType">The Razor page component type.</param>
    [TestCaseSource(nameof(AllAdminPageTypes))]
    public void PageEnforcesRoleVisibilityAcrossEnAndViCultures(Type pageType)
    {
        var allowAnon = pageType.GetCustomAttributes(typeof(AllowAnonymousAttribute), inherit: true).Any();
        var authAttrs = pageType.GetCustomAttributes(typeof(AuthorizeAttribute), inherit: true).Cast<AuthorizeAttribute>().ToList();
        Assert.That(allowAnon || authAttrs.Count > 0, Is.True, $"{pageType.Name} must declare [Authorize] or [AllowAnonymous].");

        var viewer = CreatePrincipal(nameof(AdminRole.Viewer));
        var op = CreatePrincipal(nameof(AdminRole.Operator));
        var admin = CreatePrincipal(nameof(AdminRole.Administrator));

        foreach (var cultureName in HNMO.Web.Shared.Components.CultureSelector.SupportedCultures)
        {
            var prev = CultureInfo.CurrentUICulture;
            try
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(cultureName);
                var instance = Activator.CreateInstance(pageType);
                Assert.That(instance, Is.Not.Null);
            }
            finally
            {
                CultureInfo.CurrentUICulture = prev;
            }
        }

        if (allowAnon)
        {
            return;
        }

        var policy = authAttrs[0].Policy;
        if (policy == AdminPolicies.Administrator)
        {
            Assert.That(HasEffectiveRole(viewer, nameof(AdminRole.Administrator)), Is.False);
            Assert.That(HasEffectiveRole(op, nameof(AdminRole.Administrator)), Is.False);
            Assert.That(HasEffectiveRole(admin, nameof(AdminRole.Administrator)), Is.True);
        }
        else if (policy == AdminPolicies.Operator)
        {
            Assert.That(HasEffectiveRole(viewer, nameof(AdminRole.Operator)), Is.False);
            Assert.That(HasEffectiveRole(op, nameof(AdminRole.Operator)), Is.True);
            Assert.That(HasEffectiveRole(admin, nameof(AdminRole.Operator)), Is.True);
        }
        else if (policy == AdminPolicies.CashShop)
        {
            Assert.That(HasEffectiveRole(viewer, AdminRoles.CashShop), Is.False);
            Assert.That(HasEffectiveRole(admin, AdminRoles.CashShop), Is.True);
        }
        else
        {
            Assert.That(HasEffectiveRole(viewer, nameof(AdminRole.Viewer)), Is.True);
            Assert.That(HasEffectiveRole(op, nameof(AdminRole.Viewer)), Is.True);
            Assert.That(HasEffectiveRole(admin, nameof(AdminRole.Viewer)), Is.True);
        }
    }

    /// <summary>Renders NavMenu and key AdminPanel pages via bUnit for Viewer, Operator, and Administrator in EN and VI.</summary>
    [Test]
    public void BunitRendersNavMenuAndPagesForRolesInEnAndVi()
    {
        foreach (var cultureName in HNMO.Web.Shared.Components.CultureSelector.SupportedCultures)
        {
            var prev = CultureInfo.CurrentUICulture;
            try
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(cultureName);

                using var viewerCtx = CreateBunitContext(nameof(AdminRole.Viewer));
                var viewerNav = viewerCtx.Render<NavMenu>();
                Assert.That(viewerNav.Markup, Does.Contain("/profile"));
                Assert.That(viewerNav.Markup, Does.Contain("/server-control"));
                Assert.That(viewerNav.Markup, Does.Not.Contain("/logged-in"));

                using var opCtx = CreateBunitContext(nameof(AdminRole.Operator));
                var opNav = opCtx.Render<NavMenu>();
                Assert.That(opNav.Markup, Does.Contain("/profile"));
                Assert.That(opNav.Markup, Does.Not.Contain("/logged-in"));

                using var adminCtx = CreateBunitContext(nameof(AdminRole.Administrator));
                var adminNav = adminCtx.Render<NavMenu>();
                Assert.That(adminNav.Markup, Does.Contain("/profile"));
                Assert.That(adminNav.Markup, Does.Contain("/logging-configuration"));

                Assert.That(adminCtx.Render<Home>().Markup, Does.Contain("HNMO AdminPanel"));
                Assert.That(adminCtx.Render<LoggedIn>().Markup, Does.Contain("Logged-In Players"));
                Assert.That(adminCtx.Render<Servers>().Markup, Is.Not.Empty);
                Assert.That(adminCtx.Render<CashShopCoins>().Markup, Is.Not.Empty);
                Assert.That(adminCtx.Render<MapPage>().Markup, Is.Not.Empty);
                Assert.That(adminCtx.Render<Accounts>().Markup, Is.Not.Empty);
                Assert.That(adminCtx.Render<Setup>().Markup, Is.Not.Empty);
                Assert.That(adminCtx.Render<Login>().Markup, Is.Not.Empty);
                Assert.That(adminCtx.Render<AccessDenied>().Markup, Is.Not.Empty);
                Assert.That(adminCtx.Render<NotFound>().Markup, Is.Not.Empty);
                Assert.That(adminCtx.Render<Error>().Markup, Is.Not.Empty);
            }
            finally
            {
                CultureInfo.CurrentUICulture = prev;
            }
        }
    }

    private static BunitContext CreateBunitContext(string role)
    {
        var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddLogging();
        ctx.Services.AddSingleton<IWebHostEnvironment>(new FakeWebHostEnvironment());
        ctx.Services.AddAdminPanel(new ConfigurationBuilder().Build());
        ctx.Services.AddScoped<Microsoft.JSInterop.IJSRuntime>(_ => ctx.JSInterop.JSRuntime);
        var auth = ctx.AddAuthorization();
        auth.SetAuthorized($"test-{role}");
        auth.SetRoles(role);
        return ctx;
    }

    private sealed class FakeWebHostEnvironment : IWebHostEnvironment
    {
        public string ApplicationName { get; set; } = typeof(Home).Assembly.GetName().Name!;

        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();

        public string WebRootPath { get; set; } = AppContext.BaseDirectory;

        public string EnvironmentName { get; set; } = "Development";

        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;

        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private static ClaimsPrincipal CreatePrincipal(string role)
        => new(new ClaimsIdentity([new Claim(ClaimTypes.Name, role), new Claim(ClaimTypes.Role, role)], "Test"));

    private static bool HasEffectiveRole(ClaimsPrincipal principal, string requiredRole)
        => principal.FindAll(ClaimTypes.Role)
            .SelectMany(c => AdminRoles.GetEffectiveRoles(c.Value))
            .Contains(requiredRole, StringComparer.OrdinalIgnoreCase);

    private sealed class FakeModalService : IModalService
    {
        public event Action? StateChanged
        {
            add { }
            remove { }
        }

        public IReadOnlyList<ModalState> States => [];

        public IModalReference Show<TComponent>(string title, IReadOnlyDictionary<string, object?>? parameters = null, ModalOptions? options = null)
            where TComponent : IComponent => throw new NotSupportedException();
    }

    private sealed class FakeGuildService : IGuildService
    {
        public Task<IReadOnlyList<GuildListItem>> GetGuildsAsync()
            => Task.FromResult<IReadOnlyList<GuildListItem>>([new GuildListItem(Guid.NewGuid(), "Alpha", "Master", 10, 500)]);

        public Task<AllianceDetails?> GetAllianceAsync(Guid guildId)
            => Task.FromResult<AllianceDetails?>(null);
    }

    private sealed class FakeDataService<T>(IReadOnlyList<T> items) : IDataService<T>
    {
        public Task<List<T>> GetAsync(int offset, int count)
            => Task.FromResult(items.Skip(offset).Take(count).ToList());
    }

    private sealed class FakeOpContext(AdminActor actor) : IAdminOperationContext
    {
        public ValueTask<AdminActor> GetActorAsync(CancellationToken cancellationToken) => new(actor);
    }

    private sealed class FakeAuditRepo : IAdminAuditRepository
    {
        private readonly List<AdminAuditEntry> _entries = [];

        public ValueTask<AdminAuditEntry?> GetAsync(Guid id, CancellationToken cancellationToken)
            => new(this._entries.FirstOrDefault(e => e.Id == id));

        public ValueTask AddAsync(AdminAuditEntry entry, CancellationToken cancellationToken)
        {
            this._entries.Add(entry);
            return default;
        }

        public ValueTask CompleteAsync(Guid id, string status, string? resultJson, string? errorMessage, CancellationToken cancellationToken)
        {
            var entry = this._entries.Single(e => e.Id == id);
            entry.Status = status;
            entry.ResultJson = resultJson;
            entry.ErrorMessage = errorMessage;
            return default;
        }

        public ValueTask<(IReadOnlyList<AdminAuditEntry> Items, int Total)> ReadAsync(int offset, int limit, CancellationToken cancellationToken)
            => new((this._entries.Skip(offset).Take(limit).ToList(), this._entries.Count));
    }

    private sealed class FakeDiscordConfigService : IDiscordConfigurationService
    {
        private DiscordPublisherOptions _opts = new();

        public Task<DiscordPublisherOptions> ReadAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(this._opts);

        public Task SaveAsync(DiscordPublisherOptions options, CancellationToken cancellationToken = default)
        {
            this._opts = options;
            return Task.CompletedTask;
        }
    }

    private sealed class FakeSearchIndexCache : IConfigurationSearchIndexCache
    {
        public bool IsLoaded { get; private set; }

        public IReadOnlyList<ConfigurationSearchIndexer.ConfigurationSearchEntry> Entries => [];

        public Task EnsureLoadedAsync(GameConfiguration configuration, CancellationToken cancellationToken = default)
        {
            this.IsLoaded = true;
            return Task.CompletedTask;
        }

        public IReadOnlyList<ConfigurationSearchIndexer.ConfigurationSearchEntry> Search(string? query) => [];
    }

    private sealed class FakeBootstrapAdminUserProvider : IBootstrapAdminUserProvider
    {
        private long _lastStep = -1;

        public AdminUser? User { get; } = new()
        {
            Id = BootstrapAdminUserProvider.BootstrapUserId,
            LoginName = "bootstrap",
            NormalizedLoginName = "BOOTSTRAP",
            PasswordHash = "hash",
            Role = nameof(AdminRole.Administrator),
        };

        public bool TryAdvanceTotpStep(long step)
        {
            if (step <= this._lastStep)
            {
                return false;
            }

            this._lastStep = step;
            return true;
        }
    }
}
