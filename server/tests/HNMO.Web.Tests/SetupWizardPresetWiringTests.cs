// <copyright file="SetupWizardPresetWiringTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Web.AdminPanel.Services;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using NUnit.Framework;

/// <summary>
/// Unit tests for <c>SO-AE-01..02</c>: Setup Wizard preset/season/config wiring,
/// Classic AutoPlay=OFF lock, custom server name validation, undo/draft isolation,
/// and atomic <c>host-setup-checklist.json</c> persistence and resume.
/// </summary>
[TestFixture]
public sealed class SetupWizardPresetWiringTests
{
    private DirectoryInfo _tempDir = null!;
    private string _checklistPath = null!;

    /// <summary>Creates an isolated temporary directory for each test.</summary>
    [SetUp]
    public void SetUp()
    {
        this._tempDir = Directory.CreateTempSubdirectory("hnmo-setup-preset-tests-");
        this._checklistPath = Path.Combine(this._tempDir.FullName, SetupWizardService.SharedChecklistFileName);
    }

    /// <summary>Deletes the isolated temporary directory after each test.</summary>
    [TearDown]
    public void TearDown()
    {
        if (this._tempDir.Exists)
        {
            this._tempDir.Delete(recursive: true);
        }
    }

    /// <summary>Classic 0.97d enforces AutoPlay=OFF and locks it, while S6, S9, and Arena allow AutoPlay.</summary>
    [Test]
    public void ClassicSeasonLocksAutoPlayOffWhileS6S9ArenaAllowAutoPlay()
    {
        var classicPolicy = SetupWizardSeasonsAdapter.ResolveAutoPlayPolicy("classic", requestedAutoPlay: true);
        Assert.That(classicPolicy.SeasonKey, Is.EqualTo(HnmoSeasonInstance.Classic));
        Assert.That(classicPolicy.AutoPlayEnabled, Is.False);
        Assert.That(classicPolicy.AutoPlayLockedOff, Is.True);
        Assert.That(classicPolicy.LockReasonEn, Is.Not.Null.And.Not.Empty);
        Assert.That(classicPolicy.LockReasonVi, Is.Not.Null.And.Not.Empty);

        var classicErrorsEn = SetupWizardSeasonsAdapter.ValidateAutoPlaySelection("CLASSIC", requestedAutoPlay: true, isVi: false);
        var classicErrorsVi = SetupWizardSeasonsAdapter.ValidateAutoPlaySelection(" classic ", requestedAutoPlay: true, isVi: true);
        Assert.That(classicErrorsEn, Is.Not.Empty);
        Assert.That(classicErrorsEn[0], Does.Contain("AutoPlay"));
        Assert.That(classicErrorsVi, Is.Not.Empty);
        Assert.That(classicErrorsVi[0], Does.Contain("Classic"));

        foreach (var season in new[] { HnmoSeasonInstance.SeasonSix, HnmoSeasonInstance.SeasonNine, HnmoSeasonInstance.Arena })
        {
            var enabledPolicy = SetupWizardSeasonsAdapter.ResolveAutoPlayPolicy(season, requestedAutoPlay: true);
            Assert.That(enabledPolicy.SeasonKey, Is.EqualTo(season));
            Assert.That(enabledPolicy.AutoPlayEnabled, Is.True);
            Assert.That(enabledPolicy.AutoPlayLockedOff, Is.False);
            Assert.That(SetupWizardSeasonsAdapter.ValidateAutoPlaySelection(season, requestedAutoPlay: true, isVi: false), Is.Empty);

            var disabledPolicy = SetupWizardSeasonsAdapter.ResolveAutoPlayPolicy(season, requestedAutoPlay: false);
            Assert.That(disabledPolicy.AutoPlayEnabled, Is.False);
            Assert.That(disabledPolicy.AutoPlayLockedOff, Is.False);
        }
    }

