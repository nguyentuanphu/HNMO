// <copyright file="FirstHostAccountServiceTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.AdminAuth;

using System.Threading;
using HNMO.Persistence.AdminAuth;
using HNMO.Web.AdminPanel.Auth;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

/// <summary>
/// Tests the first host account: made only while no admin user exists, once, with the checks of the form,
/// rate limited, and the password never reaches the log.
/// </summary>
[TestFixture]
public sealed class FirstHostAccountServiceTests
{
    private const string Password = "a long enough host password";

    /// <summary>
    /// Tests that the form is due while no admin user exists and the database answers.
    /// </summary>
    [Test]
    public async Task StateNeedsTheFirstAccountWithoutAUserAsync()
    {
        using var fixture = new Fixture();

        var state = await fixture.Service.GetStateAsync().ConfigureAwait(false);

        Assert.That(state, Is.EqualTo(new HostAccountState(true, true)));
    }

    /// <summary>
    /// Tests that an unreachable database is reported as not ready, not as "no account".
    /// </summary>
    [Test]
    public async Task StateSaysTheDatabaseIsNotReadyAsync()
    {
        using var fixture = new Fixture(new UnavailableAdminUserRepository());

        var state = await fixture.Service.GetStateAsync().ConfigureAwait(false);
        var status = await fixture.Service.CreateFirstAsync("admin", "me@example.com", Password, Password).ConfigureAwait(false);

        Assert.That(state, Is.EqualTo(new HostAccountState(false, false)));
        Assert.That(status, Is.EqualTo(HostAccountStatus.DatabaseNotReady));
    }

    /// <summary>
    /// Tests that the account is an Administrator with its private e-mail, a hashed password, and ends the setup mode.
    /// </summary>
    [Test]
    public async Task CreatesAnAdministratorWithItsEmailAsync()
    {
        using var fixture = new Fixture();
        await fixture.Keys.AddAsync(new ApiKey { Id = Guid.NewGuid(), Name = "early", KeyHash = "h", KeyPrefix = "p" }).ConfigureAwait(false);

        var status = await fixture.Service.CreateFirstAsync("  Henry ", " me@example.com ", Password, Password).ConfigureAwait(false);

        Assert.That(status, Is.EqualTo(HostAccountStatus.Done));
        var user = (await fixture.Users.GetAllAsync().ConfigureAwait(false)).Single();
        Assert.That(user.LoginName, Is.EqualTo("Henry"));
        Assert.That(user.Email, Is.EqualTo("me@example.com"));
        Assert.That(user.Roles, Is.EqualTo(AdminRoles.Administrator));
        Assert.That(user.PasswordHash, Is.Not.Empty.And.Not.Contain(Password));
        Assert.That(new BCryptPasswordHasher().VerifyHashedPassword(user, user.PasswordHash, Password), Is.EqualTo(PasswordVerificationResult.Success));
        Assert.That((await fixture.Keys.GetAllAsync().ConfigureAwait(false)).Single().IsDisabled, Is.True, "API keys of the setup mode are disabled.");
        Assert.That(await fixture.Service.GetStateAsync().ConfigureAwait(false), Is.EqualTo(new HostAccountState(true, false)));
    }

    /// <summary>
    /// Tests that the endpoint works once: a second call is refused and changes nothing.
    /// </summary>
    [Test]
    public async Task WorksOnlyOnceAsync()
    {
        using var fixture = new Fixture();
        await fixture.Service.CreateFirstAsync("admin", "me@example.com", Password, Password).ConfigureAwait(false);

        var second = await fixture.Service.CreateFirstAsync("intruder", "x@example.com", "another long password!", "another long password!").ConfigureAwait(false);

        Assert.That(second, Is.EqualTo(HostAccountStatus.NotAllowed));
        Assert.That((await fixture.Users.GetAllAsync().ConfigureAwait(false)).Select(u => u.LoginName), Is.EqualTo(new[] { "admin" }));
    }

    /// <summary>
    /// Tests that requests at the same moment make one account only.
    /// </summary>
    [Test]
    public async Task ConcurrentCallsMakeOneAccountAsync()
    {
        using var fixture = new Fixture(new InMemoryAdminUserRepository(detached: true));

        var results = await Task.WhenAll(Enumerable.Range(0, 6).Select(i => fixture.Service.CreateFirstAsync($"admin{i}", "me@example.com", Password, Password))).ConfigureAwait(false);

        Assert.That(results.Count(r => r == HostAccountStatus.Done), Is.EqualTo(1));
        Assert.That(await fixture.Users.GetCountAsync().ConfigureAwait(false), Is.EqualTo(1));
    }

