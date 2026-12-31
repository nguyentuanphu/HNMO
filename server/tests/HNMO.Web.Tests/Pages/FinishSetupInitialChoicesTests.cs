// <copyright file="FinishSetupInitialChoicesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Bunit;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns.Vip;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.Persistence.Worlds;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

/// <summary>
/// Verifies that FinishSetup Step 2 exposes and connects difficulty, shop/VIP, and default season choices.
/// </summary>
[TestFixture]
public sealed class FinishSetupInitialChoicesTests
{
    private string _tempDir = null!;

    [SetUp]
    public void SetUp()
    {
        this._tempDir = Path.Combine(Path.GetTempPath(), "hnmo-finish-setup-choices-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(this._tempDir);
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(this._tempDir))
        {
            Directory.Delete(this._tempDir, recursive: true);
        }
    }

    /// <summary>Verifies FinishSetup Step 2 renders the three preset dropdowns.</summary>
    [Test]
    public void FinishSetupStep2_RendersDifficultyShopAndDefaultSeasonChoices()
    {
        using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));

        var checklistPath = Path.Combine(this._tempDir, SetupWizardService.SharedChecklistFileName);
        var wizard = new SetupWizardService(ctx.Services, sharedChecklistPath: checklistPath);
        ctx.Services.AddSingleton<ISetupWizardService>(wizard);

        var cut = ctx.Render<FinishSetup>(p => p.Add(c => c.StepQuery, 2));

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("#wizard-step-a-presets"), Is.Not.Null);
            Assert.That(cut.Find("#wizard-difficulty-preset").InnerHtml, Does.Contain("classic-hard").And.Contain("fast-reset"));
            Assert.That(cut.Find("#wizard-shop-preset").InnerHtml, Does.Contain("standard-retail").And.Contain("launch-promo-15"));
            Assert.That(cut.Find("#wizard-default-season").InnerHtml, Does.Contain("s6").And.Contain("s9").And.Contain("classic"));
        });
    }

    /// <summary>
    /// Verifies <see cref="SetupWizardService.ApplyInitialChoicesAsync"/> persists ConfigHelperPresetService
    /// difficulty and shop/VIP presets and updates the default world's season in <see cref="WorldRegistryService"/>.
    /// </summary>
    [Test]
    public async Task ApplyInitialChoicesAsync_AppliesConfigHelperPresets_AndSavesDefaultWorldSeasonAsync()
    {
        var persistence = new InMemoryPersistenceContextProvider();
        using (var seedCtx = persistence.CreateNewContext())
        {
            var gameConfig = seedCtx.CreateNew<GameConfiguration>();
            gameConfig.ExperienceRate = 1.0f;
            gameConfig.CashShopConfiguration = seedCtx.CreateNew<CashShopConfiguration>();
            await seedCtx.SaveChangesAsync().ConfigureAwait(false);
        }

        var worldsPath = Path.Combine(this._tempDir, "worlds.json");
        var worldRegistry = new WorldRegistryService(worldsPath, WorldSeason.Season6);
        var checklistPath = Path.Combine(this._tempDir, SetupWizardService.SharedChecklistFileName);

        var services = new ServiceCollection()
            .AddSingleton<IPersistenceContextProvider>(persistence)
            .AddSingleton(worldRegistry)
            .AddSingleton(new PlugInManager(null, NullLoggerFactory.Instance, null, null))
            .AddSingleton<PluginWriteOperations>()
            .BuildServiceProvider();

        var wizard = new SetupWizardService(services, sharedChecklistPath: checklistPath);

        var errors = await wizard.ApplyInitialChoicesAsync(
            "fast-reset",
            "launch-promo-15",
            "s9",
            isVi: false).ConfigureAwait(false);
        Assert.That(errors, Is.Empty);

        using (var verifyCtx = persistence.CreateNewContext())
        {
            var gc = (await verifyCtx.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
            Assert.That(gc.ExperienceRate, Is.EqualTo(50.0f).Within(0.01f));
        }

        var (_, _, vipSaved) = await PlugInSettings.ReadStoredAsync<VipConfiguration>(
            persistence,
            typeof(VipPlugIn)).ConfigureAwait(false);
        Assert.That(vipSaved, Is.Not.Null);
        Assert.That(vipSaved!.Enabled, Is.True);

        var defaultWorld = worldRegistry.GetWorlds().Single(w => w.IsDefault);
        Assert.That(defaultWorld.Season, Is.EqualTo(WorldSeason.Season9));
        Assert.That(wizard.LoadInitialChoices().DefaultSeason, Is.EqualTo(HnmoSeasonInstance.SeasonNine));
    }
}