    /// <summary>Adapter rejects enabling AutoPlay on Classic before mutating HostSettings.</summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    public async Task SeasonsAdapterSaveWithAutoPlayRejectsClassicAutoPlayOn()
    {
        var settings = new HostSettings { SeasonSixEnabled = false, ClassicEnabled = true };
        var settingsService = new Mock<IHostSettingsService>(MockBehavior.Strict);
        var admission = new Mock<ISeasonAdmissionService>(MockBehavior.Strict);
        var adapter = new SetupWizardSeasonsAdapter(settingsService.Object, admission.Object);

        var draft = new SetupWizardSeasonsDraft
        {
            SeasonSixEnabled = false,
            ClassicEnabled = true,
        };
        var checklist = new SetupWizardChecklistState();

        var result = await adapter.SaveWithAutoPlayAsync(
            draft,
            checklist,
            defaultSeason: HnmoSeasonInstance.Classic,
            requestedAutoPlay: true,
            isVi: false);

        Assert.That(result.Errors, Is.Not.Empty);
        Assert.That(result.AutoPlayPolicy.AutoPlayEnabled, Is.False);
        Assert.That(result.AutoPlayPolicy.AutoPlayLockedOff, Is.True);
        settingsService.VerifyNoOtherCalls();
        _ = settings;
    }

    /// <summary>Rejects default "HenryN Mu Online", "HNMO", blank, and out-of-range names (outside 3–40 chars) in EN &amp; VI; accepts valid custom names and existing longer legacy names.</summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    public async Task CustomServerNameValidationRejectsDefaultAndInvalidNamesAndAcceptsValidName()
    {
        Assert.That(SetupWizardService.ValidateCustomServerName(string.Empty, isVi: false), Is.Not.Empty);
        Assert.That(SetupWizardService.ValidateCustomServerName("   ", isVi: true), Is.Not.Empty);
        Assert.That(SetupWizardService.ValidateCustomServerName("AB", isVi: false), Is.Not.Empty);
        Assert.That(SetupWizardService.ValidateCustomServerName(new string('X', 41), isVi: true), Is.Not.Empty);
        Assert.That(SetupWizardService.ValidateCustomServerName("HNMO", isVi: false), Is.Not.Empty);

        var defaultEn = SetupWizardService.ValidateCustomServerName("  henryn mu online  ", isVi: false);
        var defaultVi = SetupWizardService.ValidateCustomServerName(HostBrandSettings.DefaultName, isVi: true);
        Assert.That(defaultEn, Is.Not.Empty);
        Assert.That(defaultEn[0], Does.Contain(HostBrandSettings.DefaultName));
        Assert.That(defaultVi, Is.Not.Empty);
        Assert.That(defaultVi[0], Does.Contain(HostBrandSettings.DefaultName));

        Assert.That(SetupWizardService.ValidateCustomServerName("Lorencia Legends", isVi: false), Is.Empty);
        Assert.That(SetupWizardService.ValidateCustomServerName("ABC", isVi: true), Is.Empty);
        Assert.That(SetupWizardService.ValidateCustomServerName(new string('M', 40), isVi: false), Is.Empty);

        var legacyLong = new string('L', 45);
        Assert.That(SetupWizardService.ValidateCustomServerName(legacyLong, isVi: false, existingSavedName: legacyLong), Is.Empty);

        var service = this.CreateService();
        var rejectedBrand = await service.SaveStep1BrandAsync(
            new SetupWizardBrandDraft { Name = HostBrandSettings.DefaultName },
            isVi: false);
        Assert.That(rejectedBrand, Is.Not.Empty);

        var acceptedBrand = await service.SaveStep1BrandAsync(
            new SetupWizardBrandDraft { Name = "Lorencia Legends", ShortDescription = "Season 6.3" },
            isVi: false);
        Assert.That(acceptedBrand, Is.Empty);
    }

