// <copyright file="ClassicOptInMigrationSafetyTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.ComponentModel;
using System.IO;
using System.Text.Json;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Escrow;
using HNMO.GameLogic.PlugIns.ItemMarket;
using HNMO.GameLogic.PlugIns.Vip;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NUnit.Framework;

/// <summary>Covers the safety rules from Main review #8313132150 for N131 Classic opt-in migration.</summary>
[TestFixture]
[NonParallelizable]
public class ClassicOptInMigrationSafetyTests
{
    private bool? _previousClassic;

    /// <summary>Saves global flags before each test.</summary>
    [SetUp]
    public void SetUp()
    {
        this._previousClassic = ClassicRules.ActiveOverride;
        ClassicOptInMigration.ClearUncertain();
    }

    /// <summary>Restores global flags after each test.</summary>
    [TearDown]
    public void TearDown()
    {
        ClassicRules.ActiveOverride = this._previousClassic;
        ClassicOptInMigration.ClearUncertain();
    }

    /// <summary>Point 4: ClassicOptInMigrated is hidden from generic plug-in property editors.</summary>
    [Test]
    public void ClassicOptInMigrated_IsNotBrowsable()
    {
        foreach (var type in new[] { typeof(MarketConfiguration), typeof(EscrowConfiguration), typeof(VipConfiguration) })
        {
            var prop = type.GetProperty(nameof(MarketConfiguration.ClassicOptInMigrated));
            Assert.That(prop, Is.Not.Null, type.Name);
            var attr = prop!.GetCustomAttributes(typeof(BrowsableAttribute), true).Cast<BrowsableAttribute>().FirstOrDefault();
            Assert.That(attr?.Browsable, Is.False, $"{type.Name}.ClassicOptInMigrated must have [Browsable(false)]");
        }
    }

    /// <summary>Point 3: PlugInDefaults.IsKept keeps ClassicOptIn and ClassicOptInMigrated on reset and copy.</summary>
    [Test]
    public void PlugInDefaults_KeepsClassicOptInAndMigrated()
    {
        foreach (var type in new[] { typeof(MarketConfiguration), typeof(EscrowConfiguration), typeof(VipConfiguration) })
        {
            Assert.That(PlugInDefaults.IsKept(type.GetProperty("ClassicOptIn")!), Is.True, type.Name);
            Assert.That(PlugInDefaults.IsKept(type.GetProperty("ClassicOptInMigrated")!), Is.True, type.Name);
        }

        var existing = JsonSerializer.Serialize(new MarketConfiguration { ClassicOptIn = true, ClassicOptInMigrated = true, FeePercent = 9.0 });
        var defaulted = PlugInDefaults.Create(typeof(MarketPlugIn), new GameConfiguration(), existing, null);
        Assert.That(defaulted, Is.Not.Null);
        var parsed = JsonSerializer.Deserialize<MarketConfiguration>(defaulted!);
        Assert.Multiple(() =>
        {
            Assert.That(parsed!.ClassicOptIn, Is.True);
            Assert.That(parsed.ClassicOptInMigrated, Is.True);
        });
    }

    /// <summary>Point 5: Empty Market with only AuditLog history still migrates ClassicOptIn = true.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MigrateMarket_CountsAuditLogHistoryWhenEmptyAsync()
    {
        ClassicRules.ActiveOverride = true;
        var stateFile = Path.Combine(Path.GetTempPath(), $"hnmo-market-audit-{Guid.NewGuid():N}.json");
        try
        {
            MarketStore.Open(stateFile).Mutate(d =>
            {
                d.AuditLog.Add(new MarketAuditEntry { AtUtc = DateTime.UtcNow.AddDays(-2), Action = "Sell" });
                return (true, true);
            });

            var provider = new InMemoryPersistenceContextProvider();
            using (var ctx = provider.CreateNewContext())
            {
                var game = ctx.CreateNew<GameConfiguration>();
                var row = ctx.CreateNew<PlugInConfiguration>();
                row.TypeId = typeof(MarketPlugIn).GUID;
                row.IsActive = true;
                row.CustomConfiguration = JsonSerializer.Serialize(new MarketConfiguration { FileName = stateFile, ClassicOptIn = false, ClassicOptInMigrated = false });
                game.PlugInConfigurations.Add(row);
                await ctx.SaveChangesAsync().ConfigureAwait(false);
            }

            var service = new ClassicOptInMigrationService(NullLogger<ClassicOptInMigrationService>.Instance, provider);
            await service.StartAsync(CancellationToken.None).ConfigureAwait(false);

            using var verify = provider.CreateNewContext();
            var saved = (await verify.GetAsync<PlugInConfiguration>().ConfigureAwait(false)).Single(c => c.TypeId == typeof(MarketPlugIn).GUID);
            var cfg = ClassicOptInMigrationService.ParseConfig<MarketConfiguration>(saved.CustomConfiguration)!;
            Assert.Multiple(() =>
            {
                Assert.That(cfg.ClassicOptIn, Is.True);
                Assert.That(cfg.ClassicOptInMigrated, Is.True);
            });
        }
        finally
        {
            TryDelete(stateFile);
        }
    }

