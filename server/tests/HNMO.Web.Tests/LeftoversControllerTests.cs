// <copyright file="LeftoversControllerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.IO;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using HNMO.GameLogic.PlugIns.CombiningLeftovers;
using HNMO.GameLogic.PlugIns.SeasonPlan;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;

/// <summary>
/// Integration tests for <see cref="WebsiteLeftoversController"/>.
/// </summary>
[TestFixture]
public class LeftoversControllerTests
{
    private string _tempDir = string.Empty;

    /// <summary>Creates temp directory.</summary>
    [SetUp]
    public void SetUp()
    {
        this._tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-lo-web-{Guid.NewGuid():N}");
        Directory.CreateDirectory(this._tempDir);
    }

    /// <summary>Deletes temp directory.</summary>
    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(this._tempDir))
        {
            Directory.Delete(this._tempDir, recursive: true);
        }
    }

    /// <summary>Disabled plug-in returns enabled=false; active returns recipes and exchange offers.</summary>
    /// <returns>Async task.</returns>
    [Test]
    public async Task PublicEndpointReturnsRecipesAndOffersWhenActive()
    {
        var persistence = new InMemoryPersistenceContextProvider();
        var controller = new WebsiteLeftoversController(persistence)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };

        using (var plugCtx = persistence.CreateNewTypedContext(typeof(PlugInConfiguration), true))
        {
            var row = plugCtx.CreateNew<PlugInConfiguration>();
            row.TypeId = typeof(CombiningLeftoversPlugIn).GUID;
            row.IsActive = false;
            await plugCtx.SaveChangesAsync().ConfigureAwait(false);
        }

        var off = (ContentResult)await controller.GetAsync().ConfigureAwait(false);
        using (var doc = JsonDocument.Parse(off.Content!))
        {
            Assert.That(doc.RootElement.GetProperty("enabled").GetBoolean(), Is.False);
        }

        using (var plugCtx = persistence.CreateNewTypedContext(typeof(PlugInConfiguration), true))
        {
            var row = (await plugCtx.GetAsync<PlugInConfiguration>().ConfigureAwait(false)).First(p => p.TypeId == typeof(CombiningLeftoversPlugIn).GUID);
            var cfg = new CombiningLeftoversConfiguration
            {
                FileName = Path.Combine(this._tempDir, "hnmo-state.json"),
                MaxBoxLevel = 4,
            };
            row.SetConfiguration(cfg, null);
            row.IsActive = true;
            await plugCtx.SaveChangesAsync().ConfigureAwait(false);
        }

        var on = (ContentResult)await controller.GetAsync().ConfigureAwait(false);
        using (var doc = JsonDocument.Parse(on.Content!))
        {
            Assert.That(doc.RootElement.GetProperty("enabled").GetBoolean(), Is.True);
            Assert.That(doc.RootElement.GetProperty("effectiveMaxBoxLevel").GetInt32(), Is.EqualTo(4));
            Assert.That(doc.RootElement.GetProperty("recipes").GetArrayLength(), Is.GreaterThanOrEqualTo(4));
            Assert.That(doc.RootElement.GetProperty("offers").GetArrayLength(), Is.GreaterThanOrEqualTo(2));
        }
    }

    /// <summary>With the Season Plan on and stage +2 open, the public endpoint shows the effective cap +2 (Admin +5); with it off, +5.</summary>
    /// <returns>Async task.</returns>
    [Test]
    public async Task PublicEndpointAppliesTheSeasonPlanCap()
    {
        var persistence = new InMemoryPersistenceContextProvider();
        var controller = new WebsiteLeftoversController(persistence)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };

        var statePath = Path.Combine(this._tempDir, "hnmo-state.json");
        async Task SetAsync(Type plugIn, object config, bool active)
        {
            using var plugCtx = persistence.CreateNewTypedContext(typeof(PlugInConfiguration), true);
            var row = (await plugCtx.GetAsync<PlugInConfiguration>().ConfigureAwait(false)).FirstOrDefault(p => p.TypeId == plugIn.GUID)
                ?? plugCtx.CreateNew<PlugInConfiguration>();
            row.TypeId = plugIn.GUID;
            row.SetConfiguration(config, null);
            row.IsActive = active;
            await plugCtx.SaveChangesAsync().ConfigureAwait(false);
        }

        async Task<(int Effective, int Season, int Admin)> ReadAsync()
        {
            var result = (ContentResult)await controller.GetAsync().ConfigureAwait(false);
            using var doc = JsonDocument.Parse(result.Content!);
            return (
                doc.RootElement.GetProperty("effectiveMaxBoxLevel").GetInt32(),
                doc.RootElement.GetProperty("seasonMaxBoxLevel").GetInt32(),
                doc.RootElement.GetProperty("configuredMaxBoxLevel").GetInt32());
        }

        await SetAsync(typeof(CombiningLeftoversPlugIn), new CombiningLeftoversConfiguration { FileName = statePath, MaxBoxLevel = 5 }, true).ConfigureAwait(false);
        var plan = new SeasonPlanConfiguration
        {
            FileName = statePath,
            Stages =
            [
                new SeasonStageDefinition { Id = "s1", NameEn = "S1", MaxBoxLevel = 1, UnlockAtUtc = DateTime.UtcNow.AddDays(-2) },
                new SeasonStageDefinition { Id = "s2", NameEn = "S2", MaxBoxLevel = 2, UnlockAtUtc = DateTime.UtcNow.AddDays(-1) },
                new SeasonStageDefinition { Id = "s3", NameEn = "S3", MaxBoxLevel = 3, UnlockAtUtc = DateTime.UtcNow.AddDays(5) },
            ],
        };

        // Season Plan off: only the Admin cap.
        await SetAsync(typeof(SeasonPlanPlugIn), plan, false).ConfigureAwait(false);
        Assert.That(await ReadAsync().ConfigureAwait(false), Is.EqualTo((5, 0, 5)));

        // Season Plan on, stages +1 and +2 opened by date: the highest cap of the opened stages (+2).
        await SetAsync(typeof(SeasonPlanPlugIn), plan, true).ConfigureAwait(false);
        Assert.That(await ReadAsync().ConfigureAwait(false), Is.EqualTo((2, 2, 5)));

        // The Admin cap is lower than the stage cap: Admin wins.
        await SetAsync(typeof(CombiningLeftoversPlugIn), new CombiningLeftoversConfiguration { FileName = statePath, MaxBoxLevel = 1 }, true).ConfigureAwait(false);
        Assert.That(await ReadAsync().ConfigureAwait(false), Is.EqualTo((1, 2, 1)));

        // Stage +3 opens by admin: the live cap follows at once.
        await SetAsync(typeof(CombiningLeftoversPlugIn), new CombiningLeftoversConfiguration { FileName = statePath, MaxBoxLevel = 5 }, true).ConfigureAwait(false);
        new SeasonPlanEngine(plan, SeasonPlanStore.Open(statePath), enabled: true).SetStageUnlocked("s3", true, DateTime.UtcNow);
        Assert.That(await ReadAsync().ConfigureAwait(false), Is.EqualTo((3, 3, 5)));

        // Re-locking it brings +2 back.
        new SeasonPlanEngine(plan, SeasonPlanStore.Open(statePath), enabled: true).SetStageUnlocked("s3", false, DateTime.UtcNow);
        Assert.That(await ReadAsync().ConfigureAwait(false), Is.EqualTo((2, 2, 5)));
    }
}
