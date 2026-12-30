// <copyright file="ConfigHelperMasterIntegrationTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Globalization;
using System.IO;
using System.Security.Claims;
using System.Text.Json.Nodes;
using System.Threading;
using Bunit;
using HNMO.AttributeSystem;
using HNMO.DataModel.Attributes;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.Attributes;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.Toast;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>
/// End-to-end integration and EN/VI parity verification suite (<c>UX-RAW-16</c>) covering
/// all 10 <c>/config-helper</c> modules (<c>UX-RAW-01..10</c>), Master Hub (<c>UX-RAW-11</c>),
/// Preset I/O (<c>UX-RAW-12</c>), Conflict Evaluator (<c>UX-RAW-13</c>),
/// Season Applicability Matrix (<c>UX-RAW-14</c>), and Atomic Rollback Journal (<c>UX-RAW-15</c>).
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class ConfigHelperMasterIntegrationTests
{
    private CultureInfo _previousCulture = null!;

    /// <summary>Sets culture to English before each test.</summary>
    [SetUp]
    public void SetUp()
    {
        this._previousCulture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
    }

    /// <summary>Restores original UI culture after each test.</summary>
    [TearDown]
    public void TearDown()
    {
        CultureInfo.CurrentUICulture = this._previousCulture;
    }

    /// <summary>
    /// Verifies <c>UX-RAW-14</c> season-applicability filtering across <c>Classic</c>, <c>S2</c>,
    /// <c>S6.3</c>, <c>S9</c>, and <c>Arena</c> in both service matrix/catalog and rendered bUnit UI.
    /// </summary>
    [Test]
    public async Task MasterPipelineSeasonApplicabilityMatrixAndUiGuardAcrossAllFiveRealmsAsync()
    {
        var allSeasons = new[]
        {
            ConfigHelperSeasonApplicabilityMatrix.SeasonClassic,
            ConfigHelperSeasonApplicabilityMatrix.SeasonTwo,
            ConfigHelperSeasonApplicabilityMatrix.SeasonSix,
            ConfigHelperSeasonApplicabilityMatrix.SeasonNine,
            ConfigHelperSeasonApplicabilityMatrix.SeasonArena,
        };

        // 1. Service matrix & Master Hub catalog filtering across all 5 seasons.
        foreach (var season in allSeasons)
        {
            for (var section = 1; section <= 11; section++)
            {
                Assert.That(
                    ConfigHelperSeasonApplicabilityMatrix.IsSectionApplicable(section, season),
                    Is.True,
                    $"Section {section} must apply to {season}.");
            }

            var isS9 = season == ConfigHelperSeasonApplicabilityMatrix.SeasonNine;
            var isClassicOrS2 = season is ConfigHelperSeasonApplicabilityMatrix.SeasonClassic
                or ConfigHelperSeasonApplicabilityMatrix.SeasonTwo;
            var isS63OrS9 = season is ConfigHelperSeasonApplicabilityMatrix.SeasonSix
                or ConfigHelperSeasonApplicabilityMatrix.SeasonNine;

            Assert.That(ConfigHelperSeasonApplicabilityMatrix.IsSectionApplicable(12, season), Is.EqualTo(isS9));
            Assert.That(
                ConfigHelperSeasonApplicabilityMatrix.IsApplicable(ConfigHelperSeasonApplicabilityMatrix.ControlPentagramMuun, season),
                Is.EqualTo(isS9));
            Assert.That(
                ConfigHelperSeasonApplicabilityMatrix.IsApplicable(ConfigHelperSeasonApplicabilityMatrix.ControlMasterSkill, season),
                Is.EqualTo(isS63OrS9));
            Assert.That(
                ConfigHelperSeasonApplicabilityMatrix.IsApplicable(ConfigHelperSeasonApplicabilityMatrix.ControlGens, season),
                Is.EqualTo(!isClassicOrS2));

            var visibleSections = ConfigHelperPresetService.GetVisibleMasterHubSections(season);
            Assert.That(visibleSections.Any(s => s.SectionNumber == 12), Is.EqualTo(isS9));

            var catalogEntries = ConfigHelperPresetService.SearchPresetCatalog(null, season);
            Assert.That(catalogEntries.Any(e => e.IsSeasonNineOnly), Is.EqualTo(isS9));
            Assert.That(catalogEntries.Any(e => e.IsGensOnly), Is.EqualTo(!isClassicOrS2));
        }

        // 2. Rendered bUnit /config-helper UI across all 5 realms + hide-non-applicable toggle in EN & VI.
        var provider = new InMemoryPersistenceContextProvider();
        GameConfiguration config;
        using (var setup = provider.CreateNewContext())
        {
            config = CreateSampleConfiguration(setup);
            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        using var ctx = CreateBunitContext(provider, config, out _);
        ctx.Services.AddSingleton(new AdminPanelSeason(HnmoSeasonInstance.SeasonSix));

        var page = ctx.Render<ConfigHelper>();
        page.WaitForElement("#ch-season-applicability-bar", TimeSpan.FromSeconds(5));
        AssertNoGitHubUrls(page.Markup);

        foreach (var season in allSeasons)
        {
            Assert.That(page.Find($"#ch-season-pill-{season}"), Is.Not.Null);
        }

        for (var i = 1; i <= 12; i++)
        {
            Assert.That(page.Find($"#ch-section-{i}-season-badge"), Is.Not.Null);
        }

        // Classic: Gens, Master Skill, S9 Pentagram/Muun disabled.
        page.Find("#ch-season-guard-select").Change(ConfigHelperSeasonApplicabilityMatrix.SeasonClassic);
        Assert.That(page.FindAll("#ch-gens-disabled-guard"), Has.Count.EqualTo(1));
        Assert.That(page.FindAll("#ch-prog-master-disabled-guard"), Has.Count.EqualTo(1));
        Assert.That(page.FindAll("#ch-s9-disabled-guard"), Has.Count.EqualTo(1));
        Assert.That(page.Find("#ch-s9-disabled-master-cap").HasAttribute("disabled"), Is.True);

        // Hide non-applicable toggle removes #section-12 on Classic, then restores when unchecked.
        page.Find("#ch-season-hide-non-applicable").Change(true);
        Assert.That(page.FindAll("#section-12"), Is.Empty);
        page.Find("#ch-season-hide-non-applicable").Change(false);
        Assert.That(page.FindAll("#section-12"), Has.Count.EqualTo(1));

        // S2: Gens, Master Skill, S9 Pentagram/Muun disabled.
        page.Find("#ch-season-guard-select").Change(ConfigHelperSeasonApplicabilityMatrix.SeasonTwo);
        Assert.That(page.FindAll("#ch-gens-disabled-guard"), Has.Count.EqualTo(1));
        Assert.That(page.Find("#ch-gens-disabled-min-lvl").HasAttribute("disabled"), Is.True);
        Assert.That(page.FindAll("#ch-prog-master-disabled-guard"), Has.Count.EqualTo(1));
        Assert.That(page.Find("#ch-prog-master-exp-disabled").HasAttribute("disabled"), Is.True);
        Assert.That(page.FindAll("#ch-s9-disabled-guard"), Has.Count.EqualTo(1));

        // Arena: Gens enabled, Master Skill & S9 Pentagram/Muun disabled.
        page.Find("#ch-season-guard-select").Change(ConfigHelperSeasonApplicabilityMatrix.SeasonArena);
        Assert.That(page.FindAll("#ch-gens-section"), Has.Count.EqualTo(1));
        Assert.That(page.FindAll("#ch-prog-master-disabled-guard"), Has.Count.EqualTo(1));
        Assert.That(page.FindAll("#ch-s9-disabled-guard"), Has.Count.EqualTo(1));

        // S6.3: Gens & Master Skill enabled, S9 Pentagram/Muun disabled.
        page.Find("#ch-season-guard-select").Change(ConfigHelperSeasonApplicabilityMatrix.SeasonSix);
        Assert.That(page.FindAll("#ch-gens-section"), Has.Count.EqualTo(1));
        Assert.That(page.FindAll("#ch-prog-master-exp-wrap"), Has.Count.EqualTo(1));
        Assert.That(page.FindAll("#ch-s9-disabled-guard"), Has.Count.EqualTo(1));

        // S9: All 12 sections & sub-controls enabled.
        page.Find("#ch-season-guard-select").Change(ConfigHelperSeasonApplicabilityMatrix.SeasonNine);
        Assert.That(page.FindAll("#ch-gens-section"), Has.Count.EqualTo(1));
        Assert.That(page.FindAll("#ch-prog-master-exp-wrap"), Has.Count.EqualTo(1));
        Assert.That(page.FindAll("#ch-s9-tuning-section"), Has.Count.EqualTo(1));
        Assert.That(page.FindAll("#ch-s9-disabled-guard"), Is.Empty);

        // VI rendering check.
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
        var pageVi = ctx.Render<ConfigHelper>();
        pageVi.WaitForElement("#ch-season-applicability-bar", TimeSpan.FromSeconds(5));
        Assert.That(pageVi.Find("#ch-section-12-season-badge").TextContent, Does.Contain("Chỉ S9"));
        Assert.That(pageVi.Find("#ch-s9-disabled-reason").TextContent, Does.Contain("Season 9"));
        AssertNoGitHubUrls(pageVi.Markup);
    }

    /// <summary>
    /// Verifies <c>UX-RAW-12</c> end-to-end preset export from modified state across all 10 modules,
    /// secret-key rejection, strict bounds rejection, EN/VI diff preview, and UI apply.
    /// </summary>
    [Test]
    public async Task MasterPipelinePresetExportImportSecretAndBoundsValidationAndUiApplyAsync()
    {
        var baseline = CreateBaselineDocument();
        var modifiedAllModules = CreateModifiedDocumentForAllTenModules(baseline);

        // 1. Export & round-trip across all 10 helper modules.
        var exportedJson = ConfigHelperPresetService.ExportPresetJson(modifiedAllModules);
        Assert.That(ConfigHelperPresetService.FindSecretKeyViolation(exportedJson), Is.Null);
        AssertNoGitHubUrls(exportedJson);

        var reimported = ConfigHelperPresetService.ImportPresetJson(exportedJson, isClassic: false, vi: false);
        Assert.That(reimported.IsValid, Is.True, reimported.ErrorMessage);
        Assert.That(reimported.Document, Is.Not.Null);
        Assert.That(ConfigHelperPresetService.ExportPresetJson(reimported.Document!), Is.EqualTo(exportedJson));

        // 2. Secret-key rejection (root & nested) in EN & VI.
        foreach (var forbiddenKey in new[] { "ConnectionString", "Password", "ApiKey", "SecretToken" })
        {
            var rootPoison = JsonNode.Parse(exportedJson)!.AsObject();
            rootPoison[forbiddenKey] = "secret-value";
            Assert.That(ConfigHelperPresetService.ImportPresetJson(rootPoison.ToJsonString(), vi: false).ErrorMessage, Does.Contain(forbiddenKey));
            Assert.That(ConfigHelperPresetService.ImportPresetJson(rootPoison.ToJsonString(), vi: true).ErrorMessage, Does.Contain(forbiddenKey));

            var nestedPoison = JsonNode.Parse(exportedJson)!.AsObject();
            nestedPoison["economy"]!.AsObject()[forbiddenKey] = "nested-secret";
            var nestedRes = ConfigHelperPresetService.ImportPresetJson(nestedPoison.ToJsonString(), vi: false);
            Assert.That(nestedRes.IsValid, Is.False);
            Assert.That(nestedRes.ErrorMessage, Does.Contain(forbiddenKey));
        }

        // 3. Strict bounds rejection without silent clamping.
        var badMana = JsonNode.Parse(exportedJson)!.AsObject();
        badMana["skill"]!.AsObject()["manaMultiplier"] = 99.0;
        Assert.That(ConfigHelperPresetService.ImportPresetJson(badMana.ToJsonString(), vi: false).IsValid, Is.False);

        var badChaos = JsonNode.Parse(exportedJson)!.AsObject();
        badChaos["chaosMix"]!.AsObject()["maxSuccessPercentCap"] = 150;
        Assert.That(ConfigHelperPresetService.ImportPresetJson(badChaos.ToJsonString(), vi: true).IsValid, Is.False);

        var badS9 = JsonNode.Parse(exportedJson)!.AsObject();
        badS9["seasonNine"]!.AsObject()["masterLevelMaxCap"] = 999;
        Assert.That(ConfigHelperPresetService.ImportPresetJson(badS9.ToJsonString(), vi: false).IsValid, Is.False);

        var badSeason = JsonNode.Parse(exportedJson)!.AsObject();
        badSeason["season"] = "s99";
        Assert.That(ConfigHelperPresetService.ImportPresetJson(badSeason.ToJsonString(), vi: false).IsValid, Is.False);

        // 4. EN/VI diff preview across all 10 modules.
        var diff = ConfigHelperPresetService.ComputePresetDiff(baseline, modifiedAllModules);
        Assert.That(diff.Count, Is.GreaterThanOrEqualTo(12));
        foreach (var row in diff)
        {
            Assert.That(row.LocalizedSection(false), Is.Not.Empty);
            Assert.That(row.LocalizedSection(true), Is.Not.Empty);
            Assert.That(row.LocalizedSetting(false), Is.Not.Empty);
            Assert.That(row.LocalizedSetting(true), Is.Not.Empty);
            Assert.That(row.LocalizedDelta(false), Is.Not.Empty);
            Assert.That(row.LocalizedDelta(true), Is.Not.Empty);
        }

        // 5. bUnit /config-helper UI export -> secret rejection -> modified JSON diff preview -> apply -> VI check.
        var provider = new InMemoryPersistenceContextProvider();
        GameConfiguration config;
        using (var setup = provider.CreateNewContext())
        {
            config = CreateSampleConfiguration(setup);
            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        using var ctx = CreateBunitContext(provider, config, out _);
        ctx.Services.AddSingleton(new AdminPanelSeason(HnmoSeasonInstance.SeasonNine));
        var page = ctx.Render<ConfigHelper>();
        page.WaitForElement("#ch-preset-io", TimeSpan.FromSeconds(5));

        page.Find("#ch-io-export").Click();
        var uiExported = page.Find("#ch-io-textarea").GetAttribute("value");
        Assert.That(uiExported, Is.Not.Null.And.Not.Empty);

        var uiPoisoned = JsonNode.Parse(uiExported!)!.AsObject();
        uiPoisoned["ConnectionString"] = "Server=localhost;Password=123";
        page.Find("#ch-io-textarea").Change(uiPoisoned.ToJsonString());
        page.Find("#ch-io-preview").Click();
        Assert.That(page.Find("#ch-io-error").TextContent, Does.Contain("ConnectionString"));

        var uiModified = JsonNode.Parse(uiExported!)!.AsObject();
        uiModified["skill"]!.AsObject()["manaMultiplier"] = 0.65;
        uiModified["drop"]!.AsObject()["itemDropDurationSeconds"] = 120;
        uiModified["chaosMix"]!.AsObject()["maxSuccessPercentCap"] = 90;
        uiModified["progression"]!.AsObject()["experienceRate"] = 25;
        uiModified["securityGuard"]!.AsObject()["preAuthMaxConcurrentPerIp"] = 12;
        uiModified["seasonNine"]!.AsObject()["masterLevelMaxCap"] = 350;

        page.Find("#ch-io-textarea").Change(uiModified.ToJsonString());
        page.Find("#ch-io-preview").Click();
        Assert.That(page.FindAll("#ch-io-error"), Is.Empty);

        var diffTableText = page.Find("#ch-io-diff-table").TextContent;
        Assert.That(diffTableText, Does.Contain("0.65x"));
        Assert.That(diffTableText, Does.Contain("120s"));
        Assert.That(diffTableText, Does.Contain("350"));

        page.Find("#ch-io-apply").Click();
        Assert.That(page.Find("#ch-io-success").TextContent, Does.Contain("6 changed settings"));
        Assert.That(page.Find("#ch-mana-mult").GetAttribute("value"), Is.EqualTo("0.65"));

        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
        var pageVi = ctx.Render<ConfigHelper>();
        pageVi.WaitForElement("#ch-preset-io", TimeSpan.FromSeconds(5));
        pageVi.Find("#ch-io-textarea").Change(uiModified.ToJsonString());
        pageVi.Find("#ch-io-preview").Click();
        Assert.That(pageVi.Find("#ch-io-diff-table").TextContent, Does.Contain("Hệ số Mana"));
        AssertNoGitHubUrls(pageVi.Markup);
    }

    /// <summary>
    /// Verifies <c>UX-RAW-13</c> manual-override &amp; out-of-range conflict detection in EN &amp; VI,
    /// blocking silent overwrite and requiring explicit host confirmation.
    /// </summary>
    [Test]
    public async Task MasterPipelineManualOverrideConflictDetectionAndConfirmationGuardAsync()
    {
        var preset = CreateBaselineDocument();
        var manualWithOutOfRange = preset with
        {
            Skill = preset.Skill with { ManaMultiplier = 9.50 },
            Drop = preset.Drop with { ItemDropDurationSeconds = 999, MoneyDropDurationSeconds = 120 },
            ChaosMix = preset.ChaosMix with { MaxSuccessPercentCap = 90 },
            PvpSiege = preset.PvpSiege with { PvpDamageReductionPercent = 95 },
            SecurityGuard = preset.SecurityGuard with { ExemptLoopback = false },
        };

        var report = ConfigHelperConflictEvaluator.Evaluate(manualWithOutOfRange, preset);
        Assert.That(report.HasConflicts, Is.True);
        Assert.That(report.RequiresConfirmation, Is.True);
        Assert.That(report.HasOutOfRange, Is.True);
        Assert.That(report.OutOfRangeCount, Is.EqualTo(4));

        foreach (var conflict in report.Conflicts)
        {
            var noteEn = conflict.LocalizedImpactNote(false);
            var noteVi = conflict.LocalizedImpactNote(true);
            Assert.That(noteEn, Is.Not.Empty);
            Assert.That(noteVi, Is.Not.Empty.And.Not.EqualTo(noteEn));
            AssertNoGitHubUrls(noteEn);
            AssertNoGitHubUrls(noteVi);
        }

        // bUnit /config-helper conflict banner & overwrite guard in EN and VI.
        var provider = new InMemoryPersistenceContextProvider();
        GameConfiguration config;
        using (var setup = provider.CreateNewContext())
        {
            config = CreateSampleConfiguration(setup);
            config.ItemDropDuration = TimeSpan.FromSeconds(999);
            config.MoneyDropDuration = TimeSpan.FromSeconds(120);
            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        using var ctx = CreateBunitContext(provider, config, out _);
        var page = ctx.Render<ConfigHelper>();
        page.WaitForElement("#ch-conflict-banner", TimeSpan.FromSeconds(5));

        var tableText = page.Find("#ch-conflict-table").TextContent;
        Assert.That(tableText, Does.Contain("999s"));
        Assert.That(tableText, Does.Contain("60s"));
        Assert.That(tableText, Does.Contain("Out of Range"));
        Assert.That(page.Find("#ch-conflict-confirm-apply").HasAttribute("disabled"), Is.True);

        // Silent overwrite is blocked.
        page.Find("#ch-apply-drop-preset").Click();
        Assert.That(page.Find("#ch-status-banner").TextContent, Does.Contain("Confirm Overwrite"));
        Assert.That(config.ItemDropDuration, Is.EqualTo(TimeSpan.FromSeconds(999)));

        // Keep manual preserves overrides.
        page.Find("#ch-conflict-keep-manual").Click();
        Assert.That(config.ItemDropDuration, Is.EqualTo(TimeSpan.FromSeconds(999)));

        // VI conflict banner check.
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
        var pageVi = ctx.Render<ConfigHelper>();
        pageVi.WaitForElement("#ch-conflict-banner", TimeSpan.FromSeconds(5));
        Assert.That(pageVi.Find("#ch-conflict-banner").TextContent, Does.Contain("Ngoài giới hạn"));
        Assert.That(pageVi.Find("#ch-conflict-confirm-apply").TextContent, Does.Contain("Xác nhận ghi đè"));
        AssertNoGitHubUrls(pageVi.Markup);

        // Explicit confirmation succeeds and clears conflict banner.
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        page.Find("#ch-conflict-confirm-overwrite").Change(true);
        Assert.That(page.Find("#ch-conflict-confirm-apply").HasAttribute("disabled"), Is.False);
        page.Find("#ch-conflict-confirm-apply").Click();

        Assert.That(config.ItemDropDuration, Is.EqualTo(TimeSpan.FromSeconds(60)));
        Assert.That(config.MoneyDropDuration, Is.EqualTo(TimeSpan.FromSeconds(45)));
        Assert.That(page.FindAll("#ch-conflict-banner"), Is.Empty);
        Assert.That(page.FindAll("#ch-conflict-none"), Has.Count.EqualTo(1));
    }

    /// <summary>
    /// Verifies <c>UX-RAW-15</c> atomic pre-save snapshot capture, 1-click rollback parity across all 10 modules,
    /// <c>max 20</c> cap, corrupt journal recovery, persisted file round-trip, and UI rollback in EN &amp; VI.
    /// </summary>
    [Test]
    public async Task MasterPipelineAtomicRollbackJournalMultiStepParityCapAndCorruptionRecoveryAsync()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "hnmo-ux-raw-16-journal-" + Guid.NewGuid().ToString("N")[..8]);
        var journalPath = Path.Combine(tempDir, "rollback-journal.json");
        try
        {
            var fixedNow = new DateTimeOffset(2026, 12, 29, 19, 50, 0, TimeSpan.Zero);
            var journal = new ConfigHelperRollbackJournal(journalPath, () => fixedNow);

            var step0 = CreateBaselineDocument();
            var step1 = step0 with { Skill = step0.Skill with { ManaMultiplier = 0.75 } };
            var step2 = CreateModifiedDocumentForAllTenModules(step1);

            journal.RecordApply(step0, "Step 1: Skill", "Bước 1: Kỹ năng", "Applied Skill tuning", "Đã áp dụng Kỹ năng", 1);
            journal.RecordApply(step1, "Step 2: All 10 Modules", "Bước 2: 10 Mô-đun", "Applied All 10 Modules", "Đã áp dụng 10 Mô-đun", 12);

            Assert.That(journal.Count, Is.EqualTo(2));
            Assert.That(Directory.GetFiles(tempDir, "*.tmp"), Is.Empty);

            // Reload from disk and verify exact 1-click rollback parity back to step1, then step0.
            var reloaded = new ConfigHelperRollbackJournal(journalPath);
            Assert.That(reloaded.LastLoadWasCorrupt, Is.False);
            Assert.That(reloaded.Count, Is.EqualTo(2));

            var undo2 = reloaded.RestoreLatest();
            Assert.That(undo2, Is.Not.Null);
            Assert.That(ConfigHelperPresetService.ExportPresetJson(undo2!.PreviousDocument), Is.EqualTo(ConfigHelperPresetService.ExportPresetJson(step1)));

            var undo1 = reloaded.RestoreLatest();
            Assert.That(undo1, Is.Not.Null);
            Assert.That(ConfigHelperPresetService.ExportPresetJson(undo1!.PreviousDocument), Is.EqualTo(ConfigHelperPresetService.ExportPresetJson(step0)));
            Assert.That(reloaded.Count, Is.EqualTo(0));

            // Max 20 history cap.
            for (var i = 1; i <= 25; i++)
            {
                var doc = step0 with { Skill = step0.Skill with { ManaMultiplier = Math.Round(0.5 + (i * 0.05), 2) } };
                reloaded.RecordApply(doc, $"Apply #{i}", $"Áp dụng #{i}", $"S{i}", $"T{i}", i);
            }

            Assert.That(reloaded.Count, Is.EqualTo(ConfigHelperRollbackJournal.DefaultMaxEntries));
            Assert.That(reloaded.Entries[0].PresetLabelEn, Is.EqualTo("Apply #25"));
            Assert.That(reloaded.Entries[^1].PresetLabelEn, Is.EqualTo("Apply #6"));

            // Corrupt journal resilience.
            var corruptPath = Path.Combine(tempDir, "corrupt.json");
            File.WriteAllText(corruptPath, "{ \"schemaVersion\": 1, \"entries\": [ { \"id\": ");
            var corruptJournal = new ConfigHelperRollbackJournal(corruptPath);
            Assert.That(corruptJournal.LastLoadWasCorrupt, Is.True);
            Assert.That(corruptJournal.Count, Is.EqualTo(0));

            // bUnit UI multi-step apply (Skill -> Drop -> Chaos) & 1-click rollback parity in EN & VI.
            var provider = new InMemoryPersistenceContextProvider();
            GameConfiguration config;
            using (var setup = provider.CreateNewContext())
            {
                config = CreateSampleConfiguration(setup);
                await setup.SaveChangesAsync().ConfigureAwait(false);
            }

            var initialMana = ConfigHelperPresetService.FindConsumeRequirement(config.Skills.First(), Stats.CurrentMana)!.MinimumValue;
            var initialDropChance = config.DropItemGroups.First().Chance;
            var initialChaosSuccess = config.Monsters.First(m => m.NpcWindow == NpcWindow.ChaosMachine)
                .ItemCraftings.First().SimpleCraftingSettings!.SuccessPercent;

            using var ctx = CreateBunitContext(provider, config, out _);
            ctx.Services.AddSingleton(new ConfigHelperRollbackJournal(clock: () => fixedNow));
            var page = ctx.Render<ConfigHelper>();
            page.WaitForElement("#ch-rollback-journal", TimeSpan.FromSeconds(5));

            page.Find("#ch-skill-preset-fast-paced").Click();
            page.Find("#ch-apply-skill-preset").Click();
            page.Find("#ch-drop-preset-classic-low").Click();
            page.Find("#ch-apply-drop-preset").Click();
            page.Find("#ch-chaos-preset-high-rate-easy").Click();
            page.Find("#ch-apply-chaos-preset").Click();

            Assert.That(page.Find("#ch-rollback-count").TextContent.Trim(), Is.EqualTo("3 / 20"));

            // 1-click undo #1 -> Chaos restored.
            page.Find("#ch-rollback-latest").Click();
            var restoredChaos = config.Monsters.First(m => m.NpcWindow == NpcWindow.ChaosMachine)
                .ItemCraftings.First().SimpleCraftingSettings!.SuccessPercent;
            Assert.That(restoredChaos, Is.EqualTo(initialChaosSuccess));
            Assert.That(page.Find("#ch-rollback-count").TextContent.Trim(), Is.EqualTo("2 / 20"));

            // 1-click undo #2 -> Drop restored.
            page.Find("#ch-rollback-latest").Click();
            Assert.That(config.DropItemGroups.First().Chance, Is.EqualTo(initialDropChance).Within(0.0001));
            Assert.That(page.Find("#ch-rollback-count").TextContent.Trim(), Is.EqualTo("1 / 20"));

            // 1-click undo #3 -> Skill restored.
            page.Find("#ch-rollback-latest").Click();
            var restoredMana = ConfigHelperPresetService.FindConsumeRequirement(config.Skills.First(), Stats.CurrentMana)!.MinimumValue;
            Assert.That(restoredMana, Is.EqualTo(initialMana));
            Assert.That(page.Find("#ch-rollback-count").TextContent.Trim(), Is.EqualTo("0 / 20"));

            // VI rollback UI check.
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
            var pageVi = ctx.Render<ConfigHelper>();
            pageVi.WaitForElement("#ch-rollback-journal", TimeSpan.FromSeconds(5));
            Assert.That(pageVi.Find("#ch-rollback-latest").TextContent, Does.Contain("Khôi phục Lần Áp dụng Trước"));
            AssertNoGitHubUrls(pageVi.Markup);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    /// <summary>
    /// Verifies 100% EN/VI label &amp; tooltip parity across all 12 sections, all preset catalogs,
    /// applicability tooltips across all 5 seasons, conflict notes, rollback summaries, and 0 GitHub links.
    /// </summary>
    [Test]
    public async Task MasterPipelineEnViLabelTooltipParityAndZeroGitHubLinksAsync()
    {
        // 1. All 12 Master Hub sections.
        Assert.That(ConfigHelperPresetService.MasterHubSections, Has.Count.EqualTo(12));
        foreach (var section in ConfigHelperPresetService.MasterHubSections)
        {
            var en = section.LocalizedTitle(false);
            var vi = section.LocalizedTitle(true);
            Assert.That(en, Is.Not.Empty);
            Assert.That(vi, Is.Not.Empty);
            AssertNoGitHubUrls(en);
            AssertNoGitHubUrls(vi);
        }

        // 2. All preset catalog entries across UX-RAW-01..10.
        Assert.That(ConfigHelperPresetService.CatalogEntries, Is.Not.Empty);
        foreach (var entry in ConfigHelperPresetService.CatalogEntries)
        {
            var catEn = entry.CategoryNameEn;
            var catVi = entry.CategoryNameVi;
            var nameEn = entry.LocalizedPresetName(false);
            var nameVi = entry.LocalizedPresetName(true);
            var descEn = entry.SummaryEn;
            var descVi = entry.SummaryVi;

            Assert.That(catEn, Is.Not.Empty);
            Assert.That(catVi, Is.Not.Empty);
            Assert.That(nameEn, Is.Not.Empty);
            Assert.That(nameVi, Is.Not.Empty.And.Not.EqualTo(nameEn), $"Catalog entry '{entry.EntryId}' preset name must differ in EN vs VI.");
            Assert.That(descEn, Is.Not.Empty);
            Assert.That(descVi, Is.Not.Empty.And.Not.EqualTo(descEn), $"Catalog entry '{entry.EntryId}' description must differ in EN vs VI.");
            AssertNoGitHubUrls(catEn);
            AssertNoGitHubUrls(catVi);
            AssertNoGitHubUrls(nameEn);
            AssertNoGitHubUrls(nameVi);
            AssertNoGitHubUrls(descEn);
            AssertNoGitHubUrls(descVi);
        }

        // 3. All season applicability rules & tooltips across all 5 seasons.
        foreach (var rule in ConfigHelperSeasonApplicabilityMatrix.AllRules)
        {
            Assert.That(rule.LocalizedTitle(false), Is.Not.Empty);
            Assert.That(rule.LocalizedTitle(true), Is.Not.Empty);
            Assert.That(rule.LocalizedBadge(false), Is.Not.Empty);
            Assert.That(rule.LocalizedBadge(true), Is.Not.Empty);

            foreach (var season in ConfigHelperSeasonApplicabilityMatrix.AllSeasons)
            {
                var tipEn = ConfigHelperSeasonApplicabilityMatrix.GetTooltipOrExplanation(rule.RuleId, season.Key, vi: false);
                var tipVi = ConfigHelperSeasonApplicabilityMatrix.GetTooltipOrExplanation(rule.RuleId, season.Key, vi: true);
                Assert.That(tipEn, Is.Not.Empty);
                Assert.That(tipVi, Is.Not.Empty.And.Not.EqualTo(tipEn));
                AssertNoGitHubUrls(tipEn);
                AssertNoGitHubUrls(tipVi);
            }
        }

        // 4. Conflict impact notes across all 12 modules.
        var baseline = CreateBaselineDocument();
        var modified = CreateModifiedDocumentForAllTenModules(baseline);
        var conflictReport = ConfigHelperConflictEvaluator.Evaluate(modified, baseline);
        Assert.That(conflictReport.HasConflicts, Is.True);
        foreach (var c in conflictReport.Conflicts)
        {
            Assert.That(c.LocalizedSection(false), Is.Not.Empty);
            Assert.That(c.LocalizedSection(true), Is.Not.Empty);
            Assert.That(c.LocalizedField(false), Is.Not.Empty);
            Assert.That(c.LocalizedField(true), Is.Not.Empty);
            Assert.That(c.LocalizedImpactNote(false), Is.Not.Empty);
            Assert.That(c.LocalizedImpactNote(true), Is.Not.Empty.And.Not.EqualTo(c.LocalizedImpactNote(false)));
        }

        // 5. Render /config-helper cleanly in both EN and VI on S9 (all 12 sections active).
        var provider = new InMemoryPersistenceContextProvider();
        GameConfiguration config;
        using (var setup = provider.CreateNewContext())
        {
            config = CreateSampleConfiguration(setup);
            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        using var ctx = CreateBunitContext(provider, config, out _);
        ctx.Services.AddSingleton(new AdminPanelSeason(HnmoSeasonInstance.SeasonNine));

        foreach (var lang in new[] { "en", "vi" })
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(lang);
            var page = ctx.Render<ConfigHelper>();
            page.WaitForElement("#ch-master-hub", TimeSpan.FromSeconds(5));
            Assert.That(page.Find("#ch-season-applicability-bar"), Is.Not.Null);
            Assert.That(page.Find("#ch-preset-io"), Is.Not.Null);
            Assert.That(page.Find("#ch-rollback-journal"), Is.Not.Null);

            for (var i = 1; i <= 12; i++)
            {
                Assert.That(page.Find($"#section-{i}"), Is.Not.Null, $"Missing #section-{i} in {lang}.");
            }

            AssertNoGitHubUrls(page.Markup);
        }
    }

    private static void AssertNoGitHubUrls(string content)
    {
        Assert.That(content, Does.Not.Contain(string.Concat("github", ".com")).IgnoreCase);
        Assert.That(content, Does.Not.Contain(string.Concat("github", ".io")).IgnoreCase);
        Assert.That(content, Does.Not.Contain(string.Concat("githubusercontent", ".com")).IgnoreCase);
    }

    private static ConfigHelperPresetService.ConfigHelperPresetDocument CreateBaselineDocument() =>
        new(
            SchemaVersion: ConfigHelperPresetService.PresetJsonSchemaVersion,
            Season: HnmoSeasonInstance.SeasonNine,
            Skill: ConfigHelperPresetService.SkillPresets[0].Options,
            Drop: ConfigHelperPresetService.DropPresets[1].Options,
            ChaosMix: ConfigHelperPresetService.ChaosMixPresets[1].Options,
            Monster: new ConfigHelperPresetService.MonsterTuningOptions(
                ConfigHelperPresetService.MonsterMapScope.AllMaps,
                null,
                1.00,
                1.00,
                1.00),
            Schedule: new ConfigHelperPresetService.ScheduleTuningOptions(
                ConfigHelperPresetService.ScheduleTargetKind.AllEventsAndBosses,
                180,
                new TimeOnly(0, 0)),
            PvpSiege: ConfigHelperPresetService.PvpSiegePresets[0].Options,
            Economy: ConfigHelperPresetService.EconomyPresets[0].Options,
            Progression: ConfigHelperPresetService.ProgressionPresets[0].Options,
            ShopVip: ConfigHelperPresetService.ShopVipPresets[0].Options,
            GuildPartySocial: ConfigHelperPresetService.GuildPartySocialPresets[0].Options,
            SecurityGuard: ConfigHelperPresetService.SecurityGuardPresets[1].Options,
            SeasonNine: ConfigHelperPresetService.SeasonNinePresets[0].Options);

    private static ConfigHelperPresetService.ConfigHelperPresetDocument CreateModifiedDocumentForAllTenModules(
        ConfigHelperPresetService.ConfigHelperPresetDocument baseline) =>
        baseline with
        {
            Skill = baseline.Skill with { ManaMultiplier = 0.75, AbilityMultiplier = 0.80 },
            Drop = baseline.Drop with { DropChanceMultiplier = 1.50, ItemDropDurationSeconds = 90 },
            ChaosMix = baseline.ChaosMix with { MaxSuccessPercentCap = 90 },
            Monster = baseline.Monster with { HealthMultiplier = 1.25 },
            Schedule = baseline.Schedule with { IntervalMinutes = 120 },
            PvpSiege = baseline.PvpSiege with { PvpDamageReductionPercent = 45 },
            Economy = baseline.Economy with { MaxInventoryMoney = 1_500_000_000 },
            Progression = baseline.Progression with { ExperienceRate = 15.0f },
            ShopVip = baseline.ShopVip with { CashShopPriceMultiplier = 0.85 },
            GuildPartySocial = baseline.GuildPartySocial with { GuildMaximumMembers = 60 },
            SecurityGuard = baseline.SecurityGuard with { PreAuthMaxConcurrentPerIp = 12 },
            SeasonNine = baseline.SeasonNine! with { MasterLevelMaxCap = 350 },
        };

    private static BunitContext CreateBunitContext(
        InMemoryPersistenceContextProvider provider,
        GameConfiguration config,
        out Mock<IToastService> toastMock)
    {
        var ctx = new BunitContext();
        ctx.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();

        var source = new Mock<IDataSource<GameConfiguration>>();
        source.Setup(s => s.GetContextAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => provider.CreateNewContext());
        source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(config);
        source.Setup(s => s.DiscardChangesAsync()).Returns(ValueTask.CompletedTask);

        toastMock = new Mock<IToastService>();
        var authProvider = new TestAuthStateProvider();
        var authService = new Mock<IAuthorizationService>();
        authService.Setup(a => a.AuthorizeAsync(It.IsAny<ClaimsPrincipal>(), It.IsAny<object?>(), It.IsAny<string>()))
            .ReturnsAsync(AuthorizationResult.Success());

        ctx.Services.AddSingleton(source.Object);
        ctx.Services.AddSingleton(toastMock.Object);
        ctx.Services.AddSingleton<HNMO.Web.Shared.Services.LoadingOverlayService>();
        ctx.Services.AddSingleton<ILogger<ConfigHelper>>(NullLogger<ConfigHelper>.Instance);
        ctx.Services.AddSingleton<AuthenticationStateProvider>(authProvider);
        ctx.Services.AddSingleton(new AdminPolicyGuard(authProvider, authService.Object));
        return ctx;
    }

    private static GameConfiguration CreateSampleConfiguration(IContext context)
    {
        var config = context.CreateNew<GameConfiguration>();
        config.ItemDropDuration = TimeSpan.FromSeconds(60);
        config.MoneyDropDuration = TimeSpan.FromSeconds(45);
        config.MaximumItemOptionLevelDrop = 4;
        config.ExcellentItemDropLevelDelta = 25;
        config.MaximumInventoryMoney = 2_000_000_000;
        config.MaximumVaultMoney = 2_000_000_000;

        var skill1 = context.CreateNew<Skill>();
        skill1.Number = 1;
        skill1.Name = "Twisting Slash";
        var req1Mana = context.CreateNew<AttributeRequirement>();
        req1Mana.Attribute = Stats.CurrentMana;
        req1Mana.MinimumValue = 20;
        skill1.ConsumeRequirements.Add(req1Mana);
        config.Skills.Add(skill1);

        var jewelGroup = context.CreateNew<DropItemGroup>();
        jewelGroup.Description = "Jewels";
        jewelGroup.ItemType = SpecialItemType.Jewel;
        jewelGroup.Chance = 0.50;
        config.DropItemGroups.Add(jewelGroup);

        var chaosGoblin = context.CreateNew<MonsterDefinition>();
        chaosGoblin.Number = 238;
        chaosGoblin.Designation = "Chaos Goblin";
        chaosGoblin.ObjectKind = NpcObjectKind.PassiveNpc;
        chaosGoblin.NpcWindow = NpcWindow.ChaosMachine;
        var plus10Mix = context.CreateNew<ItemCrafting>();
        plus10Mix.Number = 3;
        plus10Mix.Name = "+10 Item Combination";
        var plus10Settings = context.CreateNew<SimpleCraftingSettings>();
        plus10Settings.SuccessPercent = 50;
        plus10Settings.MaximumSuccessPercent = 75;
        plus10Settings.Money = 2_000_000;
        plus10Mix.SimpleCraftingSettings = plus10Settings;
        chaosGoblin.ItemCraftings.Add(plus10Mix);
        config.Monsters.Add(chaosGoblin);

        var bullFighter = CreateSampleMonster(context, 1, "Bull Fighter", level: 6, hp: 100f, minDmg: 10f, maxDmg: 20f, def: 10f);
        config.Monsters.Add(bullFighter);

        var darkElf = CreateSampleMonster(context, 412, "Dark Elf (Trainee Soldier)", level: 128, hp: 1500000f, minDmg: 800f, maxDmg: 900f, def: 900f);
        darkElf.RespawnDelay = TimeSpan.FromHours(3);
        config.Monsters.Add(darkElf);

        var lorencia = context.CreateNew<GameMapDefinition>();
        lorencia.Number = 0;
        lorencia.Name = "Lorencia";
        var spawn1 = context.CreateNew<MonsterSpawnArea>();
        spawn1.GameMap = lorencia;
        spawn1.MonsterDefinition = bullFighter;
        spawn1.Quantity = 5;
        lorencia.MonsterSpawns.Add(spawn1);
        config.Maps.Add(lorencia);

        return config;
    }

    private static MonsterDefinition CreateSampleMonster(
        IContext context,
        short number,
        string name,
        float level,
        float hp,
        float minDmg,
        float maxDmg,
        float def)
    {
        var monster = context.CreateNew<MonsterDefinition>();
        monster.Number = number;
        monster.Designation = name;
        monster.ObjectKind = NpcObjectKind.Monster;

        AddMonsterAttr(context, monster, Stats.Level, level);
        AddMonsterAttr(context, monster, Stats.MaximumHealth, hp);
        AddMonsterAttr(context, monster, Stats.MinimumPhysBaseDmg, minDmg);
        AddMonsterAttr(context, monster, Stats.MaximumPhysBaseDmg, maxDmg);
        AddMonsterAttr(context, monster, Stats.DefenseBase, def);
        return monster;
    }

    private static void AddMonsterAttr(IContext context, MonsterDefinition monster, AttributeDefinition def, float value)
    {
        var attr = context.CreateNew<MonsterAttribute>();
        attr.AttributeDefinition = def;
        attr.Value = value;
        monster.Attributes.Add(attr);
    }

    private sealed class TestAuthStateProvider : AuthenticationStateProvider
    {
        public override Task<AuthenticationState> GetAuthenticationStateAsync()
        {
            var identity = new ClaimsIdentity([new Claim(ClaimTypes.Name, "admin")], "TestAuth");
            return Task.FromResult(new AuthenticationState(new ClaimsPrincipal(identity)));
        }
    }
}
