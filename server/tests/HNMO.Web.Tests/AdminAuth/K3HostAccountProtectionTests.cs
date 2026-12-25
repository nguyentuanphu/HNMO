// <copyright file="K3HostAccountProtectionTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.AdminAuth;

using System.IO;
using System.Security.Claims;
using HNMO.Interfaces;
using HNMO.Persistence.AdminAuth;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.Modal;
using HNMO.Web.Shared.Components.Toast;
using Microsoft.AspNetCore.Http;
using Moq;

/// <summary>
/// K3 review #1: the host is bound to the admin user's id. Another Administrator can't take the host over, neither by
/// changing the host account (password, second factor, role, deletion) nor by deleting the login and creating it again.
/// </summary>
[TestFixture]
[NonParallelizable]
public class K3HostAccountProtectionTests
{
    private AdminUser _host = null!;
    private AdminUser _other = null!;
    private InMemoryAdminUserRepository _repo = null!;

    /// <summary>Creates the host and a second Administrator; the host setting names the host by login only (an install from before the id binding).</summary>
    /// <returns>The test task.</returns>
    [SetUp]
    public async Task SetUpAsync()
    {
        this._host = new AdminUser { Id = Guid.NewGuid(), LoginName = "owner", NormalizedLoginName = "OWNER", Roles = AdminRoles.Administrator, SecurityStamp = "s1", CreatedAt = DateTime.UtcNow.AddDays(-2) };
        this._other = new AdminUser { Id = Guid.NewGuid(), LoginName = "second", NormalizedLoginName = "SECOND", Roles = AdminRoles.Administrator, SecurityStamp = "s2", CreatedAt = DateTime.UtcNow.AddDays(-1) };
        this._repo = new InMemoryAdminUserRepository();
        await this._repo.AddAsync(this._host).ConfigureAwait(false);
        await this._repo.AddAsync(this._other).ConfigureAwait(false);
        K3TestHostSetup.UseHost("owner", id: string.Empty);
    }

    /// <summary>Restores the shared test host.</summary>
    [TearDown]
    public void TearDown() => K3TestHostSetup.UseHost(K3TestHostSetup.HostLogin);

    /// <summary>The host login is bound to its id on first use, and the id is saved.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task TheHostIsBoundToItsIdOnFirstUseAsync()
    {
        Assert.That(await AdminGiftAuthorityService.IsHostAsync("owner", this._host.Id.ToString(), this._repo).ConfigureAwait(false), Is.True);
        Assert.That(AdminGiftAuthorityService.LoadHostSettings().HostAdminUserId, Is.EqualTo(this._host.Id.ToString()));
        Assert.That(await AdminGiftAuthorityService.IsHostAsync("second", this._other.Id.ToString(), this._repo).ConfigureAwait(false), Is.False);
    }

    /// <summary>
    /// Takeover route 2: another Administrator deletes the host login and creates it again with the same name. The new
    /// account is not the host. (Deleting the host is refused anyway; this covers a delete done outside the panel.)
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task ALoginDeletedAndCreatedAgainIsNotTheHostAsync()
    {
        Assert.That(await AdminGiftAuthorityService.IsHostAsync("owner", this._host.Id.ToString(), this._repo).ConfigureAwait(false), Is.True);
        await this._repo.DeleteAsync(this._host).ConfigureAwait(false);
        var impostor = new AdminUser { Id = Guid.NewGuid(), LoginName = "owner", NormalizedLoginName = "OWNER", Roles = AdminRoles.Administrator, SecurityStamp = "s3", CreatedAt = DateTime.UtcNow };
        await this._repo.AddAsync(impostor).ConfigureAwait(false);

        Assert.That(await AdminGiftAuthorityService.IsHostAsync("owner", impostor.Id.ToString(), this._repo).ConfigureAwait(false), Is.False);
        var permitError = Assert.ThrowsAsync<AdminOperationException>(async () => await AdminGiftAuthorityService
            .AuthorizeGiftAsync(new AdminActor(impostor.Id.ToString(), "owner", "panel", [AdminRoles.Administrator]), null, 1, 0, null, this._repo)
            .ConfigureAwait(false));
        Assert.That(permitError!.Kind, Is.EqualTo(AdminOperationErrorKind.Forbidden));
    }

