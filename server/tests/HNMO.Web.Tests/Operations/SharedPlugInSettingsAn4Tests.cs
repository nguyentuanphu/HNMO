// <copyright file="SharedPlugInSettingsAn4Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Operations;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.ActivityLog;
using HNMO.GameLogic.PlugIns.ItemMarket;
using HNMO.GameLogic.PlugIns.News;
using HNMO.GameLogic.PlugIns.Vip;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.Modal;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Shared.Services;
using HNMO.Web.Tests.Mcp;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>
/// Unit tests for AN-4: shared plug-in settings writes (including world-free Shared Host and Realm Forbidden checks)
/// and shared-first reads across <see cref="GameNameController"/>, <see cref="NewsAdminOperations"/>,
/// <see cref="VipAdminOperations"/>, <see cref="AdminHostBranding"/>, and <see cref="PlugInController"/>.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class SharedPlugInSettingsAn4Tests
{
    /// <summary>
    /// Verifies <see cref="PluginWriteOperations"/> writes shared plug-in changes to
    /// <see cref="ISharedPlugInSettingsStore"/> and local <see cref="PlugInConfiguration"/> when a local row exists,
    /// reading current state from the shared store first so divergent local state does not clobber shared settings.
    /// </summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task PluginWriteOperationsReadsSharedFirstAndUpdatesSharedAndLocalAsync()
    {
        var shared = new InMemorySharedPlugInSettingsStore();
        using var scope = SharedPlugInSettingsRegistry.UseTemporarily(shared);

        var persistence = new InMemoryPersistenceContextProvider();
        GameConfiguration gameConfig;
        PlugInConfiguration localRow;
        using (var setup = persistence.CreateNewContext())
        {
            gameConfig = setup.CreateNew<GameConfiguration>();
            localRow = setup.CreateNew<PlugInConfiguration>();
            localRow.TypeId = typeof(GameNamePlugIn).GUID;
            localRow.IsActive = true;
            localRow.CustomConfiguration = JsonSerializer.Serialize(new GameNameConfiguration { Name = "Local MU" });
            gameConfig.PlugInConfigurations.Add(localRow);
            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        var sharedInitial = JsonSerializer.Serialize(new GameNameConfiguration { Name = "Shared MU" });
        await shared.UpsertAsync(new SharedPlugInSettingRecord(typeof(GameNamePlugIn).GUID, true, sharedInitial, DateTime.UtcNow)).ConfigureAwait(false);

        var dataSource = new Mock<IDataSource<GameConfiguration>>();
        dataSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(gameConfig);
        var writes = CreateWriteOperations(persistence, dataSource.Object, HnmoHostMode.Shared);

        // Toggle active off: must keep Shared MU config (not overwrite with stale Local MU).
        var togglePreview = await writes.SetActiveAsync(typeof(GameNamePlugIn).GUID, false, false, null, default).ConfigureAwait(false);
        await writes.SetActiveAsync(typeof(GameNamePlugIn).GUID, false, true, togglePreview["confirmationToken"]!.GetValue<string>(), default).ConfigureAwait(false);

        var afterToggle = await shared.GetAsync(typeof(GameNamePlugIn).GUID).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(afterToggle, Is.Not.Null);
            Assert.That(afterToggle!.IsActive, Is.False);
            Assert.That(afterToggle.CustomConfiguration, Does.Contain("Shared MU"));
            Assert.That(localRow.IsActive, Is.False);
        });

        // Replace configuration from panel: must keep shared IsActive=false and update both stores.
        var updated = new GameNameConfiguration { Name = "Nova MU" };
        var holder = new PlugInConfiguration();
        holder.SetConfiguration(updated, null);
        var json = holder.CustomConfiguration ?? "{}";
        var replacePreview = await writes.ReplaceFromPanelAsync(typeof(GameNamePlugIn).GUID, updated, json, false, null, default).ConfigureAwait(false);
        await writes.ReplaceFromPanelAsync(typeof(GameNamePlugIn).GUID, updated, json, true, replacePreview["confirmationToken"]!.GetValue<string>(), default).ConfigureAwait(false);

        var afterReplace = await shared.GetAsync(typeof(GameNamePlugIn).GUID).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(afterReplace, Is.Not.Null);
            Assert.That(afterReplace!.IsActive, Is.False);
            Assert.That(afterReplace.CustomConfiguration, Does.Contain("Nova MU"));
            Assert.That(localRow.CustomConfiguration, Does.Contain("Nova MU"));
        });
    }

    /// <summary>
    /// Verifies <see cref="PluginWriteOperations"/> succeeds in world-free <see cref="HnmoHostMode.Shared"/> mode
    /// both when <see cref="GameConfiguration"/> has zero <see cref="PlugInConfiguration"/> rows and when
    /// <see cref="IDataSource{GameConfiguration}.GetOwnerAsync"/> throws <see cref="OwnerNotFoundException"/>.
    /// </summary>
    /// <param name="throwOwnerNotFound">Whether to simulate a missing world <see cref="GameConfiguration"/> owner.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task PluginWriteOperationsWritesSharedPlugInInWorldFreeSharedModeAsync(bool throwOwnerNotFound)
    {
        var shared = new InMemorySharedPlugInSettingsStore();
        using var scope = SharedPlugInSettingsRegistry.UseTemporarily(shared);

        var persistence = new InMemoryPersistenceContextProvider();
        var dataSource = new Mock<IDataSource<GameConfiguration>>();
        if (throwOwnerNotFound)
        {
            dataSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
                .ThrowsAsync(new OwnerNotFoundException(typeof(GameConfiguration), Guid.Empty));
        }
        else
        {
            using var setup = persistence.CreateNewContext();
            var emptyConfig = setup.CreateNew<GameConfiguration>();
            await setup.SaveChangesAsync().ConfigureAwait(false);
            dataSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(emptyConfig);
        }

        var writes = CreateWriteOperations(persistence, dataSource.Object, HnmoHostMode.Shared);
        var updated = new GameNameConfiguration { Name = "WorldFree MU" };
        var holder = new PlugInConfiguration();
        holder.SetConfiguration(updated, null);
        var json = holder.CustomConfiguration ?? "{}";

        var preview = await writes.ReplaceFromPanelAsync(typeof(GameNamePlugIn).GUID, updated, json, false, null, default).ConfigureAwait(false);
        await writes.ReplaceFromPanelAsync(typeof(GameNamePlugIn).GUID, updated, json, true, preview["confirmationToken"]!.GetValue<string>(), default).ConfigureAwait(false);

        var stored = await shared.GetAsync(typeof(GameNamePlugIn).GUID).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(stored, Is.Not.Null);
            Assert.That(stored!.IsActive, Is.True);
            Assert.That(stored.CustomConfiguration, Does.Contain("WorldFree MU"));
        });
    }

    /// <summary>
    /// Verifies <see cref="PluginWriteOperations"/> rejects shared plug-in writes in <see cref="HnmoHostMode.Realm"/>
    /// with <see cref="AdminOperationErrorKind.Forbidden"/> while still allowing per-realm plug-in writes.
    /// </summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task PluginWriteOperationsRejectsSharedWritesInRealmModeAsync()
    {
        var shared = new InMemorySharedPlugInSettingsStore();
        using var scope = SharedPlugInSettingsRegistry.UseTemporarily(shared);

        var persistence = new InMemoryPersistenceContextProvider();
        GameConfiguration gameConfig;
        PlugInConfiguration sharedLocalRow;
        PlugInConfiguration realmLocalRow;
        using (var setup = persistence.CreateNewContext())
        {
            gameConfig = setup.CreateNew<GameConfiguration>();
            sharedLocalRow = setup.CreateNew<PlugInConfiguration>();
            sharedLocalRow.TypeId = typeof(GameNamePlugIn).GUID;
            sharedLocalRow.IsActive = true;
            gameConfig.PlugInConfigurations.Add(sharedLocalRow);

            realmLocalRow = setup.CreateNew<PlugInConfiguration>();
            realmLocalRow.TypeId = typeof(MarketPlugIn).GUID;
            realmLocalRow.IsActive = false;
            gameConfig.PlugInConfigurations.Add(realmLocalRow);
            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        var dataSource = new Mock<IDataSource<GameConfiguration>>();
        dataSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(gameConfig);
        var writes = CreateWriteOperations(persistence, dataSource.Object, HnmoHostMode.Realm);

        var ex = Assert.ThrowsAsync<AdminOperationException>(async () =>
            await writes.SetActiveAsync(typeof(GameNamePlugIn).GUID, false, false, null, default).ConfigureAwait(false));
        Assert.Multiple(() =>
        {
            Assert.That(ex!.Kind, Is.EqualTo(AdminOperationErrorKind.Forbidden));
            Assert.That(sharedLocalRow.IsActive, Is.True);
        });
        Assert.That(await shared.GetAsync(typeof(GameNamePlugIn).GUID).ConfigureAwait(false), Is.Null);

        var realmPreview = await writes.SetActiveAsync(typeof(MarketPlugIn).GUID, true, false, null, default).ConfigureAwait(false);
        await writes.SetActiveAsync(typeof(MarketPlugIn).GUID, true, true, realmPreview["confirmationToken"]!.GetValue<string>(), default).ConfigureAwait(false);
        Assert.That(realmLocalRow.IsActive, Is.True);
    }

    /// <summary>
    /// Verifies <see cref="GameNameController"/> reads from <see cref="ISharedPlugInSettingsStore"/> before local rows.
    /// </summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task GameNameControllerPrefersSharedStoreAsync()
    {
        var shared = new InMemorySharedPlugInSettingsStore();
        using var scope = SharedPlugInSettingsRegistry.UseTemporarily(shared);

        var persistence = new InMemoryPersistenceContextProvider();
        await SaveLocalAsync(persistence, typeof(GameNamePlugIn).GUID, true, JsonSerializer.Serialize(new GameNameConfiguration { Name = "Local Name" })).ConfigureAwait(false);
        await shared.UpsertAsync(new SharedPlugInSettingRecord(
            typeof(GameNamePlugIn).GUID,
            true,
            JsonSerializer.Serialize(new GameNameConfiguration { Name = "Shared Name", DiscordLink = "https://discord.gg/shared" }),
            DateTime.UtcNow)).ConfigureAwait(false);

        var controller = new GameNameController(persistence)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };
        var result = await controller.GetGameNameAsync().ConfigureAwait(false) as JsonResult;
        var payload = JsonSerializer.SerializeToElement(result!.Value);
        Assert.Multiple(() =>
        {
            Assert.That(payload.GetProperty("name").GetString(), Is.EqualTo("Shared Name"));
            Assert.That(payload.GetProperty("links").GetProperty("discord").GetString(), Is.EqualTo("https://discord.gg/shared"));
        });
    }

    /// <summary>
    /// Verifies <see cref="NewsAdminOperations.LoadAsync"/> reads from <see cref="ISharedPlugInSettingsStore"/> before local rows.
    /// </summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task NewsAdminOperationsPrefersSharedStoreAsync()
    {
        var shared = new InMemorySharedPlugInSettingsStore();
        using var scope = SharedPlugInSettingsRegistry.UseTemporarily(shared);

        var persistence = new InMemoryPersistenceContextProvider();
        await SaveLocalAsync(persistence, typeof(NewsPlugIn).GUID, true, JsonSerializer.Serialize(new NewsConfiguration { MaxVisiblePosts = 5 })).ConfigureAwait(false);
        await shared.UpsertAsync(new SharedPlugInSettingRecord(
            typeof(NewsPlugIn).GUID,
            false,
            JsonSerializer.Serialize(new NewsConfiguration { MaxVisiblePosts = 42 }),
            DateTime.UtcNow)).ConfigureAwait(false);

        var servers = new Mock<IServerProvider>();
        servers.SetupGet(s => s.Servers).Returns([]);
        var operations = new NewsAdminOperations(persistence, servers.Object, AdminOperationTestServices.CreateExecutor());

        var loaded = await operations.LoadAsync(default).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(loaded.IsActive, Is.False);
            Assert.That(loaded.Configuration.MaxVisiblePosts, Is.EqualTo(42));
        });
    }

    /// <summary>
    /// Verifies <see cref="VipAdminOperations"/> reads <see cref="VipPlugIn"/> and <see cref="ActivityLogPlugIn"/>
    /// from <see cref="ISharedPlugInSettingsStore"/> before local rows.
    /// </summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task VipAdminOperationsAndActivityLogPreferSharedStoreAsync()
    {
        var shared = new InMemorySharedPlugInSettingsStore();
        using var scope = SharedPlugInSettingsRegistry.UseTemporarily(shared);

        var persistence = new InMemoryPersistenceContextProvider();
        GameConfiguration gameConfig;
        using (var setup = persistence.CreateNewContext())
        {
            gameConfig = setup.CreateNew<GameConfiguration>();
            var vipRow = setup.CreateNew<PlugInConfiguration>();
            vipRow.TypeId = typeof(VipPlugIn).GUID;
            vipRow.IsActive = true;
            vipRow.CustomConfiguration = JsonSerializer.Serialize(new VipConfiguration { Enabled = false });
            var logRow = setup.CreateNew<PlugInConfiguration>();
            logRow.TypeId = typeof(ActivityLogPlugIn).GUID;
            logRow.IsActive = true;
            logRow.CustomConfiguration = JsonSerializer.Serialize(new ActivityLogConfiguration { RetentionDays = 7 });
            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        await shared.UpsertAsync(new SharedPlugInSettingRecord(
            typeof(VipPlugIn).GUID,
            false,
            JsonSerializer.Serialize(new VipConfiguration { Enabled = true }),
            DateTime.UtcNow)).ConfigureAwait(false);
        await shared.UpsertAsync(new SharedPlugInSettingRecord(
            typeof(ActivityLogPlugIn).GUID,
            true,
            JsonSerializer.Serialize(new ActivityLogConfiguration { RetentionDays = 90 }),
            DateTime.UtcNow)).ConfigureAwait(false);

        var configurations = new Mock<IDataSource<GameConfiguration>>();
        configurations.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(gameConfig);
        var vipOps = new VipAdminOperations(
            persistence,
            configurations.Object,
            Mock.Of<ILoginServer>(),
            AdminOperationTestServices.CreateExecutor(),
            new AdminChangeConfirmation(TimeProvider.System),
            new AdminWriteSettings { ReadOnly = false },
            NullLogger<VipAdminOperations>.Instance,
            TimeProvider.System,
            VipStateStore.CreateInMemory(),
            _ => { });

        var snapshot = await vipOps.ReadAsync(null, default).ConfigureAwait(false);
        var activityStored = await SharedPlugInSettingsAccess.ReadStoredAsync<ActivityLogConfiguration>(persistence, typeof(ActivityLogPlugIn), null, default).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(snapshot.IsActive, Is.False);
            Assert.That(snapshot.Configuration.Enabled, Is.True);
            Assert.That(activityStored.Exists, Is.True);
            Assert.That(activityStored.Settings!.RetentionDays, Is.EqualTo(90));
        });
    }

    /// <summary>
    /// Verifies <see cref="AdminHostBranding.ResolveHostNameAsync"/> skips its local-context pre-probe when
    /// <see cref="SharedPlugInSettingsRegistry.Current"/> is set and reads the shared store first.
    /// </summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task AdminHostBrandingSkipsLocalPreProbeAndPrefersSharedStoreAsync()
    {
        var shared = new InMemorySharedPlugInSettingsStore();
        using var scope = SharedPlugInSettingsRegistry.UseTemporarily(shared);
        AdminHostBranding.Invalidate();

        await shared.UpsertAsync(new SharedPlugInSettingRecord(
            typeof(GameNamePlugIn).GUID,
            true,
            JsonSerializer.Serialize(new GameNameConfiguration { Name = "Shared Brand MU" }),
            DateTime.UtcNow)).ConfigureAwait(false);

        var persistence = new Mock<IPersistenceContextProvider>();
        persistence.Setup(p => p.CreateNewTypedContext(It.IsAny<Type>(), It.IsAny<bool>(), It.IsAny<GameConfiguration?>()))
            .Returns((IContext)null!);

        var services = new ServiceCollection();
        services.AddSingleton(persistence.Object);
        using var provider = services.BuildServiceProvider();

        var resolved = await AdminHostBranding.ResolveHostNameAsync(provider).ConfigureAwait(false);
        Assert.That(resolved, Is.EqualTo("Shared Brand MU"));
        persistence.Verify(p => p.CreateNewTypedContext(It.IsAny<Type>(), It.IsAny<bool>(), It.IsAny<GameConfiguration?>()), Times.Never);
    }

    /// <summary>
    /// Verifies <see cref="PlugInController"/> reflects shared active state without mutating the tracked local entity.
    /// </summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task PlugInControllerPrefersSharedStoreWithoutMutatingLocalEntityAsync()
    {
        var shared = new InMemorySharedPlugInSettingsStore();
        using var scope = SharedPlugInSettingsRegistry.UseTemporarily(shared);

        var persistence = new InMemoryPersistenceContextProvider();
        GameConfiguration gameConfig;
        PlugInConfiguration localRow;
        using (var setup = persistence.CreateNewContext())
        {
            gameConfig = setup.CreateNew<GameConfiguration>();
            localRow = setup.CreateNew<PlugInConfiguration>();
            localRow.TypeId = typeof(GameNamePlugIn).GUID;
            localRow.IsActive = true;
            gameConfig.PlugInConfigurations.Add(localRow);
            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        await shared.UpsertAsync(new SharedPlugInSettingRecord(typeof(GameNamePlugIn).GUID, false, null, DateTime.UtcNow)).ConfigureAwait(false);

        var dataSource = new Mock<IDataSource<GameConfiguration>>();
        dataSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(gameConfig);
        var writes = CreateWriteOperations(persistence, dataSource.Object, HnmoHostMode.Shared);
        var controller = new PlugInController(dataSource.Object, Mock.Of<IModalService>(), persistence, writes, Mock.Of<IToastService>());

        var list = await controller.GetAsync(0, 50).ConfigureAwait(false);
        var item = await controller.GetByIdAsync(localRow.GetId()).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(list.Single(x => x.TypeId == typeof(GameNamePlugIn).GUID).IsActive, Is.False);
            Assert.That(item, Is.Not.Null);
            Assert.That(item!.IsActive, Is.False);
            Assert.That(localRow.IsActive, Is.True);
        });
        Assert.That((await controller.GetByIdAsync(typeof(GameNamePlugIn).GUID).ConfigureAwait(false))?.Id, Is.EqualTo(localRow.GetId()), "links of other pages name the plug-in");
    }

    /// <summary>
    /// Verifies <see cref="SharedPlugInSettingsAccess.EnsureWriteAllowed"/> rejects writes on split-DB realms even without <see cref="HnmoHostMode.Realm"/>,
    /// while permitting <see cref="HnmoHostMode.Shared"/>.
    /// </summary>
    [Test]
    public void EnsureWriteAllowedBlocksSplitRealmEvenWhenHostModeIsAllInOne()
    {
        var sharedId = typeof(GameNamePlugIn).GUID;
        Assert.Multiple(() =>
        {
            var ex = Assert.Throws<AdminOperationException>(() =>
                SharedPlugInSettingsAccess.EnsureWriteAllowed(sharedId, HnmoHostMode.AllInOne, usesSeparateSharedDatabaseOverride: true));
            Assert.That(ex!.Kind, Is.EqualTo(AdminOperationErrorKind.Forbidden));

            Assert.DoesNotThrow(() =>
                SharedPlugInSettingsAccess.EnsureWriteAllowed(sharedId, HnmoHostMode.Shared, usesSeparateSharedDatabaseOverride: true));
            Assert.DoesNotThrow(() =>
                SharedPlugInSettingsAccess.EnsureWriteAllowed(sharedId, HnmoHostMode.AllInOne, usesSeparateSharedDatabaseOverride: false));
        });
    }

    /// <summary>
    /// Without a Shared Host there is no other panel: each season saves its settings itself, as before the split. Season 9, the
    /// Arena and Classic have a database of their own then too, which must not refuse them. A program reads its season once,
    /// so this checks the season of the test run; set <c>HNMO_SEASON</c> before it for another one.
    /// </summary>
    [Test]
    [NonParallelizable]
    public void ASeasonSavesItsSettingsWithoutASharedHost()
    {
        var split = Environment.GetEnvironmentVariable(HnmoSeasonInstance.SplitSeasonSixDatabaseEnvVar);
        try
        {
            Environment.SetEnvironmentVariable(HnmoSeasonInstance.SplitSeasonSixDatabaseEnvVar, null);
            Assert.DoesNotThrow(() => SharedPlugInSettingsAccess.EnsureWriteAllowed(typeof(GameNamePlugIn).GUID, HnmoHostMode.AllInOne));

            Environment.SetEnvironmentVariable(HnmoSeasonInstance.SplitSeasonSixDatabaseEnvVar, "1");
            Assert.Throws<AdminOperationException>(() => SharedPlugInSettingsAccess.EnsureWriteAllowed(typeof(GameNamePlugIn).GUID, HnmoHostMode.AllInOne));
        }
        finally
        {
            Environment.SetEnvironmentVariable(HnmoSeasonInstance.SplitSeasonSixDatabaseEnvVar, split);
        }
    }

    /// <summary>
    /// Verifies <see cref="SetupWizardBrandAdapter"/> enforces <see cref="SharedPlugInSettingsAccess.EnsureWriteAllowed"/>
    /// and upserts the shared store when saving without an existing local row.
    /// </summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task SetupWizardBrandAdapterEnforcesPolicyAndUpsertsSharedStoreAsync()
    {
        var shared = new InMemorySharedPlugInSettingsStore();
        using var scope = SharedPlugInSettingsRegistry.UseTemporarily(shared);

        var persistence = new InMemoryPersistenceContextProvider();
        GameConfiguration gameConfig;
        using (var setup = persistence.CreateNewContext())
        {
            gameConfig = setup.CreateNew<GameConfiguration>();
            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        var dataSource = new Mock<IDataSource<GameConfiguration>>();
        dataSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(gameConfig);

        var realmAdapter = new SetupWizardBrandAdapter(
            persistence,
            dataSource.Object,
            pluginOperations: null,
            logger: NullLogger<SetupWizardBrandAdapter>.Instance,
            writeSettings: new AdminWriteSettings { HostMode = HnmoHostMode.Realm });
        var realmErrors = await realmAdapter.SaveAsync(new SetupWizardBrandDraft { Name = "Blocked MU" }, isVi: false).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(realmErrors, Is.Not.Empty);
            Assert.That(gameConfig.PlugInConfigurations, Is.Empty);
        });

        var sharedAdapter = new SetupWizardBrandAdapter(
            persistence,
            dataSource.Object,
            pluginOperations: null,
            logger: NullLogger<SetupWizardBrandAdapter>.Instance,
            writeSettings: new AdminWriteSettings { HostMode = HnmoHostMode.Shared });
        var sharedErrors = await sharedAdapter.SaveAsync(new SetupWizardBrandDraft { Name = "Brand Shared MU" }, isVi: false).ConfigureAwait(false);
        var stored = await shared.GetAsync(typeof(GameNamePlugIn).GUID).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(sharedErrors, Is.Empty);
            Assert.That(stored, Is.Not.Null);
            Assert.That(stored!.CustomConfiguration, Does.Contain("Brand Shared MU"));
        });
    }

    /// <summary>
    /// Verifies <see cref="PluginWriteOperations"/> commits local <see cref="PlugInConfiguration"/> before upserting the shared store.
    /// </summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task PluginWriteOperationsCommitsLocalBeforeSharedUpsertAsync()
    {
        var failingShared = new Mock<ISharedPlugInSettingsStore>();
        failingShared.Setup(s => s.GetAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync((SharedPlugInSettingRecord?)null);
        failingShared.Setup(s => s.UpsertAsync(It.IsAny<SharedPlugInSettingRecord>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("shared DB unavailable"));
        using var scope = SharedPlugInSettingsRegistry.UseTemporarily(failingShared.Object);

        var persistence = new InMemoryPersistenceContextProvider();
        GameConfiguration gameConfig;
        PlugInConfiguration localRow;
        using (var setup = persistence.CreateNewContext())
        {
            gameConfig = setup.CreateNew<GameConfiguration>();
            localRow = setup.CreateNew<PlugInConfiguration>();
            localRow.TypeId = typeof(GameNamePlugIn).GUID;
            localRow.IsActive = true;
            gameConfig.PlugInConfigurations.Add(localRow);
            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        var dataSource = new Mock<IDataSource<GameConfiguration>>();
        dataSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(gameConfig);
        var writes = CreateWriteOperations(persistence, dataSource.Object, HnmoHostMode.Shared);
        var preview = await writes.SetActiveAsync(typeof(GameNamePlugIn).GUID, false, false, null, default).ConfigureAwait(false);

        Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await writes.SetActiveAsync(typeof(GameNamePlugIn).GUID, false, true, preview["confirmationToken"]!.GetValue<string>(), default).ConfigureAwait(false));
        Assert.That(localRow.IsActive, Is.False, "Local commit must happen before shared upsert so callers can reconcile cleanly.");
    }

    /// <summary>
    /// Verifies <see cref="SharedPersistenceResolver.Resolve"/> reports <see cref="ISharedPersistenceContextProvider.IsSeparateDatabase"/> as false when wrapping realm persistence.
    /// </summary>
    [Test]
    public void SharedPersistenceResolverAdapterReportsIsSeparateDatabaseFalseForRealmFallback()
    {
        var previous = SharedAccountStore.Current;
        SharedAccountStore.Current = null;
        try
        {
            var realm = new InMemoryPersistenceContextProvider();
            var resolved = SharedPersistenceResolver.Resolve(realm);
            Assert.Multiple(() =>
            {
                Assert.That(resolved.IsSeparateDatabase, Is.False);
                Assert.That(SharedPersistenceResolver.IsSeparateProvider(realm, resolved), Is.False);
            });
        }
        finally
        {
            SharedAccountStore.Current = previous;
        }
    }

    /// <summary>
    /// Verifies <see cref="PlugInController.GetAsync"/> surfaces shared plug-in rows even when no local <see cref="PlugInConfiguration"/> row exists.
    /// </summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task PlugInControllerIncludesSharedRowsMissingLocalEntityAsync()
    {
        var shared = new InMemorySharedPlugInSettingsStore();
        using var scope = SharedPlugInSettingsRegistry.UseTemporarily(shared);

        var persistence = new InMemoryPersistenceContextProvider();
        GameConfiguration gameConfig;
        using (var setup = persistence.CreateNewContext())
        {
            gameConfig = setup.CreateNew<GameConfiguration>();
            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        await shared.UpsertAsync(new SharedPlugInSettingRecord(
            typeof(GameNamePlugIn).GUID,
            true,
            JsonSerializer.Serialize(new GameNameConfiguration { Name = "Synthetic MU" }),
            DateTime.UtcNow)).ConfigureAwait(false);

        var dataSource = new Mock<IDataSource<GameConfiguration>>();
        dataSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(gameConfig);
        var writes = CreateWriteOperations(persistence, dataSource.Object, HnmoHostMode.Shared);
        var controller = new PlugInController(dataSource.Object, Mock.Of<IModalService>(), persistence, writes, Mock.Of<IToastService>());

        var list = await controller.GetAsync(0, 50).ConfigureAwait(false);
        Assert.That(list.Any(x => x.TypeId == typeof(GameNamePlugIn).GUID && x.IsActive), Is.True);
    }

    /// <summary>
    /// Undo and "back to default" work with the settings which count: the shared ones, not an old row of the program's own
    /// database, with and without a world.
    /// </summary>
    /// <param name="hasWorld">Whether the program has a game configuration.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task UndoAndDefaultsWorkWithTheSharedSettingsAsync(bool hasWorld)
    {
        var shared = new InMemorySharedPlugInSettingsStore();
        using var scope = SharedPlugInSettingsRegistry.UseTemporarily(shared);
        var id = typeof(NewsPlugIn).GUID;
        var persistence = new InMemoryPersistenceContextProvider();
        GameConfiguration game;
        using (var setup = persistence.CreateNewContext())
        {
            game = setup.CreateNew<GameConfiguration>();
            var old = setup.CreateNew<PlugInConfiguration>();
            old.TypeId = id;
            old.IsActive = true;
            old.SetConfiguration(new NewsConfiguration { FileName = "old.json" }, null);
            game.PlugInConfigurations.Add(old);
            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        var holder = new PlugInConfiguration();
        holder.SetConfiguration(new NewsConfiguration { FileName = "shared.json" }, null);
        var before = holder.CustomConfiguration!;
        await shared.UpsertAsync(new SharedPlugInSettingRecord(id, true, before, DateTime.UtcNow)).ConfigureAwait(false);

        var source = new Mock<IDataSource<GameConfiguration>>();
        var owner = source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()));
        if (hasWorld)
        {
            owner.ReturnsAsync(game);
        }
        else
        {
            owner.ThrowsAsync(new OwnerNotFoundException(typeof(GameConfiguration), Guid.Empty));
        }

        var history = new PanelSaveHistory();
        var writes = CreateWriteOperations(persistence, source.Object, HnmoHostMode.Shared, history);
        var changed = new NewsConfiguration { FileName = "changed.json" };
        holder.SetConfiguration(changed, null);
        using (history.Begin("news"))
        {
            var preview = await writes.ReplaceFromPanelAsync(id, changed, holder.CustomConfiguration!, false, null, default).ConfigureAwait(false);
            await writes.ReplaceFromPanelAsync(id, changed, holder.CustomConfiguration!, true, preview["confirmationToken"]!.GetValue<string>(), default).ConfigureAwait(false);
        }

        var save = history.LastOf("news");
        Assert.That(save!.Changes.Single().Before.Settings, Is.EqualTo(before));
        foreach (var difference in await writes.CompareWithDefaultsAsync([id], default).ConfigureAwait(false))
        {
            Assert.That(difference.Before.Settings, Is.EqualTo(holder.CustomConfiguration), "compared with settings which don't count");
        }

        await writes.ApplyPanelChangesAsync(save.Changes.Select(c => new PanelPlugInChange(c.PluginId, c.After, c.Before)).ToList(), default).ConfigureAwait(false);
        Assert.That((await shared.GetAsync(id).ConfigureAwait(false))!.CustomConfiguration, Is.EqualTo(before));
    }

    /// <summary>A page compares with the shared settings when it saves, and keeps what somebody else changed there.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task APageSavesIntoTheSharedSettingsAsync()
    {
        var shared = new InMemorySharedPlugInSettingsStore();
        using var scope = SharedPlugInSettingsRegistry.UseTemporarily(shared);
        var id = typeof(GameNamePlugIn).GUID;
        var persistence = new InMemoryPersistenceContextProvider();
        await SaveLocalAsync(persistence, id, true, JsonSerializer.Serialize(new GameNameConfiguration { Name = "Local MU" })).ConfigureAwait(false);
        await shared.UpsertAsync(new SharedPlugInSettingRecord(id, true, JsonSerializer.Serialize(new GameNameConfiguration { Name = "Shared MU" }), DateTime.UtcNow)).ConfigureAwait(false);
        var source = new Mock<IDataSource<GameConfiguration>>();
        source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ThrowsAsync(new OwnerNotFoundException(typeof(GameConfiguration), Guid.Empty));
        var writes = CreateWriteOperations(persistence, source.Object, HnmoHostMode.Shared);

        var (_, isActive, saved) = await PlugInSettings.ReadStoredAsync<GameNameConfiguration>(persistence, typeof(GameNamePlugIn), default).ConfigureAwait(false);
        var edit = PlugInSettingsEdit.Of(typeof(GameNamePlugIn), saved, isActive);
        saved!.Name = "Nova MU";
        Assert.That(await edit.TrySaveAsync(persistence, writes, saved, isActive).ConfigureAwait(false), Is.EqualTo(PlugInSettingsSaveResult.Saved));
        Assert.That((await shared.GetAsync(id).ConfigureAwait(false))!.CustomConfiguration, Does.Contain("Nova MU"));
    }

    private static PluginWriteOperations CreateWriteOperations(
        IPersistenceContextProvider persistence,
        IDataSource<GameConfiguration> dataSource,
        HnmoHostMode hostMode,
        PanelSaveHistory? history = null)
    {
        var manager = new PlugInManager([], NullLoggerFactory.Instance, null, null);
        return new PluginWriteOperations(
            persistence,
            dataSource,
            manager,
            AdminOperationTestServices.CreateExecutor(),
            new AdminChangeConfirmation(TimeProvider.System),
            new AdminWriteSettings { ReadOnly = false, HostMode = hostMode },
            history);
    }

    private static async Task SaveLocalAsync(InMemoryPersistenceContextProvider persistence, Guid typeId, bool isActive, string json)
    {
        using var context = persistence.CreateNewTypedContext(typeof(PlugInConfiguration), false);
        var row = context.CreateNew<PlugInConfiguration>();
        row.TypeId = typeId;
        row.IsActive = isActive;
        row.CustomConfiguration = json;
        await context.SaveChangesAsync().ConfigureAwait(false);
    }
}