    /// <summary>1-click difficulty and shop presets apply deterministic settings, and Undo restores the baseline snapshot.</summary>
    [Test]
    public void DifficultyAndShopPresetsApplyDeterministicallyAndUndoRestoresBaseline()
    {
        var service = this.CreateService();
        var session = service.CreatePresetSession();

        Assert.That(session.Draft.PresetId, Is.EqualTo(SetupWizardDifficultyPresets.Medium));
        Assert.That(session.Draft.ShopPreset, Is.EqualTo(SetupWizardShopPresets.OriginalPlus0));
        Assert.That(session.CanUndo, Is.False);

        var applyEasyErrors = session.ApplyDifficultyPreset("easy");
        Assert.That(applyEasyErrors, Is.Empty);
        Assert.That(session.CanUndo, Is.True);
        Assert.That(session.Draft.PresetId, Is.EqualTo(SetupWizardDifficultyPresets.Easy));
        Assert.That(session.Draft.ExperienceMultiplier, Is.EqualTo(50.0));
        Assert.That(session.Draft.DropRateMultiplier, Is.EqualTo(3.0));
        Assert.That(session.Draft.ResetLevel, Is.EqualTo(300));
        Assert.That(session.Draft.StartingCoins, Is.EqualTo(5000));

        Assert.That(session.UndoLastPresetApply(), Is.True);
        Assert.That(session.CanUndo, Is.False);
        Assert.That(session.Draft.PresetId, Is.EqualTo(SetupWizardDifficultyPresets.Medium));
        Assert.That(session.Draft.ExperienceMultiplier, Is.EqualTo(15.0));

        var applyComboErrors = session.ApplyPresets("hard", "balanced_shop");
        Assert.That(applyComboErrors, Is.Empty);
        Assert.That(session.Draft.PresetId, Is.EqualTo(SetupWizardDifficultyPresets.Hard));
        Assert.That(session.Draft.ExperienceMultiplier, Is.EqualTo(3.0));
        Assert.That(session.Draft.ResetLevel, Is.EqualTo(400));
        Assert.That(session.Draft.ShopPreset, Is.EqualTo(SetupWizardShopPresets.BalancedShop));
        Assert.That(session.Draft.MaxShopItemLevel, Is.EqualTo(3));
        Assert.That(session.Draft.StarterBoxesInShops, Is.True);

        Assert.That(session.ApplyShopPreset("custom"), Is.Empty);
        Assert.That(session.Draft.ShopPreset, Is.EqualTo(SetupWizardShopPresets.Custom));
        Assert.That(session.Draft.JewelsInShops, Is.True);

        Assert.That(session.UndoLastPresetApply(), Is.True);
        Assert.That(session.Draft.ShopPreset, Is.EqualTo(SetupWizardShopPresets.BalancedShop));
        Assert.That(session.Draft.JewelsInShops, Is.False);

        // Persisted file was never created during draft/undo operations.
        Assert.That(File.Exists(this._checklistPath), Is.False);
    }

