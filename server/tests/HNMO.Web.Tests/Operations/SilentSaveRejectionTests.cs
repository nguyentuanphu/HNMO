// <copyright file="SilentSaveRejectionTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Operations;

using System.IO;
using System.Reflection;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns.Escrow;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.Shared.Services;
using HNMO.Web.Tests.Mcp;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>
/// Verifies that admin operations fail loudly with <see cref="AdminOperationException"/> instead of
/// reporting success when <see cref="IContext.SaveChangesAsync"/> returns <c>false</c>.
/// </summary>
[TestFixture]
public sealed class SilentSaveRejectionTests
{
    /// <summary>
    /// Verifies <see cref="ServerSettingsOperations.SaveAsync"/> throws when <c>SaveChangesAsync</c> returns <c>false</c>.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ServerSettingsSave_WhenSaveReturnsFalse_ThrowsAdminOperationExceptionAsync()
    {
        var inner = new InMemoryPersistenceContextProvider();
        using (var setup = inner.CreateNewContext())
        {
            var gs = setup.CreateNew<GameServerDefinition>();
            gs.ServerID = 1;
            gs.Description = "Test";
            gs.ExperienceRate = 1.0f;
            gs.ServerConfiguration = setup.CreateNew<GameServerConfiguration>();
            gs.ServerConfiguration.MaximumPlayers = 100;
            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        var failingProvider = FailingSavePersistenceProviderProxy.Wrap(inner);
        var executor = AdminOperationTestServices.CreateExecutor();
        var servers = new Mock<IServerProvider>();
        servers.Setup(s => s.Servers).Returns([]);
        var ops = new ServerSettingsOperations(failingProvider, servers.Object, executor);

        var ex = Assert.ThrowsAsync<AdminOperationException>(async () =>
            await ops.SaveAsync(
                new ServerSettingsModel
                {
                    ServerId = 1,
                    Description = "Updated",
                    ExperienceRate = 2.0f,
                    DropRate = 1.0f,
                    ZenRate = 1.0f,
                    MaximumPlayers = 200,
                },
                CancellationToken.None).ConfigureAwait(false));

        Assert.That(ex, Is.Not.Null);
    }

    /// <summary>
    /// Verifies <see cref="EscrowContracts.ExecuteDisputeResolutionAsync"/> preserves the <c>Ok</c>
    /// dispute resolution outcome and flags <c>BanSaveFailed</c> when banning the losing account fails to save.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task EscrowResolveDispute_WhenBanSaveFails_KeepsOkResultAndFlagsBanFailureAsync()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"hnmo-escrow-dispute-{Guid.NewGuid():N}.json");
        try
        {
            var cfg = new EscrowConfiguration
            {
                Enabled = true,
                DirectVndEnabled = true,
                DirectVndComplianceAcknowledged = true,
                DirectVndServiceFeeCoins = 10,
                DirectVndFeePayer = EscrowFeePayer.Split,
            };
            var engine = new EscrowDirectVndEngine(cfg, EscrowStore.Open(tempFile));
            var now = new DateTime(2026, 11, 18, 12, 0, 0, DateTimeKind.Utc);
            var created = engine.CreateDirectVndContract(
                "seller1",
                "CharS",
                string.Empty,
                [new EscrowItemSnapshot { Group = 0, Number = 1, Level = 9, NameEn = "Kris" }],
                0,
                null,
                500_000,
                "970436",
                "Vietcombank",
                "0111222333",
                "PHAM D",
                100,
                null,
                24,
                confirmHighValue: true,
                now);
            var contract = created.Contract!;
            engine.ReserveForPayment("buyer1", "CharB", contract.ContractId, now, _ => true);
            var validPng = Convert.ToBase64String(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4, 5, 6 });
            engine.MarkBuyerPaid("buyer1", contract.ContractId, "image/png", validPng, "transferred", now.AddMinutes(5));
            engine.ProcessTimeouts(now.AddHours(3));

            var inner = new InMemoryPersistenceContextProvider();
            using (var setup = inner.CreateNewPlayerContext(new GameConfiguration()))
            {
                var acc = setup.CreateNew<Account>();
                acc.LoginName = "seller1";
                acc.State = AccountState.Normal;
                await setup.SaveChangesAsync().ConfigureAwait(false);
            }

            var gameCfgSource = new Mock<IDataSource<GameConfiguration>>();
            gameCfgSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new GameConfiguration());

            var failingProvider = FailingSavePersistenceProviderProxy.Wrap(inner);
            var (err, loser, banSaveFailed) = await EscrowContracts.ExecuteDisputeResolutionAsync(
                engine,
                gameCfgSource.Object,
                failingProvider,
                NullLogger.Instance,
                contract.ContractId,
                awardToBuyer: true,
                banLosingAccount: true,
                "Valid receipt confirmed",
                "admin",
                now.AddHours(4)).ConfigureAwait(false);

            Assert.That(err, Is.EqualTo("Ok"));
            Assert.That(loser, Is.EqualTo("seller1"));
            Assert.That(banSaveFailed, Is.True);
        }
        finally
        {
            if (File.Exists(tempFile))
            {
                File.Delete(tempFile);
            }
        }
    }

    private class FailingSavePersistenceProviderProxy : DispatchProxy
    {
        private IPersistenceContextProvider _inner = null!;

        public static IPersistenceContextProvider Wrap(IPersistenceContextProvider inner)
        {
            var proxy = Create<IPersistenceContextProvider, FailingSavePersistenceProviderProxy>();
            ((FailingSavePersistenceProviderProxy)(object)proxy)._inner = inner;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            var result = targetMethod!.Invoke(this._inner, args);
            if (result is IPlayerContext playerCtx)
            {
                return FailingSaveContextProxy.WrapPlayer(playerCtx);
            }

            if (result is IContext ctx)
            {
                return FailingSaveContextProxy.Wrap(ctx);
            }

            return result;
        }
    }

    private class FailingSaveContextProxy : DispatchProxy
    {
        private IContext _inner = null!;

        public static IContext Wrap(IContext inner)
        {
            var proxy = Create<IContext, FailingSaveContextProxy>();
            ((FailingSaveContextProxy)(object)proxy)._inner = inner;
            return proxy;
        }

        public static IPlayerContext WrapPlayer(IPlayerContext inner)
        {
            var proxy = Create<IPlayerContext, FailingSaveContextProxy>();
            ((FailingSaveContextProxy)(object)proxy)._inner = inner;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod!.Name == nameof(IContext.SaveChangesAsync))
            {
                return ValueTask.FromResult(false);
            }

            try
            {
                return targetMethod.Invoke(this._inner, args);
            }
            catch (TargetInvocationException ex) when (ex.InnerException is { } inner)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(inner);
                throw;
            }
        }
    }
}