    /// <summary>
    /// Tests that a configured bootstrap user already counts as an admin user.
    /// </summary>
    [Test]
    public async Task RefusesWhenABootstrapUserExistsAsync()
    {
        using var fixture = new Fixture(bootstrap: new BootstrapAdminUserOptions { LoginName = "boot", Password = Password });

        var status = await fixture.Service.CreateFirstAsync("admin", "me@example.com", Password, Password).ConfigureAwait(false);

        Assert.That(status, Is.EqualTo(HostAccountStatus.NotAllowed));
    }

    /// <summary>
    /// Tests the checks of the form.
    /// </summary>
    /// <param name="name">The name.</param>
    /// <param name="email">The e-mail.</param>
    /// <param name="password">The password.</param>
    /// <param name="confirmation">The confirmation.</param>
    /// <param name="expected">The expected result.</param>
    [TestCase("ab", "me@example.com", "a long enough host password", "a long enough host password", HostAccountStatus.InvalidName)]
    [TestCase(" admin", "me@example.com", "a long enough host password", "a long enough host password", HostAccountStatus.Done)]
    [TestCase("admin", "no-at-sign", "a long enough host password", "a long enough host password", HostAccountStatus.InvalidEmail)]
    [TestCase("admin", "", "a long enough host password", "a long enough host password", HostAccountStatus.InvalidEmail)]
    [TestCase("admin", "me@example.com", "short", "short", HostAccountStatus.WeakPassword)]
    [TestCase("admin", "me@example.com", "elevenchars", "elevenchars", HostAccountStatus.WeakPassword)]
    [TestCase("admin", "me@example.com", "a long enough host password", "a long enough host passwore", HostAccountStatus.PasswordsDiffer)]
    public async Task ChecksTheFormAsync(string name, string email, string password, string confirmation, HostAccountStatus expected)
    {
        using var fixture = new Fixture();

        var status = await fixture.Service.CreateFirstAsync(name, email, password, confirmation).ConfigureAwait(false);

        Assert.That(status, Is.EqualTo(expected));
        Assert.That(await fixture.Users.GetCountAsync().ConfigureAwait(false), Is.EqualTo(expected == HostAccountStatus.Done ? 1 : 0));
    }

    /// <summary>
    /// Tests that any address of the right shape is accepted (no mail is sent to check it).
    /// </summary>
    /// <param name="email">The address.</param>
    /// <param name="valid">Whether it is accepted.</param>
    [TestCase("me@example.com", true)]
    [TestCase("a@b.c", true)]
    [TestCase("me@localhost", false)]
    [TestCase("@example.com", false)]
    [TestCase("me@", false)]
    [TestCase("me@@example.com", false)]
    [TestCase("me @example.com", false)]
    [TestCase("me@.com", false)]
    [TestCase(null, false)]
    public void ChecksTheShapeOfAnEmail(string? email, bool valid)
    {
        Assert.That(FirstHostAccountService.IsValidEmail(email), Is.EqualTo(valid));
    }

    /// <summary>
    /// Tests the rate limit: eight tries a minute, then it waits.
    /// </summary>
    [Test]
    public async Task LimitsTheTriesPerMinuteAsync()
    {
        var now = new DateTime(2026, 11, 29, 1, 0, 0, DateTimeKind.Utc);
        using var fixture = new Fixture(clock: () => now);

        for (var i = 0; i < 8; i++)
        {
            Assert.That(await fixture.Service.CreateFirstAsync("admin", "bad", Password, Password).ConfigureAwait(false), Is.EqualTo(HostAccountStatus.InvalidEmail));
        }

        Assert.That(await fixture.Service.CreateFirstAsync("admin", "me@example.com", Password, Password).ConfigureAwait(false), Is.EqualTo(HostAccountStatus.RateLimited));
        Assert.That(await fixture.Users.GetCountAsync().ConfigureAwait(false), Is.Zero);

        now = now.AddSeconds(61);
        Assert.That(await fixture.Service.CreateFirstAsync("admin", "me@example.com", Password, Password).ConfigureAwait(false), Is.EqualTo(HostAccountStatus.Done));
    }