    /// <summary>Back / draft isolation prevents mutating saved checklist until Save succeeds.</summary>
    [Test]
    public void DraftIsolationAndRevertDoNotMutateSavedChecklistUntilSave()
    {
        var service = this.CreateService();
        var initialSession = service.CreatePresetSession();
        initialSession.Draft.AuthMode = "local";
        initialSession.Draft.ServerName = "Noria Prime";
        Assert.That(initialSession.ApplyPresets("medium", "original_plus0"), Is.Empty);
        Assert.That(initialSession.SelectSeason(HnmoSeasonInstance.SeasonSix, requestedAutoPlay: true), Is.Empty);
        Assert.That(initialSession.Save(), Is.Empty);

        var nextSession = service.CreatePresetSession();
        Assert.That(nextSession.ApplyPresets("easy", "balanced_shop"), Is.Empty);
        nextSession.Draft.ServerName = "Temporary Unsaved Name";
        Assert.That(nextSession.SelectSeason(HnmoSeasonInstance.SeasonNine, requestedAutoPlay: false), Is.Empty);

        // Persisted state on disk must still reflect the previously saved values.
        var onDiskBeforeSave = service.LoadPresetChecklist();
        Assert.That(onDiskBeforeSave.ServerName, Is.EqualTo("Noria Prime"));
        Assert.That(onDiskBeforeSave.PresetId, Is.EqualTo(SetupWizardDifficultyPresets.Medium));
        Assert.That(onDiskBeforeSave.ShopPreset, Is.EqualTo(SetupWizardShopPresets.OriginalPlus0));
        Assert.That(onDiskBeforeSave.DefaultSeason, Is.EqualTo(HnmoSeasonInstance.SeasonSix));
        Assert.That(onDiskBeforeSave.AutoPlayEnabled, Is.True);

        // Failed Save (e.g. default server name) must not mutate persisted state.
        nextSession.Draft.ServerName = HostBrandSettings.DefaultName;
        Assert.That(nextSession.Save(), Is.Not.Empty);
        Assert.That(service.LoadPresetChecklist().ServerName, Is.EqualTo("Noria Prime"));

        // RevertDraft (Back) restores the persisted baseline cleanly.
        nextSession.RevertDraft();
        Assert.That(nextSession.Draft.ServerName, Is.EqualTo("Noria Prime"));
        Assert.That(nextSession.Draft.PresetId, Is.EqualTo(SetupWizardDifficultyPresets.Medium));
        Assert.That(nextSession.Draft.DefaultSeason, Is.EqualTo(HnmoSeasonInstance.SeasonSix));
        Assert.That(nextSession.Draft.AutoPlayEnabled, Is.True);
    }

    /// <summary>Existing host-setup-checklist.json is persisted atomically and resumed cleanly without losing checklist flags.</summary>
    [Test]
    public void HostSetupChecklistPersistsAndResumesPresetFieldsAndChecklistState()
    {
        var service = this.CreateService();
        service.SaveChecklist(new SetupWizardChecklistState
        {
            WebAddress = true,
            Email = true,
            CurrentStep = 3,
            WizardCompleted = false,
        });

        var session = service.CreatePresetSession();
        session.Draft.AuthMode = "hub";
        session.Draft.ServerName = "Devias Citadel";
        Assert.That(session.ApplyPresets("hard", "original_plus0"), Is.Empty);
        Assert.That(session.SelectSeason(HnmoSeasonInstance.Classic, requestedAutoPlay: false), Is.Empty);
        Assert.That(session.Save(), Is.Empty);

        // Verify JSON file on disk has exact expected keys and no leftover .tmp files.
        Assert.That(Directory.GetFiles(this._tempDir.FullName, "*.tmp"), Is.Empty);
        using var doc = JsonDocument.Parse(File.ReadAllText(this._checklistPath));
        Assert.That(doc.RootElement.GetProperty("authMode").GetString(), Is.EqualTo("hub"));
        Assert.That(doc.RootElement.GetProperty("presetId").GetString(), Is.EqualTo("hard"));
        Assert.That(doc.RootElement.GetProperty("shopPreset").GetString(), Is.EqualTo("original_plus0"));
        Assert.That(doc.RootElement.GetProperty("serverName").GetString(), Is.EqualTo("Devias Citadel"));
        Assert.That(doc.RootElement.GetProperty("defaultSeason").GetString(), Is.EqualTo("classic"));
        Assert.That(doc.RootElement.GetProperty("autoPlayEnabled").GetBoolean(), Is.False);

        // Verify existing SetupWizardChecklistState fields were preserved and updated.
        var resumedChecklist = service.LoadChecklist();
        Assert.That(resumedChecklist.WebAddress, Is.True);
        Assert.That(resumedChecklist.Email, Is.True);
        Assert.That(resumedChecklist.CurrentStep, Is.EqualTo(3));
        Assert.That(resumedChecklist.GameName, Is.True);
        Assert.That(resumedChecklist.Seasons, Is.True);
        Assert.That(resumedChecklist.ClassicSelected, Is.True);

        // Verify a fresh service instance resumes all preset fields cleanly.
        var freshService = this.CreateService();
        var resumedPresets = freshService.LoadPresetChecklist();
        Assert.That(resumedPresets.AuthMode, Is.EqualTo("hub"));
        Assert.That(resumedPresets.PresetId, Is.EqualTo("hard"));
        Assert.That(resumedPresets.ShopPreset, Is.EqualTo("original_plus0"));
        Assert.That(resumedPresets.ServerName, Is.EqualTo("Devias Citadel"));
        Assert.That(resumedPresets.DefaultSeason, Is.EqualTo("classic"));
        Assert.That(resumedPresets.AutoPlayEnabled, Is.False);
        Assert.That(resumedPresets.AutoPlayLockedOff, Is.True);
        Assert.That(resumedPresets.ExperienceMultiplier, Is.EqualTo(3.0));
        Assert.That(resumedPresets.MaxShopItemLevel, Is.EqualTo(0));
    }

