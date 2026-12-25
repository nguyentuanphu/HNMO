// <copyright file="SplitSeasonSixCutoverTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;
using HNMO.Persistence.EntityFramework;
using HNMO.Persistence.EntityFramework.Model;
using HNMO.Web.AdminPanel.Operations;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>
/// Focused tests for AN-2: <c>UsesSeparateSharedDatabase()</c> purge gating and world-free
/// <see cref="AccountRepository"/> lookup when <see cref="EntityDataContext.CurrentGameConfiguration"/> is <see langword="null"/>.
/// </summary>
[TestFixture]
public class SplitSeasonSixCutoverTests
{
    /// <summary>
    /// Verifies <see cref="AccountRepository.GetByIdAsync"/> skips <see cref="ICacheAwareRepositoryProvider.EnsureCachesForCurrentGameConfiguration"/>
    /// when <see cref="EntityDataContext.CurrentGameConfiguration"/> is <see langword="null"/> (standalone Shared Host mode).
    /// </summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task AccountRepositoryGetByIdSkipsCacheWarmupWhenConfigurationIsNullAsync()
    {
        var accountId = Guid.NewGuid();
        var account = new Account { Id = accountId, LoginName = "shareduser", PasswordHash = "hash" };
        using var dbContext = new AccountContext
        {
            ConnectionStringOverride = "Host=127.0.0.1;Port=5432;Database=hnmo_test;Username=postgres;Password=pass",
            CurrentGameConfiguration = null,
        };
        dbContext.Attach(account);

        var stack = new ContextStack();
        var provider = new FakeCacheAwareRepositoryProvider(stack);

        using var efContext = new CachingEntityFrameworkContext(
            dbContext,
            provider,
            isOwner: false,
            changeListener: null,
            logger: NullLogger<CachingEntityFrameworkContext>.Instance);
        using var scope = stack.UseContext(efContext);

        var repository = new AccountRepository(provider, NullLoggerFactory.Instance);
        var loaded = await repository.GetByIdAsync(accountId, CancellationToken.None).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(loaded, Is.SameAs(account));
            Assert.That(provider.EnsureCachesCalled, Is.EqualTo(0));
        });
    }

    private sealed class FakeCacheAwareRepositoryProvider(IContextStack contextStack) : IContextAwareRepositoryProvider, ICacheAwareRepositoryProvider
    {
        public int EnsureCachesCalled { get; private set; }

        public IContextStack ContextStack => contextStack;

        public IRepository? GetRepository(Type objectType) => null;

        public IRepository<T>? GetRepository<T>()
            where T : class => null;

        public TRepository? GetRepository<T, TRepository>()
            where T : class
            where TRepository : IRepository => default;

        public void EnsureCachesForCurrentGameConfiguration()
        {
            this.EnsureCachesCalled++;
            throw new InvalidOperationException("There is no current configuration.");
        }

        public void ResetCache()
        {
        }

        public ValueTask UpdateCachedInstanceAsync(object changedInstance) => ValueTask.CompletedTask;
    }

    /// <summary>
    /// Verifies <see cref="AccountWriteOperations"/> blocks permanent account purge when split Season 6.3
    /// or standalone Shared Host mode is active, and passes the topology gate in legacy all-in-one S6 mode.
    /// </summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task PurgeGateBlocksSplitSeasonSixAndStandaloneSharedHostAsync()
    {
        var previousSeason = Environment.GetEnvironmentVariable(HnmoSeasonInstance.EnvironmentVariableName);
        var previousSplit = Environment.GetEnvironmentVariable(HnmoSeasonInstance.SplitSeasonSixDatabaseEnvVar);
        var previousHostMode = Environment.GetEnvironmentVariable(HnmoHostModeParser.EnvironmentVariableName);
        try
        {
            var ops = CreateAccountWriteOperations();

            Environment.SetEnvironmentVariable(HnmoSeasonInstance.EnvironmentVariableName, HnmoSeasonInstance.SeasonSix);
            Environment.SetEnvironmentVariable(HnmoSeasonInstance.SplitSeasonSixDatabaseEnvVar, "1");
            Environment.SetEnvironmentVariable(HnmoHostModeParser.EnvironmentVariableName, "realm");

            var splitEx = Assert.ThrowsAsync<AdminOperationException>(async () =>
                await ops.PermanentlyDeleteAccountAsync("alice", CancellationToken.None).ConfigureAwait(false));
            var splitBatchEx = Assert.ThrowsAsync<AdminOperationException>(async () =>
                await ops.PurgeExpiredDeletedAccountsAsync(CancellationToken.None).ConfigureAwait(false));

            Environment.SetEnvironmentVariable(HnmoSeasonInstance.SplitSeasonSixDatabaseEnvVar, "0");
            Environment.SetEnvironmentVariable(HnmoHostModeParser.EnvironmentVariableName, "shared");

            var sharedEx = Assert.ThrowsAsync<AdminOperationException>(async () =>
                await ops.PermanentlyDeleteAccountAsync("alice", CancellationToken.None).ConfigureAwait(false));

            Environment.SetEnvironmentVariable(HnmoHostModeParser.EnvironmentVariableName, "allinone");
            var legacyEx = Assert.ThrowsAsync<AdminOperationException>(async () =>
                await ops.PermanentlyDeleteAccountAsync("nope999", CancellationToken.None).ConfigureAwait(false));

            Assert.Multiple(() =>
            {
                Assert.That(splitEx!.Message, Does.Contain("split Season 6.3 database"));
                Assert.That(splitBatchEx!.Message, Does.Contain("standalone Shared Host"));
                Assert.That(sharedEx!.Message, Does.Contain("standalone Shared Host"));
                Assert.That(legacyEx!.Message, Does.Contain("must be soft-deleted"));
                Assert.That(HnmoSeasonInstance.IsStandaloneSharedHostEnabled(new HostSettings { StandaloneSharedHostMode = true }, "allinone"), Is.True);
            });
        }
        finally
        {
            Environment.SetEnvironmentVariable(HnmoSeasonInstance.EnvironmentVariableName, previousSeason);
            Environment.SetEnvironmentVariable(HnmoSeasonInstance.SplitSeasonSixDatabaseEnvVar, previousSplit);
            Environment.SetEnvironmentVariable(HnmoHostModeParser.EnvironmentVariableName, previousHostMode);
        }
    }

    private static AccountWriteOperations CreateAccountWriteOperations()
    {
        var login = new Mock<ILoginServer>();
        login.Setup(l => l.GetSnapshotAsync()).ReturnsAsync(new Dictionary<string, byte>());
        var caller = new Mock<IAdminOperationContext>();
        caller.Setup(c => c.GetActorAsync(It.IsAny<CancellationToken>()))
            .Returns(() => ValueTask.FromResult(new AdminActor("test-admin-id", "tester", "panel", [AdminRoles.Administrator])));
        var executor = new AdminOperationExecutor(
            caller.Object,
            Mock.Of<IAdminAuditRepository>(),
            new AdminWriteSettings { ReadOnly = false },
            NullLogger<AdminOperationExecutor>.Instance,
            new AdminAuditSettings());
        return new AccountWriteOperations(null, null, login.Object, executor, null);
    }
}
