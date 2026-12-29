// <copyright file="ConfigHelperTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Globalization;
using System.Security.Claims;
using System.Threading;
using AngleSharp.Html.Parser;
using Bunit;
using HNMO.AttributeSystem;
using HNMO.DataModel.Attributes;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.CastleSiege;
using HNMO.GameLogic.Gens;
using HNMO.GameLogic.PlayerShopCurrencies;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.PlugIns.Escrow;
using HNMO.GameLogic.PlugIns.GameplayRules;
using HNMO.GameLogic.PlugIns.ItemAuction;
using HNMO.GameLogic.PlugIns.ItemMarket;
using HNMO.GameLogic.PlugIns.OfflineTrade;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.GameLogic.PlugIns.WorldBosses;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.Toast;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>
/// Unit and bunit tests for <c>UX-RAW-01</c> (<see cref="ConfigHelperPresetService"/> and <see cref="ConfigHelper"/>).
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class ConfigHelperTests
{
    private CultureInfo _previousCulture = null!;

    /// <summary>Sets culture to English.</summary>
    [SetUp]
    public void SetUp()
    {
        this._previousCulture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
    }

    /// <summary>Restores culture.</summary>
    [TearDown]
    public void TearDown()
    {
        CultureInfo.CurrentUICulture = this._previousCulture;
    }

    /// <summary>Route, policy, nav catalog, and RawEditor recommendation for <see cref="Skill"/> are wired cleanly.</summary>
    [Test]
    public void RoutePolicyNavAndRawEditorRecommendationAreRegistered()
    {
        var routeAttr = typeof(ConfigHelper)
            .GetCustomAttributes(typeof(RouteAttribute), inherit: false)
            .Cast<RouteAttribute>()
            .FirstOrDefault();
        Assert.That(routeAttr?.Template, Is.EqualTo("/config-helper"));

        Assert.That(AdminNavAccess.PolicyFor("config-helper"), Is.EqualTo(AdminPolicies.Administrator));

        var navEntry = AdminNavCatalog.FindByRoute("config-helper");
        Assert.That(navEntry, Is.Not.Null);
        Assert.That(AdminNavCatalog.FindGroupOf("config-helper")?.Id, Is.EqualTo("rules"));
        Assert.That(navEntry!.TitleVi, Is.Not.Empty.And.Not.EqualTo(navEntry.TitleEn));
        Assert.That(navEntry.DescriptionVi, Is.Not.Empty.And.Not.EqualTo(navEntry.DescriptionEn));

        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        var recEn = RawEditorRecommendations.ForType(typeof(Skill), HnmoSeasonInstance.SeasonSix);
        Assert.That(recEn?.Href, Is.EqualTo("config-helper"));
        Assert.That(recEn?.LocalizedTitle, Is.EqualTo("Skill & Drop Config Helper"));

        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
        var recVi = RawEditorRecommendations.ForType(typeof(Skill), HnmoSeasonInstance.SeasonSix);
        Assert.That(recVi?.Href, Is.EqualTo("config-helper"));
        Assert.That(recVi?.LocalizedTitle, Is.EqualTo("Trợ lý cấu hình Kỹ năng & Tỉ lệ rơi"));

        var craftingSettingsRec = RawEditorRecommendations.ForType(typeof(SimpleCraftingSettings), HnmoSeasonInstance.SeasonSix);
        Assert.That(craftingSettingsRec?.Href, Is.EqualTo("config-helper"));
        var monsterAttrRec = RawEditorRecommendations.ForType(typeof(MonsterAttribute), HnmoSeasonInstance.SeasonSix);
        Assert.That(monsterAttrRec?.Href, Is.EqualTo("config-helper"));
    }

    /// <summary>Skill presets provide EN/VI labels, non-mutating previews, and safe clamped application.</summary>
    [Test]
    public void SkillPresetsPreviewAndApplySafely()
    {
        Assert.That(ConfigHelperPresetService.SkillPresets, Has.Count.EqualTo(4));
        foreach (var preset in ConfigHelperPresetService.SkillPresets)
        {
            Assert.That(preset.LocalizedName(false), Is.Not.Empty);
            Assert.That(preset.LocalizedName(true), Is.Not.Empty.And.Not.EqualTo(preset.LocalizedName(false)));
            Assert.That(preset.LocalizedDescription(false), Is.Not.Empty);
            Assert.That(preset.LocalizedDescription(true), Is.Not.Empty.And.Not.EqualTo(preset.LocalizedDescription(false)));
        }

        var provider = new InMemoryPersistenceContextProvider();
        using var setup = provider.CreateNewContext();
        var config = CreateSampleConfiguration(setup);

        var fastPreset = ConfigHelperPresetService.SkillPresets.Single(p => p.Id == "fast-paced");
        var preview = ConfigHelperPresetService.PreviewSkillTuning(config.Skills.ToList(), fastPreset.Options);

        Assert.That(preview.TotalSkills, Is.EqualTo(2));
        Assert.That(preview.SkillsWithMana, Is.EqualTo(2));
        Assert.That(preview.SkillsWithAbility, Is.EqualTo(1));
        Assert.That(preview.SkillsWithBuffDuration, Is.EqualTo(1));
        Assert.That(preview.Samples[0].BeforeMana, Is.EqualTo(20));
        Assert.That(preview.Samples[0].AfterMana, Is.EqualTo(10));

        // Preview must not mutate underlying data
        var manaReqBefore = ConfigHelperPresetService.FindConsumeRequirement(config.Skills.First(), Stats.CurrentMana)!;
        Assert.That(manaReqBefore.MinimumValue, Is.EqualTo(20));

        var applyResult = ConfigHelperPresetService.ApplySkillTuning(config.Skills.ToList(), fastPreset.Options);
        Assert.That(applyResult.Success, Is.True);
        Assert.That(applyResult.UpdatedManaCount, Is.EqualTo(2));
        Assert.That(applyResult.UpdatedAbilityCount, Is.EqualTo(1));
        Assert.That(applyResult.UpdatedDurationCount, Is.EqualTo(1));

        Assert.That(manaReqBefore.MinimumValue, Is.EqualTo(10));
        var tinySkill = config.Skills.Last();
        Assert.That(ConfigHelperPresetService.FindConsumeRequirement(tinySkill, Stats.CurrentMana)!.MinimumValue, Is.EqualTo(1));
        Assert.That(tinySkill.MagicEffectDef!.Duration!.ConstantValue!.Value, Is.EqualTo(90f));
    }

    /// <summary>Drop-rate presets filter by scope, clamp at 100%, and optionally update general drop settings.</summary>
    [Test]
    public void DropPresetsPreviewAndApplyWithScopeAndClamping()
    {
        Assert.That(ConfigHelperPresetService.DropPresets, Has.Count.EqualTo(4));
        foreach (var preset in ConfigHelperPresetService.DropPresets)
        {
            Assert.That(preset.LocalizedName(false), Is.Not.Empty);
            Assert.That(preset.LocalizedName(true), Is.Not.Empty.And.Not.EqualTo(preset.LocalizedName(false)));
        }

        var provider = new InMemoryPersistenceContextProvider();
        using var setup = provider.CreateNewContext();
        var config = CreateSampleConfiguration(setup);

        var jewelScopeOptions = new ConfigHelperPresetService.DropTuningOptions(
            DropChanceMultiplier: 2.50,
            Scope: ConfigHelperPresetService.DropPresetScope.JewelsOnly,
            ApplyGeneralDropSettings: true,
            ItemDropDurationSeconds: 90,
            MoneyDropDurationSeconds: 60,
            MaxItemOptionLevel: 7,
            ExcellentDropLevelDelta: 15);

        var preview = ConfigHelperPresetService.PreviewDropTuning(config, jewelScopeOptions);
        Assert.That(preview.TotalGroups, Is.EqualTo(2));
        Assert.That(preview.MatchingGroups, Is.EqualTo(1));
        Assert.That(preview.ClampedAtMaxCount, Is.EqualTo(1));
        Assert.That(preview.Samples[0].AfterChance, Is.EqualTo(1.0));

        var applyResult = ConfigHelperPresetService.ApplyDropTuning(config, jewelScopeOptions);
        Assert.That(applyResult.Success, Is.True);
        Assert.That(applyResult.UpdatedGroupsCount, Is.EqualTo(1));
        Assert.That(applyResult.UpdatedGeneralSettings, Is.True);

        var jewelGroup = config.DropItemGroups.Single(g => g.ItemType == SpecialItemType.Jewel);
        var regularGroup = config.DropItemGroups.Single(g => g.ItemType == SpecialItemType.None);
        Assert.That(jewelGroup.Chance, Is.EqualTo(1.0));
        Assert.That(regularGroup.Chance, Is.EqualTo(0.20));
        Assert.That(config.ItemDropDuration, Is.EqualTo(TimeSpan.FromSeconds(90)));
        Assert.That(config.MoneyDropDuration, Is.EqualTo(TimeSpan.FromSeconds(60)));
        Assert.That(config.MaximumItemOptionLevelDrop, Is.EqualTo((byte)7));
        Assert.That(config.ExcellentItemDropLevelDelta, Is.EqualTo((byte)15));
    }

    /// <summary>Out-of-bounds multipliers, timers, option levels, and single-skill values are rejected with EN/VI errors.</summary>
    [Test]
    public void ValidationRejectsOutOfBoundsInputs()
    {
        var badMana = ConfigHelperPresetService.ValidateSkillTuning(new(0.05, 1.0, 1.0), vi: false);
        Assert.That(badMana.IsValid, Is.False);
        Assert.That(badMana.ErrorMessage, Does.Contain("Mana multiplier"));

        var badDurationVi = ConfigHelperPresetService.ValidateSkillTuning(new(1.0, 1.0, double.NaN), vi: true);
        Assert.That(badDurationVi.IsValid, Is.False);
        Assert.That(badDurationVi.ErrorMessage, Does.Contain("Thời gian buff"));

        var badDropMult = ConfigHelperPresetService.ValidateDropTuning(new(9.0, ConfigHelperPresetService.DropPresetScope.All, false, 60, 45, 4, 25), vi: false);
        Assert.That(badDropMult.IsValid, Is.False);

        var badTimer = ConfigHelperPresetService.ValidateDropTuning(new(1.0, ConfigHelperPresetService.DropPresetScope.All, true, 0, 45, 4, 25), vi: true);
        Assert.That(badTimer.IsValid, Is.False);
        Assert.That(badTimer.ErrorMessage, Does.Contain("giây"));

        var badOptLvl = ConfigHelperPresetService.ValidateDropTuning(new(1.0, ConfigHelperPresetService.DropPresetScope.All, true, 60, 45, 8, 25), vi: false);
        Assert.That(badOptLvl.IsValid, Is.False);

        var provider = new InMemoryPersistenceContextProvider();
        using var setup = provider.CreateNewContext();
        var skill = CreateSampleConfiguration(setup).Skills.First();

        Assert.That(ConfigHelperPresetService.TryUpdateSingleSkill(skill, -1, null, null, out var errMana, vi: false), Is.False);
        Assert.That(errMana, Does.Contain("Mana cost"));

        Assert.That(ConfigHelperPresetService.TryUpdateSingleSkill(skill, null, 60000, null, out var errAg, vi: true), Is.False);
        Assert.That(errAg, Does.Contain("Nội lực"));

        Assert.That(ConfigHelperPresetService.TryUpdateSingleSkill(skill, null, null, 0f, out var errDur, vi: false), Is.False);
        Assert.That(errDur, Does.Contain("Buff duration"));

        var badChaosMult = ConfigHelperPresetService.ValidateChaosMixTuning(new(0.01, 1.0, 85, ConfigHelperPresetService.ChaosMixPresetScope.All), vi: false);
        Assert.That(badChaosMult.IsValid, Is.False);
        Assert.That(badChaosMult.ErrorMessage, Does.Contain("Chaos Mix success"));

        var badChaosCap = ConfigHelperPresetService.ValidateChaosMixTuning(new(1.0, 1.0, 101, ConfigHelperPresetService.ChaosMixPresetScope.All), vi: true);
        Assert.That(badChaosCap.IsValid, Is.False);
        Assert.That(badChaosCap.ErrorMessage, Does.Contain("Trần tỉ lệ"));

        var emptyConfig = setup.CreateNew<GameConfiguration>();
        var badMonsterHp = ConfigHelperPresetService.ValidateMonsterTuning(emptyConfig, new(ConfigHelperPresetService.MonsterMapScope.AllMaps, null, 9.0, 1.0, 1.0), vi: false);
        Assert.That(badMonsterHp.IsValid, Is.False);
        Assert.That(badMonsterHp.ErrorMessage, Does.Contain("Monster HP"));

        var badMonsterMap = ConfigHelperPresetService.ValidateMonsterTuning(emptyConfig, new(ConfigHelperPresetService.MonsterMapScope.SingleMap, 999, 1.0, 1.0, 1.0), vi: true);
        Assert.That(badMonsterMap.IsValid, Is.False);
        Assert.That(badMonsterMap.ErrorMessage, Does.Contain("bản đồ"));
    }

    /// <summary>Chaos Mix presets provide EN/VI labels, non-mutating previews, scope filtering, and safe clamped application.</summary>
    [Test]
    public void ChaosMixPresetsPreviewAndApplySafely()
    {
        Assert.That(ConfigHelperPresetService.ChaosMixPresets, Has.Count.EqualTo(4));
        foreach (var preset in ConfigHelperPresetService.ChaosMixPresets)
        {
            Assert.That(preset.LocalizedName(false), Is.Not.Empty);
            Assert.That(preset.LocalizedName(true), Is.Not.Empty.And.Not.EqualTo(preset.LocalizedName(false)));
            Assert.That(preset.LocalizedDescription(false), Is.Not.Empty);
            Assert.That(preset.LocalizedDescription(true), Is.Not.Empty.And.Not.EqualTo(preset.LocalizedDescription(false)));
        }

        var provider = new InMemoryPersistenceContextProvider();
        using var setup = provider.CreateNewContext();
        var config = CreateSampleConfiguration(setup);

        var friendly = ConfigHelperPresetService.ChaosMixPresets.Single(p => p.Id == "friendly-boost");
        var preview = ConfigHelperPresetService.PreviewChaosMixTuning(config, friendly.Options);

        Assert.That(preview.TotalCraftings, Is.EqualTo(2));
        Assert.That(preview.MatchingCraftings, Is.EqualTo(1));
        Assert.That(preview.Samples[0].BeforeSuccessPercent, Is.EqualTo(50));
        Assert.That(preview.Samples[0].AfterSuccessPercent, Is.EqualTo(68));
        Assert.That(preview.Samples[0].BeforeMaxPercent, Is.EqualTo(75));
        Assert.That(preview.Samples[0].AfterMaxPercent, Is.EqualTo(95));
        Assert.That(preview.Samples[0].BeforeMoney, Is.EqualTo(2_000_000));
        Assert.That(preview.Samples[0].AfterMoney, Is.EqualTo(1_500_000));

        // Preview must not mutate underlying settings
        var goblin = config.Monsters.Single(m => m.NpcWindow == NpcWindow.ChaosMachine);
        var goblinMix = goblin.ItemCraftings.Single().SimpleCraftingSettings!;
        Assert.That(goblinMix.SuccessPercent, Is.EqualTo(50));

        var applyResult = ConfigHelperPresetService.ApplyChaosMixTuning(config, friendly.Options);
        Assert.That(applyResult.Success, Is.True);
        Assert.That(applyResult.UpdatedCraftingsCount, Is.EqualTo(1));
        Assert.That(goblinMix.SuccessPercent, Is.EqualTo(68));
        Assert.That(goblinMix.MaximumSuccessPercent, Is.EqualTo(95));
        Assert.That(goblinMix.Money, Is.EqualTo(1_500_000));

        // Pet trainer mix should remain untouched because scope was ChaosMachineOnly
        var trainer = config.Monsters.Single(m => m.NpcWindow == NpcWindow.PetTrainer);
        Assert.That(trainer.ItemCraftings.Single().SimpleCraftingSettings!.SuccessPercent, Is.EqualTo(60));
    }

    /// <summary>Per-map monster presets classify tiers, deduplicate spawn areas, preview without mutating, and clamp safely.</summary>
    [Test]
    public void MonsterPresetsPreviewAndApplyPerMapSafely()
    {
        Assert.That(ConfigHelperPresetService.MonsterPresets, Has.Count.EqualTo(4));
        foreach (var preset in ConfigHelperPresetService.MonsterPresets)
        {
            Assert.That(preset.LocalizedName(false), Is.Not.Empty);
            Assert.That(preset.LocalizedName(true), Is.Not.Empty.And.Not.EqualTo(preset.LocalizedName(false)));
        }

        var provider = new InMemoryPersistenceContextProvider();
        using var setup = provider.CreateNewContext();
        var config = CreateSampleConfiguration(setup);

        var starterOpts = new ConfigHelperPresetService.MonsterTuningOptions(
            ConfigHelperPresetService.MonsterMapScope.StarterMaps,
            null,
            HealthMultiplier: 2.00,
            DamageMultiplier: 1.50,
            DefenseMultiplier: 0.50);

        var preview = ConfigHelperPresetService.PreviewMonsterTuning(config, starterOpts);
        Assert.That(preview.MatchingMapsCount, Is.EqualTo(1));
        Assert.That(preview.DistinctMonstersCount, Is.EqualTo(1));
        Assert.That(preview.Samples[0].BeforeHealth, Is.EqualTo(100f));
        Assert.That(preview.Samples[0].AfterHealth, Is.EqualTo(200f));
        Assert.That(preview.Samples[0].BeforeMinDamage, Is.EqualTo(10f));
        Assert.That(preview.Samples[0].AfterMinDamage, Is.EqualTo(15f));
        Assert.That(preview.Samples[0].BeforeDefense, Is.EqualTo(10f));
        Assert.That(preview.Samples[0].AfterDefense, Is.EqualTo(5f));

        // Preview must not mutate monster attributes
        var bullFighter = config.Monsters.Single(m => m.Number == 1);
        Assert.That(bullFighter.Attributes.Single(a => a.AttributeDefinition == Stats.MaximumHealth).Value, Is.EqualTo(100f));

        var applyResult = ConfigHelperPresetService.ApplyMonsterTuning(config, starterOpts);
        Assert.That(applyResult.Success, Is.True);
        Assert.That(applyResult.UpdatedMapsCount, Is.EqualTo(1));
        Assert.That(applyResult.UpdatedMonstersCount, Is.EqualTo(1));

        // Scaled once even though Lorencia has 2 spawn areas for Bull Fighter
        Assert.That(bullFighter.Attributes.Single(a => a.AttributeDefinition == Stats.MaximumHealth).Value, Is.EqualTo(200f));
        Assert.That(bullFighter.Attributes.Single(a => a.AttributeDefinition == Stats.MinimumPhysBaseDmg).Value, Is.EqualTo(15f));
        Assert.That(bullFighter.Attributes.Single(a => a.AttributeDefinition == Stats.MaximumPhysBaseDmg).Value, Is.EqualTo(30f));
        Assert.That(bullFighter.Attributes.Single(a => a.AttributeDefinition == Stats.DefenseBase).Value, Is.EqualTo(5f));

        // Endgame monster on Icarus should remain untouched
        var phantomKnight = config.Monsters.Single(m => m.Number == 72);
        Assert.That(phantomKnight.Attributes.Single(a => a.AttributeDefinition == Stats.MaximumHealth).Value, Is.EqualTo(10000f));
    }

    /// <summary>Bunit rendering in EN and VI applies presets, saves via persistence context, has accessible names, and emits 0 GitHub links.</summary>
    [Test]
    public async Task ConfigHelperPageRendersInEnAndViAndSavesPresetsWithoutGitHubLinksAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        GameConfiguration config;
        using (var setup = provider.CreateNewContext())
        {
            config = CreateSampleConfiguration(setup);
            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        foreach (var lang in new[] { "en", "vi" })
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(lang);
            using var ctx = CreateBunitContext(provider, config, out var toastMock);
            var page = ctx.Render<ConfigHelper>();

            page.WaitForElement("#ch-skill-preset-list", TimeSpan.FromSeconds(5));
            Assert.That(page.Markup, Does.Not.Contain(string.Concat("github", ".com")).IgnoreCase);
            Assert.That(page.Markup, Does.Not.Contain(string.Concat("github", ".io")).IgnoreCase);
            Assert.That(page.Markup, Does.Not.Contain(string.Concat("githubusercontent", ".com")).IgnoreCase);

            // Verify accessible names on rendered inputs/selects/buttons/links
            var parser = new HtmlParser();
            var doc = parser.ParseDocument($"<body>{page.Markup}</body>");
            var labelFors = doc.QuerySelectorAll("label[for]")
                .Select(l => l.GetAttribute("for"))
                .Where(f => !string.IsNullOrWhiteSpace(f))
                .ToHashSet(StringComparer.Ordinal);

            foreach (var field in doc.QuerySelectorAll("input, select, textarea"))
            {
                var id = field.GetAttribute("id");
                var hasName = (!string.IsNullOrWhiteSpace(id) && labelFors.Contains(id))
                    || field.Closest("label") is not null
                    || !string.IsNullOrWhiteSpace(field.GetAttribute("aria-label"));
                Assert.That(hasName, Is.True, $"Field missing accessible name: {field.OuterHtml}");
            }

            if (lang == "en")
            {
                Assert.That(page.Find("h1").TextContent, Is.EqualTo("Skill & Drop Config Helper"));
                page.Find("#ch-skill-preset-pvm-friendly").Click();
                page.Find("#ch-apply-skill-preset").Click();
                Assert.That(page.Find("#ch-status-banner").TextContent, Does.Contain("Applied skill preset"));

                page.Find("#ch-drop-preset-mid-rate-event").Click();
                page.Find("#ch-apply-drop-preset").Click();
                Assert.That(page.Find("#ch-status-banner").TextContent, Does.Contain("Applied drop preset"));

                page.Find("#ch-chaos-preset-friendly-boost").Click();
                page.Find("#ch-apply-chaos-preset").Click();
                Assert.That(page.Find("#ch-status-banner").TextContent, Does.Contain("Applied Chaos Mix preset"));

                page.Find("#ch-monster-preset-party-challenge").Click();
                page.Find("#ch-apply-monster-preset").Click();
                Assert.That(page.Find("#ch-status-banner").TextContent, Does.Contain("Applied monster preset"));

                Assert.That(page.Find("#ch-schedule-preset-list").TextContent, Does.Contain("Every 30m"));
                Assert.That(page.Find("#ch-schedule-preset-list").TextContent, Does.Contain("Every 12h"));
                Assert.That(page.Find("#ch-schedule-preview-table").TextContent, Does.Contain("Dark Elf 412"));
                page.Find("#ch-schedule-preset-1h").Click();
                page.Find("#ch-apply-schedule-preset").Click();
                Assert.That(page.Find("#ch-status-banner").TextContent, Does.Contain("Applied schedule / respawn preset"));

                page.Find("#ch-rollback-schedule").Click();
                Assert.That(page.Find("#ch-status-banner").TextContent, Does.Contain("Rolled back"));

                page.Find("#ch-reset-schedule-defaults").Click();
                Assert.That(page.Find("#ch-status-banner").TextContent, Does.Contain("Dark Elf 412 = 3h"));

                Assert.That(page.Find("#ch-pvp-preset-list").TextContent, Does.Contain("Classic Retail"));
                Assert.That(page.Find("#ch-pvp-preset-list").TextContent, Does.Contain("Balanced PvP"));
                Assert.That(page.Find("#ch-pvp-preset-list").TextContent, Does.Contain("Fast Arena"));
                Assert.That(page.FindAll("#ch-gens-section"), Has.Count.EqualTo(1));
                page.Find("#ch-pvp-preset-balanced-pvp").Click();
                page.Find("#ch-apply-pvp-preset").Click();
                Assert.That(page.Find("#ch-status-banner").TextContent, Does.Contain("Applied PvP / Duel / Siege tuning"));
                page.Find("#ch-reset-pvp-defaults").Click();
                Assert.That(page.Find("#ch-status-banner").TextContent, Does.Contain("Classic Retail defaults"));

                page.Find("#ch-save-all").Click();
                toastMock.Verify(t => t.ShowSuccess(It.IsAny<string>(), null), Times.Once);
            }
            else
            {
                Assert.That(page.Find("h1").TextContent, Is.EqualTo("Trợ lý cấu hình Kỹ năng & Tỉ lệ rơi"));
                Assert.That(page.Find("#ch-chaos-preset-list").TextContent, Does.Contain("Thân Thiện"));
                Assert.That(page.Find("#ch-monster-preset-list").TextContent, Does.Contain("Thử Thách Tổ Đội"));
                Assert.That(page.Find("#ch-schedule-preset-list").TextContent, Does.Contain("Mỗi 30 phút"));
                Assert.That(page.Find("#ch-schedule-preset-list").TextContent, Does.Contain("Mặc định Dark Elf S9"));
                Assert.That(page.Find("#ch-pvp-preset-list").TextContent, Does.Contain("Cổ Điển Nguyên Bản"));
                Assert.That(page.Find("#ch-pvp-preset-list").TextContent, Does.Contain("PvP Cân Bằng"));
                Assert.That(page.Find("#ch-pvp-preset-list").TextContent, Does.Contain("Đấu Trường Nhanh"));
            }
        }
    }

    /// <summary>Interval presets (30m/1h/2h/3h/6h/12h), Dark Elf 412 S9 3h default, and strict range validation work in EN/VI.</summary>
    [Test]
    public void SchedulePresetsAndValidationCoverAllIntervalsAndBounds()
    {
        Assert.That(
            ConfigHelperPresetService.ScheduleIntervalPresets.Select(p => p.IntervalMinutes).ToArray(),
            Is.EqualTo(new[] { 30, 60, 120, 180, 360, 720 }));
        Assert.That(ConfigHelperPresetService.DarkElfMonsterNumber, Is.EqualTo((short)412));
        Assert.That(ConfigHelperPresetService.DarkElfS9DefaultRespawnDelay, Is.EqualTo(TimeSpan.FromHours(3)));

        foreach (var preset in ConfigHelperPresetService.ScheduleIntervalPresets)
        {
            Assert.That(preset.LocalizedName(false), Is.Not.Empty);
            Assert.That(preset.LocalizedName(true), Is.Not.Empty.And.Not.EqualTo(preset.LocalizedName(false)));
            Assert.That(preset.LocalizedDescription(false), Is.Not.Empty);
            Assert.That(preset.LocalizedDescription(true), Is.Not.Empty.And.Not.EqualTo(preset.LocalizedDescription(false)));
        }

        var tooLowEn = ConfigHelperPresetService.ValidateScheduleTuning(
            new(ConfigHelperPresetService.ScheduleTargetKind.AllEventsAndBosses, 29, new TimeOnly(0, 0)),
            vi: false);
        Assert.That(tooLowEn.IsValid, Is.False);
        Assert.That(tooLowEn.ErrorMessage, Does.Contain("30").And.Contain("720"));

        var tooHighVi = ConfigHelperPresetService.ValidateScheduleTuning(
            new(ConfigHelperPresetService.ScheduleTargetKind.DarkElf412, 721, new TimeOnly(0, 0)),
            vi: true);
        Assert.That(tooHighVi.IsValid, Is.False);
        Assert.That(tooHighVi.ErrorMessage, Does.Contain("30").And.Contain("720"));
    }

    /// <summary>Next 3 trigger times preview is deterministic from a provided clock and does not mutate underlying data.</summary>
    [Test]
    public void SchedulePreviewComputesDeterministicNextThreeTriggersWithoutMutation()
    {
        var provider = new InMemoryPersistenceContextProvider();
        using var setup = provider.CreateNewContext();
        var config = CreateSampleConfiguration(setup);
        var state = CreateSampleScheduleState(config);
        var now = new DateTimeOffset(2026, 12, 29, 10, 15, 0, TimeSpan.Zero);

        var preview = ConfigHelperPresetService.PreviewScheduleTuning(
            state,
            new(ConfigHelperPresetService.ScheduleTargetKind.AllEventsAndBosses, 180, new TimeOnly(0, 0)),
            now);

        Assert.That(preview.MatchingEntriesCount, Is.EqualTo(5 + state.WorldBosses!.Bosses.Count));
        var bcRow = preview.Rows.Single(r => r.Id == nameof(ConfigHelperPresetService.ScheduleTargetKind.BloodCastle));
        Assert.That(
            bcRow.NextThreeTriggers,
            Is.EqualTo(new[]
            {
                new DateTimeOffset(2026, 12, 29, 12, 0, 0, TimeSpan.Zero),
                new DateTimeOffset(2026, 12, 29, 15, 0, 0, TimeSpan.Zero),
                new DateTimeOffset(2026, 12, 29, 18, 0, 0, TimeSpan.Zero),
            }));

        var darkElfRow = preview.Rows.Single(r => r.Id == "dark-elf-412");
        Assert.That(
            darkElfRow.NextThreeTriggers,
            Is.EqualTo(new[]
            {
                new DateTimeOffset(2026, 12, 29, 13, 15, 0, TimeSpan.Zero),
                new DateTimeOffset(2026, 12, 29, 16, 15, 0, TimeSpan.Zero),
                new DateTimeOffset(2026, 12, 29, 19, 15, 0, TimeSpan.Zero),
            }));

        // Preview must not mutate BloodCastle or DarkElf412
        Assert.That(state.BloodCastle!.Timetable, Is.EqualTo(BloodCastleStartConfiguration.Default.Timetable));
        Assert.That(state.DarkElf412!.RespawnDelay, Is.EqualTo(TimeSpan.FromHours(3)));
    }

    /// <summary>Applying 30m..12h schedules, rolling back to snapshot, and resetting Dark Elf 412 S9 to 3h default work safely.</summary>
    [Test]
    public void ScheduleApplyRollbackAndResetToS9DefaultsWorkSafely()
    {
        var provider = new InMemoryPersistenceContextProvider();
        using var setup = provider.CreateNewContext();
        var config = CreateSampleConfiguration(setup);
        var state = CreateSampleScheduleState(config);
        var originalBcCount = state.BloodCastle!.Timetable.Count;

        // Apply 30m across all events, world bosses, and Dark Elf 412
        var apply30m = ConfigHelperPresetService.ApplyScheduleTuning(
            state,
            new(ConfigHelperPresetService.ScheduleTargetKind.AllEventsAndBosses, 30, new TimeOnly(0, 0)));
        Assert.That(apply30m.Success, Is.True);
        Assert.That(apply30m.RollbackSnapshot, Is.Not.Null);
        Assert.That(state.BloodCastle.Timetable, Has.Count.EqualTo(48));
        Assert.That(state.WorldBosses!.Bosses.First().ScheduleKind, Is.EqualTo(WorldBossScheduleKind.FixedTimes));
        Assert.That(state.DarkElf412!.RespawnDelay, Is.EqualTo(TimeSpan.FromMinutes(30)));

        // Rollback restores original values
        var restored = ConfigHelperPresetService.RollbackScheduleSnapshot(state, apply30m.RollbackSnapshot!);
        Assert.That(restored, Is.GreaterThanOrEqualTo(5));
        Assert.That(state.BloodCastle.Timetable, Has.Count.EqualTo(originalBcCount));
        Assert.That(state.DarkElf412.RespawnDelay, Is.EqualTo(TimeSpan.FromHours(3)));

        // Mutate Dark Elf 412 to 6h, then reset to S9 defaults (3h)
        var apply6h = ConfigHelperPresetService.ApplyScheduleTuning(
            state,
            new(ConfigHelperPresetService.ScheduleTargetKind.DarkElf412, 360, new TimeOnly(0, 0)));
        Assert.That(apply6h.Success, Is.True);
        Assert.That(state.DarkElf412.RespawnDelay, Is.EqualTo(TimeSpan.FromHours(6)));

        var reset = ConfigHelperPresetService.ResetScheduleToDefaults(state);
        Assert.That(reset.Success, Is.True);
        Assert.That(state.DarkElf412.RespawnDelay, Is.EqualTo(TimeSpan.FromHours(3)));
        Assert.That(state.BloodCastle.Timetable, Is.EqualTo(BloodCastleStartConfiguration.Default.Timetable));
    }

    /// <summary>UX-RAW-04 presets (Classic Retail, Balanced PvP, Fast Arena) preview, apply, rollback, and reset safely.</summary>
    [Test]
    public void PvpSiegePresetsPreviewApplyRollbackAndResetWorkSafely()
    {
        Assert.That(
            ConfigHelperPresetService.PvpSiegePresets.Select(p => p.Id).ToArray(),
            Is.EqualTo(new[] { "classic-retail", "balanced-pvp", "fast-arena" }));

        foreach (var preset in ConfigHelperPresetService.PvpSiegePresets)
        {
            Assert.That(preset.LocalizedName(false), Is.Not.Empty);
            Assert.That(preset.LocalizedName(true), Is.Not.Empty.And.Not.EqualTo(preset.LocalizedName(false)));
            Assert.That(preset.LocalizedDescription(false), Is.Not.Empty);
            Assert.That(preset.LocalizedDescription(true), Is.Not.Empty.And.Not.EqualTo(preset.LocalizedDescription(false)));
        }

        var provider = new InMemoryPersistenceContextProvider();
        using var setup = provider.CreateNewContext();
        var config = CreateSampleConfiguration(setup);
        var state = CreateSamplePvpSiegeState(config);

        var fastArena = ConfigHelperPresetService.PvpSiegePresets.Single(p => p.Id == "fast-arena");
        var preview = ConfigHelperPresetService.PreviewPvpSiegeTuning(state, fastArena.Options, isClassic: false, vi: false);
        Assert.That(preview.RowCount, Is.GreaterThanOrEqualTo(6));
        Assert.That(preview.Rows.Any(r => r.Id == "gens-rules"), Is.True);
        Assert.That(preview.Rows.Any(r => r.Id == "siege-tax-caps"), Is.True);

        // Preview must not mutate underlying data
        Assert.That(state.Duel!.MaximumScore, Is.EqualTo(10));
        Assert.That(state.PkClear!.ZenCostPerKill, Is.EqualTo(1_000_000));

        // Apply Fast Arena
        var applyResult = ConfigHelperPresetService.ApplyPvpSiegeTuning(state, fastArena.Options, isClassic: false);
        Assert.That(applyResult.Success, Is.True);
        Assert.That(applyResult.RollbackSnapshot, Is.Not.Null);
        Assert.That(state.CombatLimits!.Enabled, Is.True);
        Assert.That(state.CombatLimits.PvpDamageReductionPercent, Is.EqualTo(10));
        Assert.That(state.RateTuning!.ClassDamageRates.All(c => c.PvpDamagePercent == 120), Is.True);
        Assert.That(state.PkClear.ZenCostPerKill, Is.EqualTo(250_000));
        Assert.That(state.Duel.MaximumScore, Is.EqualTo(5));
        Assert.That(state.Duel.EntranceFee, Is.EqualTo(10_000));
        Assert.That(state.Gens!.MinimumLevel, Is.EqualTo(30));
        Assert.That(state.Gens.Rewards.First().Count, Is.EqualTo(60));
        Assert.That(state.CastleSiege!.CrownHoldTimeSeconds, Is.EqualTo(20));
        Assert.That(state.CastleSiege.StateSchedule.First().DayOfWeek, Is.EqualTo(DayOfWeek.Saturday));
        Assert.That(state.CastleSiegeServer!.OpposingSideDamageReductionPercent, Is.EqualTo(25));

        // Rollback restores original values
        var restored = ConfigHelperPresetService.RollbackPvpSiegeSnapshot(state, applyResult.RollbackSnapshot!, isClassic: false);
        Assert.That(restored, Is.GreaterThanOrEqualTo(6));
        Assert.That(state.Duel.MaximumScore, Is.EqualTo(10));
        Assert.That(state.PkClear.ZenCostPerKill, Is.EqualTo(1_000_000));
        Assert.That(state.Gens.Rewards.First().Count, Is.EqualTo(30));
        Assert.That(state.CastleSiege.StateSchedule.First().DayOfWeek, Is.EqualTo(DayOfWeek.Sunday));

        // Apply Balanced PvP then Reset to Classic Retail defaults
        var balanced = ConfigHelperPresetService.PvpSiegePresets.Single(p => p.Id == "balanced-pvp");
        Assert.That(ConfigHelperPresetService.ApplyPvpSiegeTuning(state, balanced.Options, isClassic: false).Success, Is.True);
        Assert.That(state.CombatLimits.PvpDamageReductionPercent, Is.EqualTo(25));

        var reset = ConfigHelperPresetService.ResetPvpSiegeToDefaults(state, isClassic: false);
        Assert.That(reset.Success, Is.True);
        Assert.That(state.CombatLimits.Enabled, Is.False);
        Assert.That(state.CombatLimits.PvpDamageReductionPercent, Is.EqualTo(0));
        Assert.That(state.RateTuning.ClassDamageRates.All(c => c.PvpDamagePercent == 100), Is.True);
        Assert.That(state.PkClear.ZenCostPerKill, Is.EqualTo(1_000_000));
        Assert.That(state.Duel.MaximumScore, Is.EqualTo(10));
        Assert.That(state.CastleSiege.CrownHoldTimeSeconds, Is.EqualTo(30));
    }

    /// <summary>UX-RAW-04 strict range validation rejects out-of-bounds PvP, PK, Duel, Gens, and Siege values in EN/VI.</summary>
    [Test]
    public void PvpSiegeValidationRejectsOutOfBoundsInputs()
    {
        var baseOpts = ConfigHelperPresetService.PvpSiegePresets[0].Options;

        var badPvpRed = ConfigHelperPresetService.ValidatePvpSiegeTuning(baseOpts with { PvpDamageReductionPercent = 96 }, vi: false);
        Assert.That(badPvpRed.IsValid, Is.False);
        Assert.That(badPvpRed.ErrorMessage, Does.Contain("95%"));

        var badClassPct = ConfigHelperPresetService.ValidatePvpSiegeTuning(baseOpts with { PvpClassDamagePercent = 5 }, vi: true);
        Assert.That(badClassPct.IsValid, Is.False);
        Assert.That(badClassPct.ErrorMessage, Does.Contain("10%").And.Contain("500%"));

        var badPkCost = ConfigHelperPresetService.ValidatePvpSiegeTuning(baseOpts with { PkClearZenCostPerKill = -1 }, vi: false);
        Assert.That(badPkCost.IsValid, Is.False);
        Assert.That(badPkCost.ErrorMessage, Does.Contain("PK clear"));

        var badDuelScore = ConfigHelperPresetService.ValidatePvpSiegeTuning(baseOpts with { DuelMaxScore = 0 }, vi: true);
        Assert.That(badDuelScore.IsValid, Is.False);
        Assert.That(badDuelScore.ErrorMessage, Does.Contain("Thách đấu"));

        var badGensDays = ConfigHelperPresetService.ValidatePvpSiegeTuning(baseOpts with { GensRewardStartDay = 10, GensRewardEndDay = 5 }, isClassic: false, vi: false);
        Assert.That(badGensDays.IsValid, Is.False);
        Assert.That(badGensDays.ErrorMessage, Does.Contain("Gens reward"));

        // On Classic, Gens validation is skipped
        var classicSkipsGens = ConfigHelperPresetService.ValidatePvpSiegeTuning(baseOpts with { GensRewardStartDay = 10, GensRewardEndDay = 5 }, isClassic: true, vi: false);
        Assert.That(classicSkipsGens.IsValid, Is.True);

        var badSiegeCrown = ConfigHelperPresetService.ValidatePvpSiegeTuning(baseOpts with { SiegeCrownHoldSeconds = 2 }, vi: true);
        Assert.That(badSiegeCrown.IsValid, Is.False);
        Assert.That(badSiegeCrown.ErrorMessage, Does.Contain("vương miện"));
    }

    /// <summary>Classic 0.97d hides Gens in both service logic and bUnit AdminPanel rendering.</summary>
    [Test]
    public async Task ClassicSeasonHidesGensInServiceAndRenderedAdminPanelAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        GameConfiguration config;
        using (var setup = provider.CreateNewContext())
        {
            config = CreateSampleConfiguration(setup);
            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        var state = CreateSamplePvpSiegeState(config);
        var fastArena = ConfigHelperPresetService.PvpSiegePresets.Single(p => p.Id == "fast-arena");

        var classicPreview = ConfigHelperPresetService.PreviewPvpSiegeTuning(state, fastArena.Options, isClassic: true);
        Assert.That(classicPreview.Rows.Any(r => r.Id.StartsWith("gens-", StringComparison.Ordinal)), Is.False);

        Assert.That(ConfigHelperPresetService.ApplyPvpSiegeTuning(state, fastArena.Options, isClassic: true).Success, Is.True);
        Assert.That(state.Gens!.MinimumLevel, Is.EqualTo(50));
        Assert.That(state.Duel!.MaximumScore, Is.EqualTo(5));

        using var ctx = CreateBunitContext(provider, config, out _);
        ctx.Services.AddSingleton(new AdminPanelSeason(HnmoSeasonInstance.Classic));
        var page = ctx.Render<ConfigHelper>();

        page.WaitForElement("#ch-pvp-preset-list", TimeSpan.FromSeconds(5));
        Assert.That(page.FindAll("#ch-gens-section"), Is.Empty);
        Assert.That(page.FindAll("#ch-siege-section"), Has.Count.EqualTo(1));
        Assert.That(page.Markup, Does.Not.Contain(string.Concat("github", ".com")).IgnoreCase);
    }

    /// <summary>UX-RAW-05 Economy presets provide EN/VI labels, non-mutating preview, jewel multipliers, rollback, and reset-to-default.</summary>
    [Test]
    public void EconomyPresetsPreviewApplyRollbackAndResetSafely()
    {
        Assert.That(
            ConfigHelperPresetService.EconomyPresets.Select(p => p.Id).ToArray(),
            Is.EqualTo(new[] { "classic-retail", "balanced-economy", "high-rate-fun" }));

        foreach (var preset in ConfigHelperPresetService.EconomyPresets)
        {
            Assert.That(preset.LocalizedName(false), Is.Not.Empty);
            Assert.That(preset.LocalizedName(true), Is.Not.Empty.And.Not.EqualTo(preset.LocalizedName(false)));
            Assert.That(preset.LocalizedDescription(false), Is.Not.Empty);
            Assert.That(preset.LocalizedDescription(true), Is.Not.Empty.And.Not.EqualTo(preset.LocalizedDescription(false)));
        }

        var provider = new InMemoryPersistenceContextProvider();
        using var setup = provider.CreateNewContext();
        var config = CreateSampleConfiguration(setup);
        var state = CreateSampleEconomyState(setup, config);

        var highRate = ConfigHelperPresetService.EconomyPresets.Single(p => p.Id == "high-rate-fun");
        var preview = ConfigHelperPresetService.PreviewEconomyTuning(state, highRate.Options, vi: false);
        Assert.That(preview.RowCount, Is.GreaterThanOrEqualTo(10));
        Assert.That(preview.Rows.Any(r => r.Id == "jewel-bless"), Is.True);
        Assert.That(preview.Rows.Any(r => r.Id == "jewel-creation"), Is.True);
        Assert.That(preview.Rows.Any(r => r.Id == "auction-tax"), Is.True);
        Assert.That(preview.Rows.Any(r => r.Id == "market-tax"), Is.True);
        Assert.That(preview.Rows.Any(r => r.Id == "vault-limits"), Is.True);

        // Preview must not mutate underlying data
        Assert.That(state.Auction!.FeePercent, Is.EqualTo(5.0));
        Assert.That(state.MultiVault!.DefaultVaultCount, Is.EqualTo(2));

        // Apply High-Rate Fun
        var applyResult = ConfigHelperPresetService.ApplyEconomyTuning(state, highRate.Options);
        Assert.That(applyResult.Success, Is.True);
        Assert.That(applyResult.RollbackSnapshot, Is.Not.Null);
        Assert.That(applyResult.UpdatedJewelGroupsCount, Is.EqualTo(5));
        Assert.That(config.ClampMoneyOnPickup, Is.True);
        Assert.That(state.RateTuning!.ZenDropMultiplierPercent, Is.EqualTo(300));
        Assert.That(state.PlayerShopCurrencies!.MaximumCoinAmount, Is.EqualTo(10_000_000));
        Assert.That(state.PlayerShopCurrencies.MaximumItemAmount, Is.EqualTo(65_535));
        Assert.That(state.GoblinPoints!.Points, Is.EqualTo(30));
        Assert.That(state.Auction.FeePercent, Is.EqualTo(2.0));
        Assert.That(state.Market!.FeePercent, Is.EqualTo(2.0));
        Assert.That(state.Escrow!.FeePercent, Is.EqualTo(1.0));
        Assert.That(state.MultiVault.DefaultVaultCount, Is.EqualTo(3));
        Assert.That(state.MultiVault.MaxVaultsPerAccount, Is.EqualTo(10));
        Assert.That(state.OfflineTrade!.MaxDurationHours, Is.EqualTo(168));

        var blessGroup = config.DropItemGroups.Single(g => ConfigHelperPresetService.ClassifyJewelDropGroup(g) == ConfigHelperPresetService.JewelKind.Bless);
        var creationGroup = config.DropItemGroups.Single(g => ConfigHelperPresetService.ClassifyJewelDropGroup(g) == ConfigHelperPresetService.JewelKind.Creation);
        Assert.That(blessGroup.Chance, Is.EqualTo(0.0025).Within(0.00001));
        Assert.That(creationGroup.Chance, Is.EqualTo(0.0020).Within(0.00001));

        // Rollback restores original values including jewel chances
        var restored = ConfigHelperPresetService.RollbackEconomySnapshot(state, applyResult.RollbackSnapshot!);
        Assert.That(restored, Is.GreaterThanOrEqualTo(8));
        Assert.That(state.Auction.FeePercent, Is.EqualTo(5.0));
        Assert.That(state.MultiVault.DefaultVaultCount, Is.EqualTo(2));
        Assert.That(blessGroup.Chance, Is.EqualTo(0.001).Within(0.00001));

        // Apply Balanced Economy then Reset to Classic Retail defaults
        var balanced = ConfigHelperPresetService.EconomyPresets.Single(p => p.Id == "balanced-economy");
        Assert.That(ConfigHelperPresetService.ApplyEconomyTuning(state, balanced.Options).Success, Is.True);
        Assert.That(state.Market.FeePercent, Is.EqualTo(4.0));

        var reset = ConfigHelperPresetService.ResetEconomyToDefaults(state);
        Assert.That(reset.Success, Is.True);
        Assert.That(state.Auction.FeePercent, Is.EqualTo(5.0));
        Assert.That(state.Market.FeePercent, Is.EqualTo(5.0));
        Assert.That(state.MultiVault.DefaultVaultCount, Is.EqualTo(1));
        Assert.That(state.OfflineTrade.MaxDurationHours, Is.EqualTo(24));
        Assert.That(state.RateTuning.ZenDropMultiplierPercent, Is.EqualTo(100));
    }

    /// <summary>UX-RAW-05 strict range validation rejects out-of-bounds economy, tax, vault, trade, and jewel inputs in EN/VI.</summary>
    [Test]
    public void EconomyValidationRejectsOutOfBoundsInputs()
    {
        var baseOpts = ConfigHelperPresetService.EconomyPresets[0].Options;

        var badZenCap = ConfigHelperPresetService.ValidateEconomyTuning(baseOpts with { MaxInventoryMoney = 500 }, vi: false);
        Assert.That(badZenCap.IsValid, Is.False);
        Assert.That(badZenCap.ErrorMessage, Does.Contain("Zen caps"));

        var badShopItem = ConfigHelperPresetService.ValidateEconomyTuning(baseOpts with { ShopMaxItemAmount = 70_000 }, vi: true);
        Assert.That(badShopItem.IsValid, Is.False);
        Assert.That(badShopItem.ErrorMessage, Does.Contain("65,535"));

        var badAuctionTax = ConfigHelperPresetService.ValidateEconomyTuning(baseOpts with { AuctionFeePercent = 55.0 }, vi: false);
        Assert.That(badAuctionTax.IsValid, Is.False);
        Assert.That(badAuctionTax.ErrorMessage, Does.Contain("Auction fee"));

        var badEscrowTax = ConfigHelperPresetService.ValidateEconomyTuning(baseOpts with { EscrowFeePercent = 30.0 }, vi: true);
        Assert.That(badEscrowTax.IsValid, Is.False);
        Assert.That(badEscrowTax.ErrorMessage, Does.Contain("Escrow"));

        var badVaultRange = ConfigHelperPresetService.ValidateEconomyTuning(baseOpts with { DefaultVaultCount = 6, MaxVaultsPerAccount = 4 }, vi: false);
        Assert.That(badVaultRange.IsValid, Is.False);
        Assert.That(badVaultRange.ErrorMessage, Does.Contain("vault"));

        var badOfftradeHours = ConfigHelperPresetService.ValidateEconomyTuning(baseOpts with { OfflineTradeMaxDurationHours = 999 }, vi: true);
        Assert.That(badOfftradeHours.IsValid, Is.False);
        Assert.That(badOfftradeHours.ErrorMessage, Does.Contain("Offtrade"));

        var badJewelMult = ConfigHelperPresetService.ValidateEconomyTuning(baseOpts with { BlessDropMultiplier = 9.0 }, vi: false);
        Assert.That(badJewelMult.IsValid, Is.False);
        Assert.That(badJewelMult.ErrorMessage, Does.Contain("Jewel drop multipliers"));
    }

    /// <summary>UX-RAW-05 renders all 3 presets, accessible labels, EN/VI localization, and 0 GitHub links in AdminPanel.</summary>
    [Test]
    public async Task EconomySectionRendersPresetsAccessibleLabelsAndZeroGitHubLinksAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        GameConfiguration config;
        using (var setup = provider.CreateNewContext())
        {
            config = CreateSampleConfiguration(setup);
            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        using var ctx = CreateBunitContext(provider, config, out _);
        var page = ctx.Render<ConfigHelper>();

        page.WaitForElement("#ch-eco-preset-list", TimeSpan.FromSeconds(5));
        Assert.That(page.FindAll("#ch-eco-preset-classic-retail"), Has.Count.EqualTo(1));
        Assert.That(page.FindAll("#ch-eco-preset-balanced-economy"), Has.Count.EqualTo(1));
        Assert.That(page.FindAll("#ch-eco-preset-high-rate-fun"), Has.Count.EqualTo(1));
        Assert.That(page.Markup, Does.Contain("Classic Retail"));
        Assert.That(page.Markup, Does.Contain("Balanced Economy"));
        Assert.That(page.Markup, Does.Contain("High-Rate Fun"));
        Assert.That(page.Markup, Does.Not.Contain(string.Concat("github", ".com")).IgnoreCase);

        var html = new HtmlParser().ParseDocument(page.Markup);
        var ecoInputs = html.QuerySelectorAll("input[id^='ch-eco-']");
        Assert.That(ecoInputs.Length, Is.GreaterThanOrEqualTo(20));
        foreach (var input in ecoInputs)
        {
            var id = input.GetAttribute("id");
            Assert.That(html.QuerySelector($"label[for='{id}']"), Is.Not.Null, $"Missing <label for='{id}'>");
        }

        // Interactive load + apply + reset
        page.Find("#ch-eco-preset-high-rate-fun").Click();
        page.Find("#ch-apply-eco-preset").Click();
        Assert.That(page.Find("#ch-status-banner").TextContent, Does.Contain("Applied economy tuning"));

        page.Find("#ch-reset-eco-defaults").Click();
        Assert.That(page.Find("#ch-status-banner").TextContent, Does.Contain("Classic Retail defaults"));

        // Vietnamese culture renders VI labels
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
        using var ctxVi = CreateBunitContext(provider, config, out _);
        var pageVi = ctxVi.Render<ConfigHelper>();
        pageVi.WaitForElement("#ch-eco-preset-list", TimeSpan.FromSeconds(5));
        Assert.That(pageVi.Markup, Does.Contain("Kinh tế, Trần Tiền tệ, Thuế Giao dịch/Đấu giá"));
        Assert.That(pageVi.Markup, Does.Contain("Kinh Tế Cân Bằng"));
        Assert.That(pageVi.Markup, Does.Not.Contain(string.Concat("github", ".com")).IgnoreCase);
    }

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

        var skill1 = context.CreateNew<Skill>();
        skill1.Number = 1;
        skill1.Name = "Twisting Slash";
        var req1Mana = context.CreateNew<AttributeRequirement>();
        req1Mana.Attribute = Stats.CurrentMana;
        req1Mana.MinimumValue = 20;
        skill1.ConsumeRequirements.Add(req1Mana);
        var req1Ag = context.CreateNew<AttributeRequirement>();
        req1Ag.Attribute = Stats.CurrentAbility;
        req1Ag.MinimumValue = 10;
        skill1.ConsumeRequirements.Add(req1Ag);
        config.Skills.Add(skill1);

        var skill2 = context.CreateNew<Skill>();
        skill2.Number = 2;
        skill2.Name = "Greater Fortitude";
        var req2Mana = context.CreateNew<AttributeRequirement>();
        req2Mana.Attribute = Stats.CurrentMana;
        req2Mana.MinimumValue = 1;
        skill2.ConsumeRequirements.Add(req2Mana);
        var effect = context.CreateNew<MagicEffectDefinition>();
        effect.Number = 10;
        effect.Name = "Fortitude";
        var dur = context.CreateNew<PowerUpDefinitionValue>();
        dur.ConstantValue.Value = 60f;
        effect.Duration = dur;
        skill2.MagicEffectDef = effect;
        config.Skills.Add(skill2);

        var jewelGroup = context.CreateNew<DropItemGroup>();
        jewelGroup.Description = "Jewels";
        jewelGroup.ItemType = SpecialItemType.Jewel;
        jewelGroup.Chance = 0.50;
        config.DropItemGroups.Add(jewelGroup);

        var regularGroup = context.CreateNew<DropItemGroup>();
        regularGroup.Description = "Regular Weapons";
        regularGroup.ItemType = SpecialItemType.None;
        regularGroup.Chance = 0.20;
        config.DropItemGroups.Add(regularGroup);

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

        var petTrainer = context.CreateNew<MonsterDefinition>();
        petTrainer.Number = 256;
        petTrainer.Designation = "Trainer";
        petTrainer.ObjectKind = NpcObjectKind.PassiveNpc;
        petTrainer.NpcWindow = NpcWindow.PetTrainer;
        var darkHorseMix = context.CreateNew<ItemCrafting>();
        darkHorseMix.Number = 1;
        darkHorseMix.Name = "Dark Horse";
        var darkHorseSettings = context.CreateNew<SimpleCraftingSettings>();
        darkHorseSettings.SuccessPercent = 60;
        darkHorseSettings.MaximumSuccessPercent = 60;
        darkHorseSettings.Money = 5_000_000;
        darkHorseMix.SimpleCraftingSettings = darkHorseSettings;
        petTrainer.ItemCraftings.Add(darkHorseMix);
        config.Monsters.Add(petTrainer);

        var bullFighter = CreateSampleMonster(context, 1, "Bull Fighter", level: 6, hp: 100f, minDmg: 10f, maxDmg: 20f, def: 10f);
        config.Monsters.Add(bullFighter);

        var phantomKnight = CreateSampleMonster(context, 72, "Phantom Knight", level: 96, hp: 10000f, minDmg: 300f, maxDmg: 400f, def: 250f);
        config.Monsters.Add(phantomKnight);

        var darkElf = CreateSampleMonster(context, 412, "Dark Elf (Trainee Soldier)", level: 128, hp: 1500000f, minDmg: 800f, maxDmg: 900f, def: 900f);
        darkElf.RespawnDelay = TimeSpan.FromHours(3);
        config.Monsters.Add(darkElf);

        var duelConfig = context.CreateNew<DuelConfiguration>();
        duelConfig.MaximumScore = 10;
        duelConfig.EntranceFee = 30_000;
        duelConfig.MinimumCharacterLevel = 30;
        duelConfig.MaximumSpectatorsPerDuelRoom = 10;
        config.DuelConfiguration = duelConfig;

        var siegeConfig = context.CreateNew<CastleSiegeConfiguration>();
        siegeConfig.Enabled = true;
        siegeConfig.CrownHoldTimeSeconds = 30;
        siegeConfig.RegisterMinLevel = 200;
        siegeConfig.RegisterMinMembers = 20;
        siegeConfig.MaxAttackingGuilds = 3;
        siegeConfig.LordsMixEnabled = true;
        siegeConfig.LordsMixLimit = 0;
        var siegeStart = context.CreateNew<CastleSiegeStateScheduleEntry>();
        siegeStart.State = CastleSiegeState.Start;
        siegeStart.DayOfWeek = DayOfWeek.Sunday;
        siegeStart.Hour = 20;
        siegeStart.Minute = 0;
        siegeConfig.StateSchedule.Add(siegeStart);
        config.CastleSiegeConfiguration = siegeConfig;

        var lorencia = context.CreateNew<GameMapDefinition>();
        lorencia.Number = 0;
        lorencia.Name = "Lorencia";
        var spawn1 = context.CreateNew<MonsterSpawnArea>();
        spawn1.GameMap = lorencia;
        spawn1.MonsterDefinition = bullFighter;
        spawn1.Quantity = 5;
        lorencia.MonsterSpawns.Add(spawn1);
        var spawn2 = context.CreateNew<MonsterSpawnArea>();
        spawn2.GameMap = lorencia;
        spawn2.MonsterDefinition = bullFighter;
        spawn2.Quantity = 3;
        lorencia.MonsterSpawns.Add(spawn2);
        config.Maps.Add(lorencia);

        var icarus = context.CreateNew<GameMapDefinition>();
        icarus.Number = 10;
        icarus.Name = "Icarus";
        var spawn3 = context.CreateNew<MonsterSpawnArea>();
        spawn3.GameMap = icarus;
        spawn3.MonsterDefinition = phantomKnight;
        spawn3.Quantity = 4;
        icarus.MonsterSpawns.Add(spawn3);
        config.Maps.Add(icarus);

        return config;
    }

    private static ConfigHelperPresetService.EventBossScheduleState CreateSampleScheduleState(GameConfiguration config) =>
        new()
        {
            BloodCastle = BloodCastleStartConfiguration.Default,
            DevilSquare = DevilSquareStartConfiguration.Default,
            ChaosCastle = ChaosCastleStartConfiguration.Default,
            IllusionTemple = IllusionTempleStartConfiguration.Default,
            WorldBosses = new WorldBossesConfiguration(),
            DarkElf412 = config.Monsters.Single(m => m.Number == ConfigHelperPresetService.DarkElfMonsterNumber),
        };

    private static ConfigHelperPresetService.PvpSiegeState CreateSamplePvpSiegeState(GameConfiguration config) =>
        new()
        {
            CombatLimits = new CombatLimitsConfiguration(),
            RateTuning = new RateTuningConfiguration(),
            PkClear = new PkClearChatCommandPlugIn.PKClearConfiguration(),
            Duel = config.DuelConfiguration,
            Gens = new GensConfiguration(),
            CastleSiege = config.CastleSiegeConfiguration,
            CastleSiegeServer = new CastleSiegeServerConfiguration(),
        };

    private static ConfigHelperPresetService.EconomyState CreateSampleEconomyState(IContext context, GameConfiguration config)
    {
        config.MaximumInventoryMoney = 2_000_000_000;
        config.MaximumVaultMoney = 2_000_000_000;

        var jewelDefs = new (byte Group, short Number, string Name)[]
        {
            (14, 13, "Jewel of Bless"),
            (14, 14, "Jewel of Soul"),
            (12, 15, "Jewel of Chaos"),
            (14, 16, "Jewel of Life"),
            (14, 22, "Jewel of Creation"),
        };

        foreach (var (group, number, name) in jewelDefs)
        {
            var itemDef = context.CreateNew<ItemDefinition>();
            itemDef.Group = group;
            itemDef.Number = number;
            itemDef.Name = name;
            config.Items.Add(itemDef);

            var dropGroup = context.CreateNew<DropItemGroup>();
            dropGroup.Description = name;
            dropGroup.ItemType = SpecialItemType.Jewel;
            dropGroup.Chance = 0.001;
            dropGroup.PossibleItems.Add(itemDef);
            config.DropItemGroups.Add(dropGroup);
        }

        return new ConfigHelperPresetService.EconomyState
        {
            GameConfiguration = config,
            RateTuning = new RateTuningConfiguration(),
            PlayerShopCurrencies = new PlayerShopCurrenciesConfiguration(),
            GoblinPoints = new GoblinPointsForPlayTimeConfiguration(),
            Auction = new AuctionConfiguration(),
            Market = new MarketConfiguration(),
            Escrow = new EscrowConfiguration(),
            MultiVault = new MultiVaultConfiguration(),
            OfflineTrade = new OfflineTradeConfiguration(),
        };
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