    /// <summary>When saving the game configuration fails, the season must not be marked as difficulty-applied.</summary>
    [Test]
    public async Task ApplyDifficultyDoesNotMarkSeasonDoneWhenSaveFailsAsync()
    {
        var inMem = new HNMO.Persistence.InMemory.InMemoryPersistenceContextProvider();
        using var setupCtx = inMem.CreateNewContext();
        var gameConfig = setupCtx.CreateNew<HNMO.DataModel.Configuration.GameConfiguration>();
        gameConfig.ExperienceRate = 1.0f;

        var failingContext = new Moq.Mock<HNMO.Persistence.IContext>();
        failingContext.Setup(c => c.GetAsync<HNMO.DataModel.Configuration.GameConfiguration>(Moq.It.IsAny<System.Threading.CancellationToken>()))
            .ReturnsAsync([gameConfig]);
        failingContext.Setup(c => c.SaveChangesAsync(Moq.It.IsAny<System.Threading.CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("Simulated DB save failure"));

        var playerContext = new Moq.Mock<HNMO.Persistence.IPlayerContext>();
        playerContext.Setup(p => p.HasRealCharactersAsync(Moq.It.IsAny<System.Threading.CancellationToken>())).ReturnsAsync(false);

        var persistence = new Moq.Mock<HNMO.Persistence.IPersistenceContextProvider>();
        persistence.Setup(p => p.CreateNewContext()).Returns(failingContext.Object);
        persistence.Setup(p => p.CreateNewPlayerContext(Moq.It.IsAny<HNMO.DataModel.Configuration.GameConfiguration>()))
            .Returns(playerContext.Object);

        var services = new ServiceCollection()
            .AddSingleton(persistence.Object)
            .BuildServiceProvider();
        var service = new SetupWizardService(
            services,
            checklistBackendOverride: new InMemoryHnmoPlayerStateRowBackend(),
            sharedChecklistPath: this._checklistPath);

        Assert.ThrowsAsync<InvalidOperationException>(() => service.ApplyInitialChoicesAsync(
            ConfigHelperPresetService.ProgressionPresets[0].Id,
            string.Empty,
            string.Empty,
            isVi: false));

        var checklist = service.LoadChecklist();
        Assert.That(checklist.DifficultyAppliedSeasons, Does.Not.Contain(HNMO.Interfaces.HnmoSeasonInstance.Current));
    }

    private SetupWizardService CreateService()
    {
        var services = new ServiceCollection().BuildServiceProvider();
        var backend = new InMemoryHnmoPlayerStateRowBackend();
        return new SetupWizardService(
            services,
            checklistBackendOverride: backend,
            sharedChecklistPath: this._checklistPath);
    }
}
