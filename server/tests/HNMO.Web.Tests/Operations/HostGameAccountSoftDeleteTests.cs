// <copyright file="HostGameAccountSoftDeleteTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Operations;

using System.Globalization;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.Tests.Mcp;
using Moq;

/// <summary>
/// Tests that <see cref="AccountWriteOperations.SoftDeleteAccountsAsync"/> refuses soft-deleting host game accounts
/// with a bilingual EN/VI error across all seasons.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class HostGameAccountSoftDeleteTests
{
    private CultureInfo _previousUiCulture = null!;
    private string? _previousSeason;

    /// <summary>Captures UI culture and season environment before each test.</summary>
    [SetUp]
    public void SetUp()
    {
        this._previousUiCulture = CultureInfo.CurrentUICulture;
        this._previousSeason = Environment.GetEnvironmentVariable(HnmoSeasonInstance.EnvironmentVariableName);
    }

    /// <summary>Restores culture, season, host settings, and deletion store after each test.</summary>
    [TearDown]
    public void TearDown()
    {
        CultureInfo.CurrentUICulture = this._previousUiCulture;
        Environment.SetEnvironmentVariable(HnmoSeasonInstance.EnvironmentVariableName, this._previousSeason);
        K3TestHostSetup.UseHost(K3TestHostSetup.HostLogin);
        AccountDeletionStore.Remove("hostgm");
        AccountDeletionStore.Remove("alice");
    }

    /// <summary>
    /// Soft-deleting a host game account (alone or mixed into a batch) is refused in both EN and VI across all four
    /// seasons without modifying any account in the batch.
    /// </summary>
    /// <param name="season">The season instance key.</param>
    /// <param name="culture">The UI culture.</param>
    /// <returns>The test task.</returns>
    [TestCase(HnmoSeasonInstance.SeasonSix, "en")]
    [TestCase(HnmoSeasonInstance.SeasonNine, "vi")]
    [TestCase(HnmoSeasonInstance.Arena, "en")]
    [TestCase(HnmoSeasonInstance.Classic, "vi")]
    public async Task SoftDeleteAccountsAsync_RefusesHostGameAccountWithBilingualErrorAsync(string season, string culture)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        Environment.SetEnvironmentVariable(HnmoSeasonInstance.EnvironmentVariableName, season);
        AdminGiftAuthorityService.SaveHostSettings(new HostSettings
        {
            HostLoginName = K3TestHostSetup.HostLogin,
            HostAdminUserId = K3TestHostSetup.HostId,
            HostGameAccounts = ["hostgm"],
        });

        var provider = new InMemoryPersistenceContextProvider();
        GameConfiguration config;
        using (var setup = provider.CreateNewContext())
        {
            config = setup.CreateNew<GameConfiguration>();
            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        using (var players = provider.CreateNewPlayerContext(config))
        {
            var hostAcc = players.CreateNew<Account>();
            hostAcc.LoginName = "hostgm";
            hostAcc.State = AccountState.Normal;
            var normalAcc = players.CreateNew<Account>();
            normalAcc.LoginName = "alice";
            normalAcc.State = AccountState.Normal;
            await players.SaveChangesAsync().ConfigureAwait(false);
        }

        var configSource = new Mock<IDataSource<GameConfiguration>>();
        configSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(config);
        var login = new Mock<ILoginServer>();
        login.Setup(l => l.GetSnapshotAsync()).ReturnsAsync(new Dictionary<string, byte>());
        var shared = season == HnmoSeasonInstance.SeasonSix ? null : new SharedProvider(provider);
        var ops = new AccountWriteOperations(provider, configSource.Object, login.Object, AdminOperationTestServices.CreateExecutor(), shared);

        var ex = Assert.ThrowsAsync<AdminOperationException>(async () =>
            await ops.SoftDeleteAccountsAsync(["alice", "HOSTGM"], "cleanup", "admin", CancellationToken.None).ConfigureAwait(false));
        Assert.That(ex!.Kind, Is.EqualTo(AdminOperationErrorKind.InvalidInput));
        Assert.That(
            ex.Message,
            culture == "vi"
                ? Does.Contain("tài khoản game của chủ server")
                : Does.Contain("Host game account").And.Contain("cannot be soft-deleted"));

        using (var check = provider.CreateNewPlayerContext(config))
        {
            Assert.That((await check.GetAccountByLoginNameAsync("hostgm").ConfigureAwait(false))!.State, Is.EqualTo(AccountState.Normal));
            Assert.That((await check.GetAccountByLoginNameAsync("alice").ConfigureAwait(false))!.State, Is.EqualTo(AccountState.Normal));
        }

        Assert.That(AccountDeletionStore.FindByLogin("hostgm"), Is.Null);
        Assert.That(AccountDeletionStore.FindByLogin("alice"), Is.Null);

        // Positive control: a non-host account can still be soft-deleted.
        await ops.SoftDeleteAccountsAsync(["alice"], "cleanup", "admin", CancellationToken.None).ConfigureAwait(false);
        Assert.That(AccountDeletionStore.FindByLogin("alice"), Is.Not.Null);
    }

    private sealed class SharedProvider(InMemoryPersistenceContextProvider inner) : ISharedPersistenceContextProvider
    {
        public IHnmoPlayerStateRowBackend RowBackend { get; } = new InMemoryHnmoPlayerStateRowBackend();

        public IPlayerContext CreateNewPlayerContext(GameConfiguration gameConfiguration) => inner.CreateNewPlayerContext(gameConfiguration);
    }
}