    /// <summary>
    /// Tests that the password, in no try, is written to the log.
    /// </summary>
    [Test]
    public async Task NeverLogsThePasswordAsync()
    {
        using var fixture = new Fixture();

        await fixture.Service.CreateFirstAsync("admin", "me@example.com", Password, "different password!").ConfigureAwait(false);
        await fixture.Service.CreateFirstAsync("admin", "me@example.com", Password, Password).ConfigureAwait(false);
        await fixture.Service.CreateFirstAsync("admin", "me@example.com", Password, Password).ConfigureAwait(false);
        await fixture.Service.ResetPasswordAsync("admin", "new long password 1234", "new long password 1234").ConfigureAwait(false);

        Assert.That(fixture.Log.Messages, Is.Not.Empty);
        Assert.That(string.Join('\n', fixture.Log.Messages), Does.Not.Contain(Password).And.Not.Contain("new long password 1234").And.Not.Contain("different password"));
    }

    /// <summary>
    /// Tests that the account comes with one enabled Administrator API key for the player website: only its hash is
    /// stored, the registry the public API uses accepts it, and the key of the setup mode stays disabled.
    /// </summary>
    [Test]
    public async Task CreatesTheWebsiteKeyWithTheAccountAsync()
    {
        using var fixture = new Fixture();
        await fixture.Keys.AddAsync(new ApiKey { Id = Guid.NewGuid(), Name = "early", KeyHash = "h", KeyPrefix = "p" }).ConfigureAwait(false);

        var created = await fixture.Service.CreateFirstWithWebsiteKeyAsync("admin", "me@example.com", Password, Password).ConfigureAwait(false);

        Assert.That(created.Status, Is.EqualTo(HostAccountStatus.Done));
        Assert.That(created.WebsiteKey, Does.StartWith(ApiKeyGenerator.KeyPrefix));
        var stored = (await fixture.Keys.GetAllAsync().ConfigureAwait(false)).Single(k => k.Name == FirstHostAccountService.WebsiteKeyName);
        Assert.That(stored.Roles, Is.EqualTo(AdminRoles.Administrator));
        Assert.That(stored.IsDisabled, Is.False);
        Assert.That(stored.KeyHash, Is.EqualTo(ApiKeyGenerator.Hash(created.WebsiteKey!)).And.Not.EqualTo(created.WebsiteKey));
        Assert.That(stored.KeyPrefix, Is.EqualTo(ApiKeyGenerator.GetVisiblePrefix(created.WebsiteKey!)));
        Assert.That((await fixture.Keys.GetAllAsync().ConfigureAwait(false)).Single(k => k.Name == "early").IsDisabled, Is.True);

        // The check of the public API (api/status with X-Api-Key) goes through this registry.
        var client = await new ApiKeyRegistry(fixture.Keys).FindAsync(created.WebsiteKey!).ConfigureAwait(false);
        Assert.That(client, Is.Not.Null);
        Assert.That(client!.Roles, Does.Contain(AdminRoles.Administrator));
        Assert.That(string.Join('\n', fixture.Log.Messages), Does.Not.Contain(created.WebsiteKey));
    }

    /// <summary>
    /// Tests that the second call makes neither an account nor a key, and a refused form makes no key.
    /// </summary>
    [Test]
    public async Task MakesTheWebsiteKeyOnlyOnceAsync()
    {
        using var fixture = new Fixture();
        var refused = await fixture.Service.CreateFirstWithWebsiteKeyAsync("admin", "bad", Password, Password).ConfigureAwait(false);
        var first = await fixture.Service.CreateFirstWithWebsiteKeyAsync("admin", "me@example.com", Password, Password).ConfigureAwait(false);

        var second = await fixture.Service.CreateFirstWithWebsiteKeyAsync("other", "x@example.com", Password, Password).ConfigureAwait(false);

        Assert.That(refused, Is.EqualTo(new HostAccountCreation(HostAccountStatus.InvalidEmail)));
        Assert.That(first.WebsiteKey, Is.Not.Null);
        Assert.That(second, Is.EqualTo(new HostAccountCreation(HostAccountStatus.NotAllowed)));
        Assert.That(await fixture.Keys.GetAllAsync().ConfigureAwait(false), Has.Count.EqualTo(1));
    }

    /// <summary>
    /// Tests that the plain form of the call (no website key wanted) makes none.
    /// </summary>
    [Test]
    public async Task CreateFirstAloneMakesNoKeyAsync()
    {
        using var fixture = new Fixture();

        await fixture.Service.CreateFirstAsync("admin", "me@example.com", Password, Password).ConfigureAwait(false);

        Assert.That(await fixture.Keys.GetAllAsync().ConfigureAwait(false), Is.Empty);
    }

