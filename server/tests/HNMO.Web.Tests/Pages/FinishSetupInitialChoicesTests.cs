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
using HNMO.GameLogic.SeasonRules;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.Persistence.Worlds;
using HNMO.PlugIns;
using HNMO.Security.Core;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

/// <summary>
/// Verifies that FinishSetup Step 2 exposes and connects difficulty, shop/VIP, and default season choices,
/// defaulting to "Keep as it is" so existing host rates are never overwritten.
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

    /// <summary>Verifies FinishSetup Step 2 renders "Keep as it is" first and all preset dropdowns.</summary>
    [Test]
    public void FinishSetupStep2_RendersKeepAsItIsDefault_AndDifficultyShopDefaultSeasonChoices()
    {
        using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        ctx.Services.AddSingleton<HNMO.Web.Shared.Services.NavigationHistory>();

        var checklistPath = Path.Combine(this._tempDir, SetupWizardService.SharedChecklistFileName);
        var wizard = new SetupWizardService(ctx.Services, sharedChecklistPath: checklistPath);
        ctx.Services.AddSingleton<ISetupWizardService>(wizard);

        var nav = ctx.Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>();
        nav.NavigateTo("/finish-setup?step=2");
        var threeStepCut = ctx.Render<FinishSetup>();
        Assert.Multiple(() =>
        {
            Assert.That(threeStepCut.Find("#wizard-difficulty-preset").InnerHtml, Does.Contain("Keep as it is"));
            Assert.That(threeStepCut.FindAll("#wizard-shop-preset"), Is.Empty);
            Assert.That(threeStepCut.FindAll("#wizard-default-season"), Is.Empty);
        });

        nav.NavigateTo("/finish-setup?step=2&full=1");
        var cut = ctx.Render<FinishSetup>();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("#wizard-step-a-presets"), Is.Not.Null);
            Assert.That(cut.Find("#wizard-difficulty-preset").InnerHtml, Does.Contain("Keep as it is").And.Contain("classic-hard").And.Contain("fast-reset"));
            Assert.That(cut.Find("#wizard-shop-preset").InnerHtml, Does.Contain("Keep as it is").And.Contain("standard-retail").And.Contain("launch-promo-15"));
            Assert.That(cut.Find("#wizard-default-season").InnerHtml, Does.Contain("Keep as it is").And.Contain("s6").And.Contain("s9").And.Contain("classic"));
        });
    }

    /// <summary>
    /// Verifies that a host with existing 50x experience saving Step 2 with "Keep as it is" keeps 50x rates,
    /// while explicitly choosing presets applies them and updates <see cref="WorldRegistryService"/>.
    /// </summary>
    [Test]
    public async Task ApplyInitialChoicesAsync_KeepAsItIsPreserves50xRates_AndExplicitPresetAppliesAsync()
    {
        var persistence = new InMemoryPersistenceContextProvider();
        using (var seedCtx = persistence.CreateNewContext())
        {
            var gameConfig = seedCtx.CreateNew<GameConfiguration>();
            gameConfig.ExperienceRate = 50.0f;
            gameConfig.CashShopConfiguration = seedCtx.CreateNew<CashShopConfiguration>();
            var vipCfg = seedCtx.CreateNew<PlugInConfiguration>();
            vipCfg.TypeId = typeof(VipPlugIn).GUID;
            vipCfg.IsActive = false;
            gameConfig.PlugInConfigurations.Add(vipCfg);
            var rateCfg = seedCtx.CreateNew<PlugInConfiguration>();
            rateCfg.TypeId = typeof(HNMO.GameLogic.PlugIns.GameplayRules.RateTuningPlugIn).GUID;
            rateCfg.IsActive = true;
            gameConfig.PlugInConfigurations.Add(rateCfg);
            var resetCfg = seedCtx.CreateNew<PlugInConfiguration>();
            resetCfg.TypeId = typeof(HNMO.GameLogic.PlugIns.ResetOptions.ResetOptionsPlugIn).GUID;
            resetCfg.IsActive = true;
            gameConfig.PlugInConfigurations.Add(resetCfg);
            await seedCtx.SaveChangesAsync().ConfigureAwait(false);
        }

        var worldsPath = Path.Combine(this._tempDir, "worlds.json");
        var worldRegistry = new WorldRegistryService(worldsPath, WorldSeason.Season6);
        var checklistPath = Path.Combine(this._tempDir, SetupWizardService.SharedChecklistFileName);

        var services = new ServiceCollection()
            .AddSingleton(typeof(ILogger<>), typeof(NullLogger<>))
            .AddSingleton<IPersistenceContextProvider>(persistence)
            .AddSingleton<IDataSource<GameConfiguration>, GameConfigurationDataSource>()
            .AddSingleton(HNMO.Web.Tests.Mcp.AdminOperationTestServices.CreateExecutor())
            .AddSingleton(new AdminChangeConfirmation(TimeProvider.System))
            .AddSingleton(new AdminWriteSettings { ReadOnly = false })
            .AddSingleton(worldRegistry)
            .AddSingleton(new PlugInManager(
            [
                new PlugInConfiguration { TypeId = typeof(VipPlugIn).GUID, IsActive = true },
                new PlugInConfiguration { TypeId = typeof(HNMO.GameLogic.PlugIns.GameplayRules.RateTuningPlugIn).GUID, IsActive = true },
                new PlugInConfiguration { TypeId = typeof(HNMO.GameLogic.PlugIns.ResetOptions.ResetOptionsPlugIn).GUID, IsActive = true },
            ],
            NullLoggerFactory.Instance,
            null,
            null))
            .AddSingleton<PluginWriteOperations>()
            .BuildServiceProvider();

        var wizard = new SetupWizardService(services, sharedChecklistPath: checklistPath);

        // 1. Existing host with 50x experience saves name with default "Keep as it is" (""): rates stay 50.0f.
        var (initDiff, initShop, initSeason) = wizard.LoadInitialChoices();
        Assert.That((initDiff, initShop, initSeason), Is.EqualTo((string.Empty, string.Empty, string.Empty)));

        var keepErrors = await wizard.ApplyInitialChoicesAsync(initDiff, initShop, initSeason, isVi: false).ConfigureAwait(false);
        Assert.That(keepErrors, Is.Empty);

        using (var verifyKeepCtx = persistence.CreateNewContext())
        {
            var gc = (await verifyKeepCtx.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
            Assert.That(gc.ExperienceRate, Is.EqualTo(50.0f).Within(0.01f));
        }

        // 2. Host explicitly picks a difficulty preset, shop preset, and default season in full mode.
        var applyErrors = await wizard.ApplyInitialChoicesAsync(
            "classic-hard",
            "launch-promo-15",
            "s9",
            isVi: false,
            explicitFullModeChoice: true).ConfigureAwait(false);
        Assert.That(applyErrors, Is.Empty);

        using (var verifyApplyCtx = persistence.CreateNewContext())
        {
            var gc = (await verifyApplyCtx.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
            Assert.That(gc.ExperienceRate, Is.EqualTo(1.0f).Within(0.01f));
        }

        var (_, _, vipSaved) = await PlugInSettings.ReadStoredAsync<VipConfiguration>(
            persistence,
            typeof(VipPlugIn),
            System.Threading.CancellationToken.None).ConfigureAwait(false);
        Assert.That(vipSaved, Is.Not.Null);
        Assert.That(vipSaved!.Enabled, Is.True);

        var defaultWorld = worldRegistry.GetWorlds().Single(w => w.IsDefault);
        Assert.That(defaultWorld.Season, Is.EqualTo(WorldSeason.Season9));
    }

    /// <summary>
    /// Verifies all four realms (s6, s9, classic, arena) update EXP, drop/rate tuning, shop/VIP,
    /// and the default season that opens first, and that reopening setup defaults to "Keep as it is"
    /// without re-applying earlier choices.
    /// </summary>
    [TestCase("s6", WorldSeason.Season6)]
    [TestCase("s9", WorldSeason.Season9)]
    [TestCase("classic", WorldSeason.Classic)]
    [TestCase("arena", WorldSeason.Arena)]
    public async Task ApplyInitialChoicesAsync_AllFourRealms_UpdatesExpDropShopDefaultSeason_AndReopenDoesNotReapplyAsync(
        string seasonKey,
        WorldSeason expectedSeason)
    {
        var persistence = new InMemoryPersistenceContextProvider();
        using (var seedCtx = persistence.CreateNewContext())
        {
            var gameConfig = seedCtx.CreateNew<GameConfiguration>();
            gameConfig.ExperienceRate = 50.0f;
            gameConfig.CashShopConfiguration = seedCtx.CreateNew<CashShopConfiguration>();
            var vipCfg = seedCtx.CreateNew<PlugInConfiguration>();
            vipCfg.TypeId = typeof(VipPlugIn).GUID;
            vipCfg.IsActive = false;
            gameConfig.PlugInConfigurations.Add(vipCfg);
            var rateCfg = seedCtx.CreateNew<PlugInConfiguration>();
            rateCfg.TypeId = typeof(HNMO.GameLogic.PlugIns.GameplayRules.RateTuningPlugIn).GUID;
            rateCfg.IsActive = true;
            gameConfig.PlugInConfigurations.Add(rateCfg);
            var resetCfg = seedCtx.CreateNew<PlugInConfiguration>();
            resetCfg.TypeId = typeof(HNMO.GameLogic.PlugIns.ResetOptions.ResetOptionsPlugIn).GUID;
            resetCfg.IsActive = true;
            gameConfig.PlugInConfigurations.Add(resetCfg);
            await seedCtx.SaveChangesAsync().ConfigureAwait(false);
        }

        var worldsPath = Path.Combine(this._tempDir, $"worlds-{seasonKey}.json");
        var worldRegistry = new WorldRegistryService(worldsPath, WorldSeason.Season6);
        var checklistPath = Path.Combine(this._tempDir, $"checklist-{seasonKey}.json");

        var services = new ServiceCollection()
            .AddSingleton(typeof(ILogger<>), typeof(NullLogger<>))
            .AddSingleton<IPersistenceContextProvider>(persistence)
            .AddSingleton<IDataSource<GameConfiguration>, GameConfigurationDataSource>()
            .AddSingleton(HNMO.Web.Tests.Mcp.AdminOperationTestServices.CreateExecutor())
            .AddSingleton(new AdminChangeConfirmation(TimeProvider.System))
            .AddSingleton(new AdminWriteSettings { ReadOnly = false })
            .AddSingleton(worldRegistry)
            .AddSingleton(new PlugInManager(
            [
                new PlugInConfiguration { TypeId = typeof(VipPlugIn).GUID, IsActive = true },
                new PlugInConfiguration { TypeId = typeof(HNMO.GameLogic.PlugIns.GameplayRules.RateTuningPlugIn).GUID, IsActive = true },
                new PlugInConfiguration { TypeId = typeof(HNMO.GameLogic.PlugIns.ResetOptions.ResetOptionsPlugIn).GUID, IsActive = true },
            ],
            NullLoggerFactory.Instance,
            null,
            null))
            .AddSingleton<PluginWriteOperations>()
            .BuildServiceProvider();

        var wizard = new SetupWizardService(services, sharedChecklistPath: checklistPath);

        // Apply explicit full-mode choices for this realm.
        var applyErrors = await wizard.ApplyInitialChoicesAsync("classic-hard", "launch-promo-15", seasonKey, isVi: false, explicitFullModeChoice: true).ConfigureAwait(false);
        Assert.That(applyErrors, Is.Empty);

        using (var verifyCtx = persistence.CreateNewContext())
        {
            var gc = (await verifyCtx.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
            Assert.That(gc.ExperienceRate, Is.EqualTo(1.0f).Within(0.01f), "EXP updated");
        }

        var (_, _, rateSaved) = await PlugInSettings.ReadStoredAsync<HNMO.GameLogic.PlugIns.GameplayRules.RateTuningConfiguration>(
            persistence,
            typeof(HNMO.GameLogic.PlugIns.GameplayRules.RateTuningPlugIn),
            System.Threading.CancellationToken.None).ConfigureAwait(false);
        Assert.That(rateSaved, Is.Not.Null, "drop/rate tuning saved");

        var (_, _, vipSaved) = await PlugInSettings.ReadStoredAsync<VipConfiguration>(
            persistence,
            typeof(VipPlugIn),
            System.Threading.CancellationToken.None).ConfigureAwait(false);
        Assert.That(vipSaved, Is.Not.Null);
        Assert.That(vipSaved!.Enabled, Is.True, "shop/VIP updated");

        Assert.That(worldRegistry.GetWorlds().Single(w => w.IsDefault).Season, Is.EqualTo(expectedSeason), "default season updated");

        // Simulate host later changing EXP rate manually to 77x and reopening the setup wizard:
        // LoadInitialChoices returns ("", "", "") and applying it does NOT overwrite 77x.
        using (var editCtx = persistence.CreateNewContext())
        {
            var gc = (await editCtx.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
            gc.ExperienceRate = 77.0f;
            await editCtx.SaveChangesAsync().ConfigureAwait(false);
        }

        var reopen = wizard.LoadInitialChoices();
        Assert.That(reopen, Is.EqualTo((string.Empty, string.Empty, string.Empty)));
        var reopenErrors = await wizard.ApplyInitialChoicesAsync(reopen.DifficultyPresetId, reopen.ShopPresetId, reopen.DefaultSeason, isVi: false).ConfigureAwait(false);
        Assert.That(reopenErrors, Is.Empty);
        await wizard.ApplyPendingDifficultyForCurrentSeasonAsync().ConfigureAwait(false);

        using (var verifyReopenCtx = persistence.CreateNewContext())
        {
            var gc = (await verifyReopenCtx.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
            Assert.That(gc.ExperienceRate, Is.EqualTo(77.0f).Within(0.01f), "reopening setup must not re-apply earlier preset");
        }
    }

    /// <summary>
    /// Verifies that an older saved JSON file with <c>pentagramUnlimitedTrades: false</c> loads as unlimited
    /// on Season 9, saving another toggle keeps it unlimited, and the switch is visible on <see cref="SeasonQuirksAndRules"/>.
    /// </summary>
    [Test]
    public void SeasonQuirksAndRules_LegacyFalseJson_LoadsUnlimited_AndSwitchIsVisibleOnSeason9()
    {
        var settingsPath = Path.Combine(this._tempDir, "quirks.json");
        File.WriteAllText(settingsPath, "{\"s6S9Quirks\":{\"pentagramUnlimitedTrades\":false,\"legacyManaShieldAndSwellLifeUncapped\":false}}");

        var hubOn = new EffectiveFeaturePolicyState(
            FeaturePolicyStatus.Valid,
            IsVerified: true,
            EnforceFeatureGates: true,
            GlobalDisable: Array.Empty<string>(),
            EnabledFeatures: [QuirksAndFunAdminService.S6S9QuirksHubKey],
            DisabledFeatures: Array.Empty<string>(),
            Revision: 1,
            IssuedAt: DateTimeOffset.UtcNow.AddMinutes(-1),
            ExpiresAt: DateTimeOffset.UtcNow.AddDays(1),
            Message: "ok");

        var service = new QuirksAndFunAdminService(settingsPath, () => hubOn);
        var loaded = service.LoadState().S6S9Quirks;
        Assert.That(loaded.PentagramUnlimitedTrades, Is.True);

        // Saving another toggle on Season 9 keeps PentagramUnlimitedTrades = true.
        loaded.LegacyManaShieldAndSwellLifeUncapped = true;
        var saved = service.TrySaveS6S9Quirks(loaded, "s9", isVi: false, out var error);
        Assert.That(saved, Is.True, error);
        Assert.That(service.LoadState().S6S9Quirks.PentagramUnlimitedTrades, Is.True);

        // Switch is visible on SeasonQuirksAndRules for s9.
        using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddSingleton<HNMO.Web.Shared.Services.NavigationHistory>();
        ctx.Services.AddSingleton(service);
        var cut = ctx.Render<SeasonQuirksAndRules>(p => p.Add(c => c.SeasonCode, "s9"));
        Assert.That(cut.Find("#s69-pentagram-unlimited"), Is.Not.Null);
    }
}
