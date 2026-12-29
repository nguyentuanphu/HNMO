// <copyright file="Track1PersistentAuthStoresTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.IO;
using HNMO.Persistence.AdminAuth;
using HNMO.Web.AdminPanel;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Operations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

/// <summary>Tests restart persistence of <see cref="AdminUserStore"/> and <see cref="ApiKeyRegistry"/>.</summary>
[TestFixture]
internal sealed class Track1PersistentAuthStoresTests
{
    private string _tempDir = string.Empty;

    /// <summary>Creates a fresh temp directory for each test.</summary>
    [SetUp]
    public void CreateTempDir()
    {
        this._tempDir = Path.Combine(Path.GetTempPath(), "hnmo-track1-web-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(this._tempDir);
    }

    /// <summary>Deletes temporary files after each test.</summary>
    [TearDown]
    public void CleanupTempDir()
    {
        if (Directory.Exists(this._tempDir))
        {
            Directory.Delete(this._tempDir, recursive: true);
        }
    }

    /// <summary>AdminUserStore persists saved and deleted users across fresh store instances.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AdminUserStoreSurvivesRestartAsync()
    {
        var path = Path.Combine(this._tempDir, "admin-users.json");
        var first = new AdminUserStore(path);
        var admin = new AdminUser
        {
            LoginName = "opsadmin",
            PasswordHash = "hashed-pw",
            Role = nameof(AdminRole.Administrator),
            SecurityStamp = "stamp-1",
            IsTwoFactorEnabled = true,
        };
        await first.SaveAsync(admin).ConfigureAwait(false);

        var second = new AdminUserStore(path);
        Assert.That(await second.AnyExistsAsync().ConfigureAwait(false), Is.True);
        var loaded = await second.FindByLoginNameAsync("OPSADMIN").ConfigureAwait(false);
        Assert.That(loaded, Is.Not.Null);
        Assert.That(loaded!.Id, Is.EqualTo(admin.Id));
        Assert.That(loaded.Role, Is.EqualTo(nameof(AdminRole.Administrator)));
        Assert.That(loaded.IsTwoFactorEnabled, Is.True);

        Assert.That(await second.DeleteAsync(admin.Id).ConfigureAwait(false), Is.True);
        var third = new AdminUserStore(path);
        Assert.That(await third.AnyExistsAsync().ConfigureAwait(false), Is.False);
    }

    /// <summary>ApiKeyRegistry persists active and disabled keys, tool groups, and permissions across fresh instances.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ApiKeyRegistrySurvivesRestartAsync()
    {
        var path = Path.Combine(this._tempDir, "api-keys.json");
        var (activeKey, activeHash, _) = ApiKeyRegistry.GenerateKey();
        var (disabledKey, disabledHash, _) = ApiKeyRegistry.GenerateKey();

        var first = new ApiKeyRegistry(path);
        var perms = new Dictionary<string, AdminPermissionLevel> { ["accounts"] = AdminPermissionLevel.Change };
        first.Register(Guid.NewGuid(), "bot-active", activeHash, [nameof(AdminRole.Operator)], "accounts.*", perms, isDisabled: false);
        first.Register(Guid.NewGuid(), "bot-disabled", disabledHash, [nameof(AdminRole.Viewer)], string.Empty, null, isDisabled: true);

        var second = new ApiKeyRegistry(path);
        var resolved = await second.FindAsync(activeKey).ConfigureAwait(false);
        Assert.That(resolved, Is.Not.Null);
        Assert.That(resolved!.Name, Is.EqualTo("bot-active"));
        Assert.That(resolved.AllowedToolGroups, Is.EqualTo("accounts.*"));
        Assert.That(resolved.Permissions!["accounts"], Is.EqualTo(AdminPermissionLevel.Change));
        Assert.That(await second.FindAsync(disabledKey).ConfigureAwait(false), Is.Null);
    }

    /// <summary>AddAdminPanel wires configured file paths into AdminUserStore and ApiKeyRegistry.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AddAdminPanelWiresPersistentPathsAsync()
    {
        var usersPath = Path.Combine(this._tempDir, "di-users.json");
        var keysPath = Path.Combine(this._tempDir, "di-keys.json");
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["AdminPanel:AdminUsersPath"] = usersPath,
                ["AdminPanel:ApiKeysPath"] = keysPath,
            })
            .Build();

        var services = new ServiceCollection();
        services.AddAdminPanel(config);
        await using var sp = services.BuildServiceProvider();

        var users = sp.GetRequiredService<IAdminUserStore>();
        await users.SaveAsync(new AdminUser { LoginName = "diadmin", PasswordHash = "h" }).ConfigureAwait(false);

        var (key, hash, _) = ApiKeyRegistry.GenerateKey();
        var keys = sp.GetRequiredService<IApiKeyRegistry>();
        keys.Register(Guid.NewGuid(), "di-client", hash, [nameof(AdminRole.Viewer)]);

        Assert.That(await new AdminUserStore(usersPath).FindByLoginNameAsync("diadmin").ConfigureAwait(false), Is.Not.Null);
        Assert.That(await new ApiKeyRegistry(keysPath).FindAsync(key).ConfigureAwait(false), Is.Not.Null);
    }
}
