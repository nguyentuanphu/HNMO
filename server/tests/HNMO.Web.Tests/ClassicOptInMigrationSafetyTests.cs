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

    /// <summary>Point 1: Once ClassicOptInMigrated is true, saved Off always wins immediately even while uncertain.</summary>
    [Test]
    public void SavedOff_AlwaysWinsImmediately_EvenWhenUncertain()
    {
        ClassicRules.ActiveOverride = true;
        ClassicOptInMigration.SetUncertain(typeof(MarketPlugIn).GUID, true);
        ClassicOptInMigration.SetUncertain(typeof(EscrowContractsPlugIn).GUID, true);
        ClassicOptInMigration.SetUncertain(typeof(VipPlugIn).GUID, true);

        Assert.Multiple(() =>
        {
            Assert.That(ClassicOptInMigration.IsAllowedForRealm(new MarketConfiguration { ClassicOptIn = false, ClassicOptInMigrated = true }, isClassic: true), Is.False);
            Assert.That(ClassicOptInMigration.IsAllowedForRealm(new EscrowConfiguration { Enabled = true, ClassicOptIn = false, ClassicOptInMigrated = true }, isClassic: true), Is.False);
            Assert.That(ClassicOptInMigration.IsAllowedForRealm(new VipConfiguration { Enabled = true, ClassicOptIn = false, ClassicOptInMigrated = true }, isClassic: true), Is.False);
            // Unmigrated + uncertain stays ON (fail-open).
            Assert.That(ClassicOptInMigration.IsAllowedForRealm(new MarketConfiguration { ClassicOptIn = false, ClassicOptInMigrated = false }, isClassic: true), Is.True);
        });
    }

    /// <summary>Point 3: Shared VIP row without mark preserves Classic's local ON for both game and website; marked OFF wins.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SharedVipUnmigrated_PreservesClassicLocalOn_AndMarkedOffWinsAsync()
    {
        ClassicRules.ActiveOverride = true;
        var localJson = JsonSerializer.Serialize(new VipConfiguration { Enabled = true, ClassicOptIn = true, ClassicOptInMigrated = true });
        var sharedUnmigrated = JsonSerializer.Serialize(new VipConfiguration { Enabled = true, ClassicOptIn = false, ClassicOptInMigrated = false });
        var sharedOffMarked = JsonSerializer.Serialize(new VipConfiguration { Enabled = true, ClassicOptIn = false, ClassicOptInMigrated = true });

        var keptJson = ClassicOptInMigration.PreserveLocalClassicOptInIfSharedUnmigrated(sharedUnmigrated, localJson);
        var keptCfg = JsonSerializer.Deserialize<VipConfiguration>(keptJson!)!;
        Assert.Multiple(() =>
        {
            Assert.That(keptCfg.ClassicOptIn, Is.True);
            Assert.That(keptCfg.ClassicOptInMigrated, Is.True);
        });

        var offJson = ClassicOptInMigration.PreserveLocalClassicOptInIfSharedUnmigrated(sharedOffMarked, localJson);
        var offCfg = JsonSerializer.Deserialize<VipConfiguration>(offJson!)!;
        Assert.Multiple(() =>
        {
            Assert.That(offCfg.ClassicOptIn, Is.False);
            Assert.That(offCfg.ClassicOptInMigrated, Is.True);
        });

        // Verify SharedPlugInSettingsAccess.ReadRawAsync agrees with game on Classic.
        var provider = new InMemoryPersistenceContextProvider();
        using (var ctx = provider.CreateNewContext())
        {
            var game = ctx.CreateNew<GameConfiguration>();
            var row = ctx.CreateNew<PlugInConfiguration>();
            row.TypeId = typeof(VipPlugIn).GUID;
            row.IsActive = true;
            row.CustomConfiguration = localJson;
            game.PlugInConfigurations.Add(row);
            await ctx.SaveChangesAsync().ConfigureAwait(false);
        }

        var sharedStore = new Mock<HNMO.Interfaces.ISharedPlugInSettingsStore>();
        sharedStore.Setup(s => s.GetAsync(typeof(VipPlugIn).GUID, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new HNMO.Interfaces.SharedPlugInSettingRecord(typeof(VipPlugIn).GUID, true, sharedUnmigrated, DateTime.UtcNow));

        var (_, _, webJson) = await SharedPlugInSettingsAccess.ReadRawAsync(provider, typeof(VipPlugIn).GUID, sharedStore.Object, CancellationToken.None).ConfigureAwait(false);
        var webCfg = JsonSerializer.Deserialize<VipConfiguration>(webJson!)!;
        Assert.That(webCfg.IsActiveForRealm(isClassic: true), Is.True);
    }

    /// <summary>Point 4: An ended VIP membership still counts as past use.</summary>
    [Test]
    public void EndedVipMembership_CountsAsPastUse()
    {
        var stateFile = Path.Combine(Path.GetTempPath(), $"hnmo-vip-ended-{Guid.NewGuid():N}.json");
        try
        {
            var backend = HnmoStateStore.Open(stateFile)!;
            var state = new VipState();
            state.Memberships["olduser"] = new VipMembership("olduser", 1, DateTime.UtcNow.AddDays(-60), DateTime.UtcNow.AddDays(-30));
            backend.WriteSection("vip", state, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });

            Assert.That(VipStateStore.Open(backend).HasAnyVipHistory(), Is.True);
        }
        finally
        {
            TryDelete(stateFile);
        }
    }

    /// <summary>Guard test: nobody outside <see cref="ClassicOptInMigration"/> and the three admin pages reads <c>.ClassicOptIn</c> directly.</summary>
    [Test]
    public void NoDirectClassicOptInReadsOutsideHelperAndPages()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "server", "src")))
        {
            dir = dir.Parent;
        }

        Assert.That(dir, Is.Not.Null, "Could not locate repository root.");
        var serverSrc = Path.Combine(dir!.FullName, "server", "src");
        var allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "server/src/GameLogic/PlugIns/ClassicOptInMigration.cs",
            "server/src/GameLogic/PlayerActions/Items/NpcBuyBackFeaturePlugIn.cs",
            "server/src/Interfaces/NpcBuyBackContracts.cs",
            "server/src/Web/AdminPanel/Pages/Market.razor",
            "server/src/Web/AdminPanel/Pages/Market.razor.cs",
            "server/src/Web/AdminPanel/Pages/EscrowContracts.razor",
            "server/src/Web/AdminPanel/Pages/EscrowContracts.razor.cs",
            "server/src/Web/AdminPanel/Pages/VipManager.razor",
            "server/src/Web/AdminPanel/Pages/VipManager.razor.cs",
        };

        var offenders = new List<string>();
        foreach (var file in Directory.EnumerateFiles(serverSrc, "*.*", SearchOption.AllDirectories))
        {
            if (file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
                || file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!file.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) && !file.EndsWith(".razor", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var rel = Path.GetRelativePath(dir.FullName, file).Replace('\\', '/');
            if (allowed.Contains(rel))
            {
                continue;
            }

            var lines = File.ReadAllLines(file);
            for (var i = 0; i < lines.Length; i++)
            {
                var line = lines[i].Trim();
                if (line.StartsWith("//", StringComparison.Ordinal) || line.StartsWith("///", StringComparison.Ordinal))
                {
                    continue;
                }

                if (System.Text.RegularExpressions.Regex.IsMatch(line, @"\.ClassicOptIn\b"))
                {
                    offenders.Add($"{rel}:{i + 1}: {line}");
                }
            }
        }

        Assert.That(offenders, Is.Empty, "Use ClassicOptInMigration.IsAllowedForRealm(...) instead of reading .ClassicOptIn directly.");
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
