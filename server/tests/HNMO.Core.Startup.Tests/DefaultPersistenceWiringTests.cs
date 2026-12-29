// <copyright file="DefaultPersistenceWiringTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using System.IO;
using HNMO.GameLogic;
using HNMO.GameLogic.Administration;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.PlugIns;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

/// <summary>Verifies shipped default persistence configuration and <see cref="RealmServices"/> wiring.</summary>
[TestFixture]
internal sealed class DefaultPersistenceWiringTests
{
    /// <summary>Verifies shipped appsettings.json defines per-realm save/ paths for AdminUsersPath and ApiKeysPath.</summary>
    [Test]
    public void ShippedAppSettingsDefinesAdminPanelSavePaths()
    {
        var configPath = Path.Combine(AppContext.BaseDirectory, "appsettings.json");
        Assert.That(File.Exists(configPath), Is.True, $"Expected shipped appsettings.json at {configPath}.");

        var config = new ConfigurationBuilder()
            .AddJsonFile(configPath, optional: false)
            .Build();

        Assert.Multiple(() =>
        {
            Assert.That(config["AdminPanel:AdminUsersPath"], Is.EqualTo("save/admin-users.json"));
            Assert.That(config["AdminPanel:ApiKeysPath"], Is.EqualTo("save/api-keys.json"));
        });
    }

    /// <summary>Verifies non-demo RealmServices registers per-realm persistent state stores by default and demo mode stays in memory.</summary>
    [Test]
    public void RealmServicesWiresPersistentStoresByDefaultAndDemoStaysInMemory()
    {
        var originalGiftRegistry = GiftItemRegistry.Instance;
        var tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-def-persist-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var config = new ConfigurationBuilder().Build();
            var prodOptions = new StartupOptions([], _ => null);
            var prodServices = new ServiceCollection();
            prodServices.AddRealm(new RealmProfile("s9"), [], prodOptions, config, new HostExtensions());

            using (var prodSp = prodServices.BuildServiceProvider())
            {
                var stateStore = prodSp.GetRequiredService<IHnmoStateStore>();
                var loginRules = prodSp.GetRequiredService<ILoginRules>();
                var accountBlocks = prodSp.GetRequiredService<IAccountBlocks>();
                var giftRegistry = prodSp.GetRequiredService<GiftItemRegistry>();

                Assert.Multiple(() =>
                {
                    Assert.That(stateStore, Is.InstanceOf<HnmoStateStore>());
                    Assert.That(((HnmoStateStore)stateStore).Season, Is.EqualTo("s9"));
                    Assert.That(loginRules, Is.InstanceOf<LoginRules>().And.Not.SameAs(LoginRules.Instance));
                    Assert.That(accountBlocks, Is.InstanceOf<AccountBlocks>().And.Not.SameAs(AccountBlocks.Instance));
                    Assert.That(giftRegistry, Is.SameAs(GiftItemRegistry.Instance));
                });
            }

            // Demo mode leaves the process-wide default GiftItemRegistry untouched and uses isolated instances.
            GiftItemRegistry.ConfigureDefault(originalGiftRegistry);
            var demoOptions = new StartupOptions(["-demo"], _ => null);
            var demoServices = new ServiceCollection();
            demoServices.AddRealm(new RealmProfile("s9"), ["-demo"], demoOptions, config, new HostExtensions());

            using var demoSp = demoServices.BuildServiceProvider();
            var demoGift = demoSp.GetRequiredService<GiftItemRegistry>();
            Assert.Multiple(() =>
            {
                Assert.That(demoGift, Is.Not.SameAs(originalGiftRegistry));
                Assert.That(GiftItemRegistry.Instance, Is.SameAs(originalGiftRegistry));
            });

            // Restart survival using CreatePersistent default file name against an isolated save path.
            var stateFile = Path.Combine(tempDir, HnmoSaveFolder.DefaultStateFileName);
            var store = new HnmoStateStore("s9");
            var now = new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);
            var block = new AccountBlock("rule", "luat", "admin", now.AddHours(2)) { Kind = BlockKind.Account };
            var serial = Guid.NewGuid();

            var blocks1 = AccountBlocks.CreatePersistent(stateFile, store);
            blocks1.AddAsync("persistuser", block, now).AsTask().GetAwaiter().GetResult();
            blocks1.MarkDeleted("deleteduser");

            var gift1 = GiftItemRegistry.CreatePersistent(stateFile, store);
            gift1.MarkBound(serial);

            var blocks2 = AccountBlocks.CreatePersistent(stateFile, store);
            var gift2 = GiftItemRegistry.CreatePersistent(stateFile, store);

            Assert.Multiple(() =>
            {
                Assert.That(blocks2.GetLoginBlockAsync("persistuser", null, null, now).AsTask().GetAwaiter().GetResult(), Is.Not.Null);
                Assert.That(blocks2.IsDeletedAsync("deleteduser").AsTask().GetAwaiter().GetResult(), Is.True);
                Assert.That(gift2.IsBound(serial), Is.True);
            });
        }
        finally
        {
            GiftItemRegistry.ConfigureDefault(originalGiftRegistry);
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    /// <summary>Verifies relative AdminUsersPath / ApiKeysPath resolve to the per-realm save/ folder regardless of CurrentDirectory, while rooted paths pass through.</summary>
    [Test]
    public void ResolveAdminSavePathUsesRealmSaveFolderAndPreservesRootedPaths()
    {
        var packageRoot = Path.Combine(Path.GetTempPath(), $"hnmo-admin-paths-{Guid.NewGuid():N}");
        var otherCwd = Path.Combine(packageRoot, "elsewhere");
        Directory.CreateDirectory(otherCwd);
        var originalCwd = Environment.CurrentDirectory;
        try
        {
            Environment.CurrentDirectory = otherCwd;
            var absolute = Path.Combine(packageRoot, "custom", "admin-users.json");

            Assert.Multiple(() =>
            {
                Assert.That(HNMO.Web.AdminPanel.WebApplicationExtensions.ResolveAdminSavePath(null, "s9", packageRoot), Is.Null);
                Assert.That(HNMO.Web.AdminPanel.WebApplicationExtensions.ResolveAdminSavePath("   ", "s9", packageRoot), Is.Null);
                Assert.That(HNMO.Web.AdminPanel.WebApplicationExtensions.ResolveAdminSavePath(absolute, "s9", packageRoot), Is.EqualTo(Path.GetFullPath(absolute)));
                Assert.That(
                    HNMO.Web.AdminPanel.WebApplicationExtensions.ResolveAdminSavePath("save/admin-users.json", "s6", packageRoot),
                    Is.EqualTo(Path.GetFullPath(Path.Combine(packageRoot, "save", "admin-users.json"))));
                Assert.That(
                    HNMO.Web.AdminPanel.WebApplicationExtensions.ResolveAdminSavePath("save/admin-users.json", "s9", packageRoot),
                    Is.EqualTo(Path.GetFullPath(Path.Combine(packageRoot, "save", "s9", "admin-users.json"))));
                Assert.That(
                    HNMO.Web.AdminPanel.WebApplicationExtensions.ResolveAdminSavePath("save/api-keys.json", "arena", packageRoot),
                    Is.EqualTo(Path.GetFullPath(Path.Combine(packageRoot, "save", "arena", "api-keys.json"))));
            });
        }
        finally
        {
            Environment.CurrentDirectory = originalCwd;
            if (Directory.Exists(packageRoot))
            {
                Directory.Delete(packageRoot, recursive: true);
            }
        }
    }
}
