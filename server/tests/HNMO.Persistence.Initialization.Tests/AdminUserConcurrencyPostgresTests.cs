// <copyright file="AdminUserConcurrencyPostgresTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using HNMO.Persistence.AdminAuth;
using HNMO.Persistence.EntityFramework;
using HNMO.Persistence.EntityFramework.AdminAuth;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// Real PostgreSQL concurrency tests for <see cref="AdminUserRepository.TrySetRoleAsync"/> and
/// <see cref="AdminUserRepository.TryDeleteAsync"/>: when two active Administrators remain and
/// two concurrent requests try to demote or delete them, only one may succeed.
/// </summary>
[TestFixture]
[NonParallelizable]
internal class AdminUserConcurrencyPostgresTests
{
    private AdminUserRepository _repository = null!;

    /// <summary>Ensures PostgreSQL database and admin schema exist when <c>HNMO_TEST_POSTGRES=1</c>.</summary>
    /// <returns>A task.</returns>
    [OneTimeSetUp]
    public async Task CreateDatabaseAsync()
    {
        if (Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES") != "1")
        {
            Assert.Ignore("Needs a PostgreSQL database; set HNMO_TEST_POSTGRES=1.");
        }

        HNMO.PlugIns.JsonConverterRegistry.RegisterConverter(new HNMO.Persistence.EntityFramework.Json.BinaryAsHexJsonConverter());
        var recreate = new PersistenceContextProvider(new NullLoggerFactory(), null);
        using (await recreate.ReCreateDatabaseAsync().ConfigureAwait(false))
        {
        }

        this._repository = new AdminUserRepository(new SetupService(recreate, new HNMO.PlugIns.PlugInManager(null, NullLoggerFactory.Instance, null, null)), NullLogger<AdminUserRepository>.Instance);
        await this._repository.EnsureStorageAsync().ConfigureAwait(false);
    }

    /// <summary>Clears admin users before each test.</summary>
    /// <returns>A task.</returns>
    [SetUp]
    public async Task ResetUsersAsync()
    {
        var existing = await this._repository.GetAllAsync().ConfigureAwait(false);
        foreach (var user in existing)
        {
            await this._repository.DeleteAsync(user).ConfigureAwait(false);
        }
    }

    /// <summary>Concurrent demotions of the last two Administrators allow only one to succeed.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ConcurrentDemotesPreserveLastAdministratorAsync()
    {
        var a1 = new AdminUser { Id = Guid.NewGuid(), LoginName = "pgadmin1", NormalizedLoginName = "PGADMIN1", Roles = AdminRoles.Administrator, SecurityStamp = "s1", PasswordHash = "x" };
        var a2 = new AdminUser { Id = Guid.NewGuid(), LoginName = "pgadmin2", NormalizedLoginName = "PGADMIN2", Roles = AdminRoles.Administrator, SecurityStamp = "s2", PasswordHash = "x" };
        await this._repository.AddAsync(a1).ConfigureAwait(false);
        await this._repository.AddAsync(a2).ConfigureAwait(false);

        var t1 = this._repository.TrySetRoleAsync(a1.Id, AdminRoles.Viewer).AsTask();
        var t2 = this._repository.TrySetRoleAsync(a2.Id, AdminRoles.Viewer).AsTask();
        var results = await Task.WhenAll(t1, t2).ConfigureAwait(false);

        Assert.That(results.Count(r => r == AdminUserMutationResult.Succeeded), Is.EqualTo(1));
        Assert.That(results.Count(r => r == AdminUserMutationResult.LastAdministrator), Is.EqualTo(1));
    }

    /// <summary>Concurrent deletions of the last two Administrators allow only one to succeed.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ConcurrentDeletesPreserveLastAdministratorAsync()
    {
        var a1 = new AdminUser { Id = Guid.NewGuid(), LoginName = "pgdel1", NormalizedLoginName = "PGDEL1", Roles = AdminRoles.Administrator, SecurityStamp = "s1", PasswordHash = "x" };
        var a2 = new AdminUser { Id = Guid.NewGuid(), LoginName = "pgdel2", NormalizedLoginName = "PGDEL2", Roles = AdminRoles.Administrator, SecurityStamp = "s2", PasswordHash = "x" };
        await this._repository.AddAsync(a1).ConfigureAwait(false);
        await this._repository.AddAsync(a2).ConfigureAwait(false);

        var t1 = this._repository.TryDeleteAsync(a1.Id, actingUserId: null).AsTask();
        var t2 = this._repository.TryDeleteAsync(a2.Id, actingUserId: null).AsTask();
        var results = await Task.WhenAll(t1, t2).ConfigureAwait(false);

        Assert.That(results.Count(r => r == AdminUserMutationResult.Succeeded), Is.EqualTo(1));
        Assert.That(results.Count(r => r == AdminUserMutationResult.LastAdministrator), Is.EqualTo(1));
    }
}