    /// <summary>
    /// Takeover route 1: another Administrator may not reset the host's password (or second factor), change its role
    /// or delete it. The host may change the other Administrator.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task AnotherAdministratorMayNotChangeTheHostAccountAsync()
    {
        Assert.That(await AdminGiftAuthorityService.MayChangeAdminUserAsync(this._host.Id, this._other.Id, this._repo).ConfigureAwait(false), Is.False, "password reset by another admin");
        Assert.That(await AdminGiftAuthorityService.MayChangeAdminUserAsync(this._host.Id, this._host.Id, this._repo).ConfigureAwait(false), Is.True);
        Assert.That(await AdminGiftAuthorityService.MayChangeAdminUserAsync(this._other.Id, this._host.Id, this._repo).ConfigureAwait(false), Is.True);

        var service = this.CreateService(this._other.Id);

        // A refused reset never reaches the authenticator service (null here): it would throw if it did.
        await service.ResetTwoFactorAsync(this._host).ConfigureAwait(false);
        await service.SetRoleAsync(this._host, AdminRoles.Viewer).ConfigureAwait(false);
        Assert.That((await this._repo.GetByIdAsync(this._host.Id).ConfigureAwait(false))!.Roles, Is.EqualTo(AdminRoles.Administrator));
        Assert.That(await service.DeleteAsync(this._host).ConfigureAwait(false), Is.False);
        Assert.That(await this._repo.GetByIdAsync(this._host.Id).ConfigureAwait(false), Is.Not.Null);

        // Negative control: the host deletes the other Administrator.
        Assert.That(await this.CreateService(this._host.Id).DeleteAsync(this._other).ConfigureAwait(false), Is.True);
    }

    /// <summary>
    /// The in-memory demo with no admin user opens the panel to anyone (the e2e tests use it so), so its anonymous
    /// user passes the host-only and reward-settings checks there. Negative controls: the same user is refused outside
    /// the demo, and in the demo once an admin user exists; gifts stay refused.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task OnlyTheDemoWithoutAdminUsersLetsTheAnonymousUserChangeHostSettingsAsync()
    {
        var anonymous = new AdminActor(string.Empty, "anonymous", "panel", [AdminRoles.Administrator]);
        var empty = new InMemoryAdminUserRepository();

        await new AdminGiftAuthority(Mock.Of<IAdminAuditRepository>(), empty, new AdminAuditSettings { IsDemo = true }).RequireHostOrDelegateAsync(anonymous, "change rewards").ConfigureAwait(false);
        await new AdminGiftAuthority(Mock.Of<IAdminAuditRepository>(), empty, new AdminAuditSettings { IsDemo = true }).RequireHostAsync(anonymous, "grant VIP").ConfigureAwait(false);

        Assert.ThrowsAsync<AdminOperationException>(async () => await new AdminGiftAuthority(Mock.Of<IAdminAuditRepository>(), empty, new AdminAuditSettings { IsDemo = false })
            .RequireHostOrDelegateAsync(anonymous, "change rewards").ConfigureAwait(false), "not the demo");
        Assert.ThrowsAsync<AdminOperationException>(async () => await new AdminGiftAuthority(Mock.Of<IAdminAuditRepository>(), this._repo, new AdminAuditSettings { IsDemo = true })
            .RequireHostOrDelegateAsync(anonymous, "change rewards").ConfigureAwait(false), "the demo with an admin user");
        Assert.ThrowsAsync<AdminOperationException>(async () => await new AdminGiftAuthority(Mock.Of<IAdminAuditRepository>(), empty, new AdminAuditSettings { IsDemo = true })
            .AuthorizeAsync(anonymous, "a reason of ten", 1, 0).ConfigureAwait(false), "gifts");
    }