    /// <summary>
    /// Tests that a key which can't be stored doesn't lose the account.
    /// </summary>
    [Test]
    public async Task KeepsTheAccountWhenTheKeyCannotBeStoredAsync()
    {
        using var fixture = new Fixture(failingKeys: true);

        var created = await fixture.Service.CreateFirstWithWebsiteKeyAsync("admin", "me@example.com", Password, Password).ConfigureAwait(false);

        Assert.That(created, Is.EqualTo(new HostAccountCreation(HostAccountStatus.Done)));
        Assert.That(await fixture.Users.GetCountAsync().ConfigureAwait(false), Is.EqualTo(1));
        Assert.That(string.Join('\n', fixture.Log.Messages), Does.Contain("could not be created"));
    }

    /// <summary>
    /// Tests that a lost password is reset for the only Administrator, which also lifts a lockout.
    /// </summary>
    [Test]
    public async Task ResetsALostPasswordAsync()
    {
        using var fixture = new Fixture();
        await fixture.Service.CreateFirstAsync("admin", "me@example.com", Password, Password).ConfigureAwait(false);
        var before = (await fixture.Users.GetAllAsync().ConfigureAwait(false)).Single();
        before.LockoutEnd = DateTimeOffset.UtcNow.AddHours(1);
        before.AccessFailedCount = 5;
        await fixture.Users.UpdateAsync(before).ConfigureAwait(false);

        var status = await fixture.Service.ResetPasswordAsync(null, "brand new long password", "brand new long password").ConfigureAwait(false);

        Assert.That(status, Is.EqualTo(HostAccountStatus.Done));
        var user = (await fixture.Users.GetAllAsync().ConfigureAwait(false)).Single();
        Assert.That(new BCryptPasswordHasher().VerifyHashedPassword(user, user.PasswordHash, "brand new long password"), Is.EqualTo(PasswordVerificationResult.Success));
        Assert.That(user.LockoutEnd, Is.Null);
        Assert.That(user.AccessFailedCount, Is.Zero);
    }

    /// <summary>
    /// Tests that a reset needs a name when several Administrators exist, and an Administrator at all.
    /// </summary>
    [Test]
    public async Task ResetNeedsAnAdministratorAsync()
    {
        using var fixture = new Fixture();
        Assert.That(await fixture.Service.ResetPasswordAsync(null, "brand new long password", "brand new long password").ConfigureAwait(false), Is.EqualTo(HostAccountStatus.NotAllowed));

        await fixture.Service.CreateFirstAsync("admin", "me@example.com", Password, Password).ConfigureAwait(false);
        await fixture.Users.AddAsync(AdminPanelSetupModeTests.CreateUser("second")).ConfigureAwait(false);

        Assert.That(await fixture.Service.ResetPasswordAsync(null, "brand new long password", "brand new long password").ConfigureAwait(false), Is.EqualTo(HostAccountStatus.NotAllowed));
        Assert.That(await fixture.Service.ResetPasswordAsync("second", "brand new long password", "brand new long password").ConfigureAwait(false), Is.EqualTo(HostAccountStatus.Done));
        Assert.That(await fixture.Service.ResetPasswordAsync("second", "short", "short").ConfigureAwait(false), Is.EqualTo(HostAccountStatus.WeakPassword));
    }

    /// <summary>
    /// AUDIT (claim 1): the admin user, the disabling of the setup keys and the website key are three separate writes. A failure after the
    /// user was stored (here: while disabling the setup-mode keys) throws out of the service, leaves an admin without a website key, a
    /// setup-mode key still enabled, and makes the once-only path answer NotAllowed from then on.
    /// </summary>
    [Test]
    public async Task AuditFailureAfterTheUserWasStoredLeavesAnAdminWithoutKeyAndTheFirstPathClosedAsync()
    {
        using var fixture = new Fixture(failingDisable: true);
        await fixture.Keys.AddAsync(new ApiKey { Id = Guid.NewGuid(), Name = "setup-mode key", KeyHash = "h", KeyPrefix = "p", Roles = AdminRoles.Administrator }).ConfigureAwait(false);

        Assert.That(
            async () => await fixture.Service.CreateFirstWithWebsiteKeyAsync("admin", "me@example.com", Password, Password).ConfigureAwait(false),
            Throws.InvalidOperationException);

        Assert.That(await fixture.Users.GetCountAsync().ConfigureAwait(false), Is.EqualTo(1), "the admin stands");
        var keys = await fixture.Keys.GetAllAsync().ConfigureAwait(false);
        Assert.That(keys.Select(k => k.Name), Is.EqualTo(new[] { "setup-mode key" }), "no website key was made");
        // (The in-memory repository mutates the object before UpdateAsync, so it cannot show that the persisted setup-mode key stays enabled in a real database.)
        var again = await fixture.Service.CreateFirstWithWebsiteKeyAsync("admin2", "me@example.com", Password, Password).ConfigureAwait(false);
        Assert.That(again.Status, Is.EqualTo(HostAccountStatus.NotAllowed), "never runs again: no way to get the website key from this path");
    }