    /// <summary>Point 5: Escrow with only a completed/past contract still migrates ClassicOptIn = true.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MigrateEscrow_CountsCompletedPastContractAsync()
    {
        ClassicRules.ActiveOverride = true;
        var stateFile = Path.Combine(Path.GetTempPath(), $"hnmo-escrow-past-{Guid.NewGuid():N}.json");
        try
        {
            EscrowStore.Open(stateFile).Mutate(d =>
            {
                d.Contracts.Add(new EscrowContract { ContractId = "past-1", Status = EscrowContractStatus.Completed });
                return (true, true);
            });

            var provider = new InMemoryPersistenceContextProvider();
            using (var ctx = provider.CreateNewContext())
            {
                var game = ctx.CreateNew<GameConfiguration>();
                var row = ctx.CreateNew<PlugInConfiguration>();
                row.TypeId = typeof(EscrowContractsPlugIn).GUID;
                row.IsActive = true;
                row.CustomConfiguration = JsonSerializer.Serialize(new EscrowConfiguration { FileName = stateFile, Enabled = true, ClassicOptIn = false, ClassicOptInMigrated = false });
                game.PlugInConfigurations.Add(row);
                await ctx.SaveChangesAsync().ConfigureAwait(false);
            }

            var service = new ClassicOptInMigrationService(NullLogger<ClassicOptInMigrationService>.Instance, provider);
            await service.StartAsync(CancellationToken.None).ConfigureAwait(false);

            using var verify = provider.CreateNewContext();
            var saved = (await verify.GetAsync<PlugInConfiguration>().ConfigureAwait(false)).Single(c => c.TypeId == typeof(EscrowContractsPlugIn).GUID);
            var cfg = ClassicOptInMigrationService.ParseConfig<EscrowConfiguration>(saved.CustomConfiguration)!;
            Assert.Multiple(() =>
            {
                Assert.That(cfg.ClassicOptIn, Is.True);
                Assert.That(cfg.ClassicOptInMigrated, Is.True);
            });
        }
        finally
        {
            TryDelete(stateFile);
        }
    }

    /// <summary>Fail-open rule: when startup SaveChangesAsync returns false, plugins stay ON (uncertain flag set) and next start retries cleanly.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task FailedStartupSave_SetsUncertainFailOpen_AndNextStartClearsAsync()
    {
        ClassicRules.ActiveOverride = true;
        var stateFile = Path.Combine(Path.GetTempPath(), $"hnmo-market-fail-{Guid.NewGuid():N}.json");
        try
        {
            var row = new PlugInConfiguration
            {
                TypeId = typeof(MarketPlugIn).GUID,
                IsActive = true,
                CustomConfiguration = JsonSerializer.Serialize(new MarketConfiguration { FileName = stateFile, ClassicOptIn = false, ClassicOptInMigrated = false }),
            };

            var failingContext = new Mock<IContext>();
            failingContext.Setup(c => c.GetAsync<PlugInConfiguration>(It.IsAny<CancellationToken>())).ReturnsAsync([row]);
            failingContext.Setup(c => c.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(false);

            var failingProvider = new Mock<IPersistenceContextProvider>();
            failingProvider.Setup(p => p.CreateNewTypedContext(typeof(PlugInConfiguration), false, null)).Returns(failingContext.Object);

            var service = new ClassicOptInMigrationService(NullLogger<ClassicOptInMigrationService>.Instance, failingProvider.Object);
            await service.StartAsync(CancellationToken.None).ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That(ClassicOptInMigration.IsUncertain(typeof(MarketPlugIn).GUID), Is.True);
                Assert.That(ClassicOptInMigration.IsUncertain(typeof(EscrowContractsPlugIn).GUID), Is.True);
                Assert.That(ClassicOptInMigration.IsUncertain(typeof(VipPlugIn).GUID), Is.True);
                Assert.That(new MarketPlugIn().IsClosingForCurrentRealm, Is.False);
                Assert.That(new EscrowContractsPlugIn().IsClosingForCurrentRealm, Is.False);
                Assert.That(new VipPlugIn().IsActiveForCurrentRealm, Is.True);
            });

            // Retry with a succeeding context clears the uncertainty flags.
            var okContext = new Mock<IContext>();
            okContext.Setup(c => c.GetAsync<PlugInConfiguration>(It.IsAny<CancellationToken>())).ReturnsAsync([new PlugInConfiguration
            {
                TypeId = typeof(MarketPlugIn).GUID,
                IsActive = true,
                CustomConfiguration = JsonSerializer.Serialize(new MarketConfiguration { FileName = stateFile, ClassicOptIn = false, ClassicOptInMigrated = false }),
            }]);
            okContext.Setup(c => c.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);

            var okProvider = new Mock<IPersistenceContextProvider>();
            okProvider.Setup(p => p.CreateNewTypedContext(typeof(PlugInConfiguration), false, null)).Returns(okContext.Object);

            await new ClassicOptInMigrationService(NullLogger<ClassicOptInMigrationService>.Instance, okProvider.Object)
                .StartAsync(CancellationToken.None).ConfigureAwait(false);

            Assert.That(ClassicOptInMigration.IsUncertain(typeof(MarketPlugIn).GUID), Is.False);
        }
        finally
        {
            TryDelete(stateFile);
        }
    }

    private static void TryDelete(string path)
    {
        if (File.Exists(path))
        {
            File.Delete(path);
        }

        if (File.Exists(path + ".bak"))
        {
            File.Delete(path + ".bak");
        }
    }
}
