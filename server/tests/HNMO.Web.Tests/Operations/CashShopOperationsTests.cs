// <copyright file="CashShopOperationsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Operations;

using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;
using HNMO.Persistence.InMemory;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Tests.Mcp;
using Moq;

/// <summary>Tests for <see cref="CashShopOperations"/>.</summary>
[TestFixture]
[NonParallelizable]
public sealed class CashShopOperationsTests
{
    private string? _previousSeason;

    /// <summary>Saves environment state before each test.</summary>
    [SetUp]
    public void SetUp() => this._previousSeason = Environment.GetEnvironmentVariable(HnmoSeasonInstance.EnvironmentVariableName);

    /// <summary>Restores host settings and season environment after each test.</summary>
    [TearDown]
    public void TearDown()
    {
        Environment.SetEnvironmentVariable(HnmoSeasonInstance.EnvironmentVariableName, this._previousSeason);
        K3TestHostSetup.UseHost(K3TestHostSetup.HostLogin);
    }

    /// <summary>
    /// Invalid grant inputs (<c>amount == 0</c>, null/whitespace/&gt;100 <c>reference</c>, or &gt;200 <c>reason</c>)
    /// must fail validation before calling <see cref="AdminGiftAuthority.AuthorizeAsync(AdminActor, string?, long, long, CancellationToken)"/>,
    /// so a delegated admin's daily coin quota is never burned.
    /// </summary>
    /// <param name="season">The season instance key.</param>
    /// <returns>The test task.</returns>
    [TestCase(HnmoSeasonInstance.SeasonSix)]
    [TestCase(HnmoSeasonInstance.SeasonNine)]
    [TestCase(HnmoSeasonInstance.Arena)]
    [TestCase(HnmoSeasonInstance.Classic)]
    public async Task GrantAsync_InvalidInputsDoNotBurnDelegateQuotaAsync(string season)
    {
        Environment.SetEnvironmentVariable(HnmoSeasonInstance.EnvironmentVariableName, season);
        AdminGiftAuthorityService.SaveHostSettings(new HostSettings
        {
            HostLoginName = "owner",
            HostAdminUserId = "owner-id",
            GiftDelegates =
            [
                new GiftDelegateRule
                {
                    LoginName = "gm1",
                    DailyCoinLimit = 500,
                    GrantedBy = "owner",
                    GrantedAtUtc = DateTimeOffset.UtcNow,
                },
            ],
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
            var account = players.CreateNew<Account>();
            account.LoginName = "player1";
            await players.SaveChangesAsync().ConfigureAwait(false);
        }

        var configSource = new Mock<IDataSource<GameConfiguration>>();
        configSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(config);
        var audit = new InMemoryAdminAuditRepository();
        var gmActor = new AdminActor("gm1-id", "gm1", "panel", [AdminRoles.Administrator, AdminRoles.CashShop]);
        var executor = AdminOperationTestServices.CreateExecutor(audit: audit, actor: () => gmActor);
        var shared = season == HnmoSeasonInstance.SeasonSix ? null : new SharedProvider(provider);
        var operations = new CashShopOperations(new CashShopCoinService(provider, configSource.Object, shared), executor);

        (int Amount, string Reason, string? Reference)[] invalidCases =
        [
            (0, "Valid compensation reason", "ref-zero"),
            (500, "Valid compensation reason", null),
            (500, "Valid compensation reason", "   "),
            (500, "Valid compensation reason", new string('r', 101)),
            (500, new string('x', 201), "ref-long-reason"),
        ];

        foreach (var (amount, reason, reference) in invalidCases)
        {
            var ex = Assert.ThrowsAsync<AdminOperationException>(async () =>
                await operations.GrantAsync("player1", CashShopCoinType.WCoinC, amount, reason, reference!, CancellationToken.None).ConfigureAwait(false));
            Assert.That(ex!.Kind, Is.EqualTo(AdminOperationErrorKind.InvalidInput));
        }

        var auditEntries = (await audit.ReadAsync(0, 50).ConfigureAwait(false)).Items;
        Assert.That(auditEntries.Where(e => e.Operation == AdminGiftAuthorityService.ReservationOperation), Is.Empty);

        // Full 500-coin daily quota remains untouched for a valid grant.
        var result = await operations.GrantAsync("player1", CashShopCoinType.WCoinC, 500, "Valid compensation reason", "ref-valid-500", CancellationToken.None).ConfigureAwait(false);
        Assert.That(result["status"]?.GetValue<string>(), Is.EqualTo("Created"));
    }

    private sealed class SharedProvider(InMemoryPersistenceContextProvider inner) : ISharedPersistenceContextProvider
    {
        public IHnmoPlayerStateRowBackend RowBackend { get; } = new InMemoryHnmoPlayerStateRowBackend();

        public IPlayerContext CreateNewPlayerContext(GameConfiguration gameConfiguration) => inner.CreateNewPlayerContext(gameConfiguration);
    }
}