    /// <summary>
    /// AUDIT (claim 4): an Operator key does not carry the CashShop role (only Administrator does), so welcome coins need Operator + CashShop;
    /// and an Operator is enough for the verified-ticket / password-reset / register policies (AuthenticatedOperator).
    /// </summary>
    [Test]
    public void AuditOperatorKeyHasNoCashShopButFullOperatorRights()
    {
        Assert.That(AdminRoles.GetEffectiveRoles("Operator"), Is.EquivalentTo(new[] { "Viewer", "Operator" }));
        Assert.That(AdminRoles.GetEffectiveRoles("Administrator"), Does.Contain("CashShop").And.Contain("Operator"));
        Assert.That(AdminRoles.GetEffectiveRoles("CashShop"), Is.EquivalentTo(new[] { "CashShop" }));
    }

    private sealed class FailingApiKeyRepository : InMemoryApiKeyRepository
    {
        public override ValueTask AddAsync(ApiKey apiKey, CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("The key table is gone.");
    }

    private sealed class FailingUpdateApiKeyRepository : InMemoryApiKeyRepository
    {
        public override ValueTask UpdateAsync(ApiKey apiKey, CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("The key table went away between the user and the key (simulated).");
    }

    private sealed class CapturingLogger : ILoggerProvider, ILogger
    {
        public List<string> Messages { get; } = [];

        public ILogger CreateLogger(string categoryName) => this;

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => this.Messages.Add(formatter(state, exception) + exception);

        public void Dispose()
        {
        }
    }

    private sealed class Fixture : IDisposable
    {
        private readonly ServiceProvider _services;

        public Fixture(IAdminUserRepository? users = null, BootstrapAdminUserOptions? bootstrap = null, Func<DateTime>? clock = null, bool failingKeys = false, bool failingDisable = false)
        {
            this.Users = users ?? new InMemoryAdminUserRepository();
            this.Keys = failingKeys ? new FailingApiKeyRepository() : failingDisable ? new FailingUpdateApiKeyRepository() : new InMemoryApiKeyRepository();
            var services = new ServiceCollection();
            services.AddLogging(builder => builder.AddProvider(this.Log));
            services.AddDataProtection();
            services.AddSingleton(this.Users);
            services.AddSingleton<IApiKeyRepository>(this.Keys);
            services.AddSingleton(Options.Create(new AdminPanelAuthOptions { BootstrapUser = bootstrap }));
            services.AddSingleton<AdminUserSecretProtector>();
            services.AddSingleton<IPasswordHasher<AdminUser>, BCryptPasswordHasher>();
            services.AddSingleton<BootstrapAdminUserProvider>();
            services.AddSingleton<AdminUserAvailabilityService>();
            services.AddSingleton<AdminPanelSetupMode>();
            services.AddScoped<AdminUserStore>();
            services.AddScoped<IUserStore<AdminUser>>(provider => provider.GetRequiredService<AdminUserStore>());
            services.AddIdentityCore<AdminUser>(options =>
                {
                    options.Password.RequiredLength = 12;
                    options.Password.RequireDigit = false;
                    options.Password.RequireLowercase = false;
                    options.Password.RequireUppercase = false;
                    options.Password.RequireNonAlphanumeric = false;
                })
                .AddDefaultTokenProviders();
            services.AddSingleton(provider => new FirstHostAccountService(
                provider.GetRequiredService<IServiceScopeFactory>(),
                provider.GetRequiredService<IAdminUserRepository>(),
                provider.GetRequiredService<AdminUserAvailabilityService>(),
                provider.GetRequiredService<AdminPanelSetupMode>(),
                provider.GetRequiredService<ILogger<FirstHostAccountService>>(),
                clock,
                provider.GetRequiredService<IApiKeyRepository>()));
            this._services = services.BuildServiceProvider();
        }

        public IAdminUserRepository Users { get; }

        public InMemoryApiKeyRepository Keys { get; }

        public CapturingLogger Log { get; } = new();

        public FirstHostAccountService Service => this._services.GetRequiredService<FirstHostAccountService>();

        public void Dispose() => this._services.Dispose();
    }
}