    /// <summary>
    /// The one rule shared by the panel's access check and the K3 host checks: open only in the demo without admin
    /// users. A normal start without admin users is not open.
    /// </summary>
    /// <param name="isDemo">Whether the server runs the in-memory demo.</param>
    /// <param name="anyAdminUserExists">Whether an admin user exists.</param>
    /// <param name="expected">Whether the panel is open without a sign-in.</param>
    [TestCase(true, false, true)]
    [TestCase(true, true, false)]
    [TestCase(false, false, false)]
    [TestCase(false, true, false)]
    public void TheOpenDemoRuleIsSharedAndOnlyForTheDemo(bool isDemo, bool anyAdminUserExists, bool expected)
    {
        Assert.That(new AdminAuditSettings { IsDemo = isDemo }.IsOpenDemo(anyAdminUserExists), Is.EqualTo(expected));
    }

    /// <summary>
    /// The first settings file starts from the demo's defaults (writing it must not drop the demo's host game
    /// accounts); without demo defaults it starts empty.
    /// </summary>
    [Test]
    public void TheFirstSettingsFileKeepsTheDemoDefaults()
    {
        var directory = Path.Combine(Path.GetTempPath(), "hnmo-k3-" + Guid.NewGuid().ToString("N"));
        var previous = HostSettingsStore.DefaultsWhenMissing;
        try
        {
            HostSettingsStore.DefaultsWhenMissing = static () => new HostSettings { HostGameAccounts = ["testgm"], GmItemChatCommandEnabled = true };
            var written = HostSettingsStore.LoadOrMigrate(Path.Combine(directory, "demo.json"));
            Assert.That(written.HostGameAccounts, Is.EqualTo(new[] { "testgm" }));
            Assert.That(HostSettingsStore.TryLoad(Path.Combine(directory, "demo.json"))!.HostGameAccounts, Is.EqualTo(new[] { "testgm" }));

            HostSettingsStore.DefaultsWhenMissing = null;
            Assert.That(HostSettingsStore.LoadOrMigrate(Path.Combine(directory, "real.json")).HostGameAccounts, Is.Empty);
        }
        finally
        {
            HostSettingsStore.DefaultsWhenMissing = previous;
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, true);
            }
        }
    }

    /// <summary>S5: corrupt or unreadable existing host settings must fail closed instead of falling back to new HostSettings() and promoting another admin.</summary>
    [Test]
    public void CorruptExistingHostSettingsFailsClosedInsteadOfFallingBackToDefaults()
    {
        var path = AdminGiftAuthorityService.HostSettingsPathOverride!;
        const string corrupt = "{ invalid json";
        var before = File.Exists(path) ? File.ReadAllText(path) : null;
        File.WriteAllText(path, corrupt);
        try
        {
            Assert.Throws<HostSettingsUnreadableException>(() => AdminGiftAuthorityService.LoadHostSettings());
            Assert.Throws<HostSettingsUnreadableException>(() => HostSettingsStore.Save(path, new HostSettings()));
            Assert.That(File.ReadAllText(path), Is.EqualTo(corrupt), "corrupt file must not be overwritten");
        }
        finally
        {
            // The other tests use the same file, and nothing writes over a damaged one.
            File.Delete(path);
            if (before is not null)
            {
                File.WriteAllText(path, before);
            }
        }
    }

    private AdminUserManagementService CreateService(Guid actingUserId)
    {
        var availability = new AdminUserAvailabilityService(this._repo, null!);
        var httpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, actingUserId.ToString())], "Cookies")),
        };
        return new AdminUserManagementService(null!, this._repo, null!, availability, Mock.Of<IModalService>(), Mock.Of<IToastService>(), null!, new HttpContextAccessor { HttpContext = httpContext });
    }
}
