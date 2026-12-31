// <copyright file="ConfigHelperTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Globalization;
using System.IO;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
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
using HNMO.GameLogic.PlugIns.AccountSafety;
using HNMO.GameLogic.PlugIns.AntiCheat;
using HNMO.GameLogic.PlugIns.Chat;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.PlugIns.Escrow;
using HNMO.GameLogic.PlugIns.GameplayRules;
using HNMO.GameLogic.PlugIns.ItemAuction;
using HNMO.GameLogic.PlugIns.ItemMarket;
using HNMO.GameLogic.PlugIns.OfflineTrade;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.GameLogic.PlugIns.ResetOptions;
using HNMO.GameLogic.PlugIns.SeasonNineSystems;
using HNMO.GameLogic.PlugIns.Vip;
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

                Assert.That(page.Find("#ch-prog-preset-list").TextContent, Does.Contain("Classic Hard"));
                Assert.That(page.Find("#ch-prog-preset-list").TextContent, Does.Contain("Balanced Seasonal"));
                Assert.That(page.Find("#ch-prog-preset-list").TextContent, Does.Contain("Fast Reset"));
                Assert.That(page.FindAll("#ch-prog-master-exp-wrap"), Has.Count.EqualTo(1));
                page.Find("#ch-prog-preset-fast-reset").Click();
                page.Find("#ch-apply-prog-preset").Click();
                Assert.That(page.Find("#ch-status-banner").TextContent, Does.Contain("Applied progression tuning"));
                page.Find("#ch-reset-prog-defaults").Click();
                Assert.That(page.Find("#ch-status-banner").TextContent, Does.Contain("Classic Hard defaults"));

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
                Assert.That(page.Find("#ch-prog-preset-list").TextContent, Does.Contain("Cổ Điển Khó"));
                Assert.That(page.Find("#ch-prog-preset-list").TextContent, Does.Contain("Cân Bằng Theo Mùa"));
                Assert.That(page.Find("#ch-prog-preset-list").TextContent, Does.Contain("Reset Nhanh"));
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
        skill2.SkillType = SkillType.Buff;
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

    /// <summary>UX-RAW-06 presets (Classic Hard, Balanced Seasonal, Fast Reset) preview, apply, rollback, and reset safely.</summary>
    [Test]
    public void ProgressionPresetsPreviewApplyRollbackAndResetWorkSafely()
    {
        Assert.That(
            ConfigHelperPresetService.ProgressionPresets.Select(p => p.Id).ToArray(),
            Is.EqualTo(new[] { "classic-hard", "balanced-seasonal", "fast-reset" }));

        foreach (var preset in ConfigHelperPresetService.ProgressionPresets)
        {
            Assert.That(preset.LocalizedName(false), Is.Not.Empty);
            Assert.That(preset.LocalizedName(true), Is.Not.Empty.And.Not.EqualTo(preset.LocalizedName(false)));
            Assert.That(preset.LocalizedDescription(false), Is.Not.Empty);
            Assert.That(preset.LocalizedDescription(true), Is.Not.Empty.And.Not.EqualTo(preset.LocalizedDescription(false)));
        }

        var provider = new InMemoryPersistenceContextProvider();
        using var setup = provider.CreateNewContext();
        var config = CreateSampleConfiguration(setup);
        var state = CreateSampleProgressionState(setup, config);

        var fastReset = ConfigHelperPresetService.ProgressionPresets.Single(p => p.Id == "fast-reset");
        var preview = ConfigHelperPresetService.PreviewProgressionTuning(state, fastReset.Options, isClassic: false, vi: false);
        Assert.That(preview.Rows.Any(r => r.Id == "exp-rate"), Is.True);
        Assert.That(preview.Rows.Any(r => r.Id == "master-exp-rate"), Is.True);
        Assert.That(preview.Rows.Any(r => r.Id == "reset-curve-t1"), Is.True);
        Assert.That(preview.Rows.Any(r => r.Id == "relife-curve"), Is.True);
        Assert.That(preview.Rows.Count(r => r.Id.StartsWith("class-", StringComparison.Ordinal)), Is.EqualTo(7));

        // Preview must not mutate underlying data
        Assert.That(config.ExperienceRate, Is.EqualTo(1.0f));
        Assert.That(config.MasterExperienceRate, Is.EqualTo(1.0f));
        Assert.That(state.ResetOptions!.Tiers[0].Zen, Is.EqualTo(5_000_000));

        // Apply Fast Reset
        var apply = ConfigHelperPresetService.ApplyProgressionTuning(state, fastReset.Options, isClassic: false);
        Assert.That(apply.Success, Is.True);
        Assert.That(apply.RollbackSnapshot, Is.Not.Null);
        Assert.That(config.ExperienceRate, Is.EqualTo(50.0f));
        Assert.That(config.MasterExperienceRate, Is.EqualTo(35.0f));
        Assert.That(state.ResetOptions.Tiers[0].RequiredLevel, Is.EqualTo(300));
        Assert.That(state.ResetOptions.Tiers[0].Zen, Is.EqualTo(1_000_000));
        Assert.That(state.ResetOptions.Tiers[0].Points, Is.EqualTo(800));
        Assert.That(state.ResetOptions.Relife.ResetsNeeded, Is.EqualTo(30));
        Assert.That(state.ResetOptions.Relife.PointsPerRelife, Is.EqualTo(4_000));
        Assert.That(ConfigHelperPresetService.ReadClassPointsPerLevel(config, 4, isClassic: false), Is.EqualTo(8));
        Assert.That(ConfigHelperPresetService.ReadClassPointsPerLevel(config, 12, isClassic: false), Is.EqualTo(10));
        Assert.That(ConfigHelperPresetService.ReadClassDefensePercent(config, 4, isClassic: false), Is.EqualTo(105));
        Assert.That(state.RateTuning!.Enabled, Is.True);
        Assert.That(state.RateTuning.ClassDamageRates.All(c => c.PvmDamagePercent == 105), Is.True);

        // Rollback restores original values
        var restored = ConfigHelperPresetService.RollbackProgressionSnapshot(state, apply.RollbackSnapshot!);
        Assert.That(restored, Is.EqualTo(3));
        Assert.That(config.ExperienceRate, Is.EqualTo(1.0f));
        Assert.That(config.MasterExperienceRate, Is.EqualTo(1.0f));
        Assert.That(state.ResetOptions.Tiers[0].RequiredLevel, Is.EqualTo(350));
        Assert.That(ConfigHelperPresetService.ReadClassPointsPerLevel(config, 4, isClassic: false), Is.EqualTo(5));
        Assert.That(ConfigHelperPresetService.ReadClassDefensePercent(config, 4, isClassic: false), Is.EqualTo(100));

        // Balanced Seasonal + Reset to Classic Hard defaults
        var balanced = ConfigHelperPresetService.ProgressionPresets.Single(p => p.Id == "balanced-seasonal");
        Assert.That(ConfigHelperPresetService.ApplyProgressionTuning(state, balanced.Options, isClassic: false).Success, Is.True);
        Assert.That(config.ExperienceRate, Is.EqualTo(10.0f));

        var reset = ConfigHelperPresetService.ResetProgressionToDefaults(state, isClassic: false);
        Assert.That(reset.Success, Is.True);
        Assert.That(config.ExperienceRate, Is.EqualTo(1.0f));
        Assert.That(config.MasterExperienceRate, Is.EqualTo(1.0f));
        Assert.That(state.ResetOptions.Tiers[0].Points, Is.EqualTo(500));
        Assert.That(ConfigHelperPresetService.ReadClassPointsPerLevel(config, 4, isClassic: false), Is.EqualTo(5));
    }

    /// <summary>UX-RAW-06 strict range validation rejects out-of-bounds EXP, Reset/Relife, and Class values in EN and VI.</summary>
    [Test]
    public void ProgressionValidationRejectsOutOfBoundsInputsInEnAndVi()
    {
        var baseOpts = ConfigHelperPresetService.ProgressionPresets[0].Options;

        var badExp = ConfigHelperPresetService.ValidateProgressionTuning(baseOpts with { ExperienceRate = 0.01 }, isClassic: false, vi: false);
        Assert.That(badExp.IsValid, Is.False);
        Assert.That(badExp.ErrorMessage, Does.Contain("EXP rate"));

        var badMasterExpVi = ConfigHelperPresetService.ValidateProgressionTuning(baseOpts with { MasterExperienceRate = 50_000 }, isClassic: false, vi: true);
        Assert.That(badMasterExpVi.IsValid, Is.False);
        Assert.That(badMasterExpVi.ErrorMessage, Does.Contain("Master EXP"));

        // Classic mode skips Master EXP validation
        var classicSkipsMaster = ConfigHelperPresetService.ValidateProgressionTuning(baseOpts with { MasterExperienceRate = 50_000 }, isClassic: true, vi: false);
        Assert.That(classicSkipsMaster.IsValid, Is.True);

        var badTier = ConfigHelperPresetService.ValidateProgressionTuning(baseOpts with { Tier1RequiredLevel = 0 }, isClassic: false, vi: false);
        Assert.That(badTier.IsValid, Is.False);
        Assert.That(badTier.ErrorMessage, Does.Contain("Tier 1"));

        var badRelifeVi = ConfigHelperPresetService.ValidateProgressionTuning(baseOpts with { RelifeResetsNeeded = 0 }, isClassic: false, vi: true);
        Assert.That(badRelifeVi.IsValid, Is.False);
        Assert.That(badRelifeVi.ErrorMessage, Does.Contain("Relife"));

        var badClassRows = ConfigHelperPresetService.CreateDefaultClassProgressionRows();
        badClassRows[0].DefensePercent = 900;
        var badDefense = ConfigHelperPresetService.ValidateProgressionTuning(baseOpts with { ClassRows = badClassRows }, isClassic: false, vi: false);
        Assert.That(badDefense.IsValid, Is.False);
        Assert.That(badDefense.ErrorMessage, Does.Contain("Defense"));

        var badPtsRows = ConfigHelperPresetService.CreateDefaultClassProgressionRows();
        badPtsRows[1].PointsPerLevel = 0;
        var badPtsVi = ConfigHelperPresetService.ValidateProgressionTuning(baseOpts with { ClassRows = badPtsRows }, isClassic: false, vi: true);
        Assert.That(badPtsVi.IsValid, Is.False);
        Assert.That(badPtsVi.ErrorMessage, Does.Contain("Điểm cộng mỗi cấp"));
    }

    /// <summary>Classic 0.97d hides Master-Level and S2/S4/S6/S9 classes in preview and leaves them untouched on apply.</summary>
    [Test]
    public void ProgressionClassicModeHidesMasterLevelAndNonClassicClassesAndPreservesThem()
    {
        var provider = new InMemoryPersistenceContextProvider();
        using var setup = provider.CreateNewContext();
        var config = CreateSampleConfiguration(setup);
        var state = CreateSampleProgressionState(setup, config);

        var fastReset = ConfigHelperPresetService.ProgressionPresets.Single(p => p.Id == "fast-reset");
        var preview = ConfigHelperPresetService.PreviewProgressionTuning(state, fastReset.Options, isClassic: true, vi: false);
        Assert.That(preview.Rows.Any(r => r.Id == "master-exp-rate"), Is.False);
        Assert.That(preview.Rows.Count(r => r.Id.StartsWith("class-", StringComparison.Ordinal)), Is.EqualTo(4));
        Assert.That(preview.Rows.Any(r => r.Id is "class-16" or "class-20" or "class-24"), Is.False);

        var apply = ConfigHelperPresetService.ApplyProgressionTuning(state, fastReset.Options, isClassic: true);
        Assert.That(apply.Success, Is.True);
        Assert.That(config.ExperienceRate, Is.EqualTo(50.0f));
        // Master-Level & non-Classic classes must remain untouched
        Assert.That(config.MasterExperienceRate, Is.EqualTo(1.0f));
        Assert.That(ConfigHelperPresetService.ReadClassPointsPerLevel(config, 4, isClassic: true), Is.EqualTo(8));
        Assert.That(ConfigHelperPresetService.ReadClassPointsPerLevel(config, 20, isClassic: false), Is.EqualTo(5));
        Assert.That(ConfigHelperPresetService.ReadClassPointsPerLevel(config, 24, isClassic: false), Is.EqualTo(5));
        Assert.That(state.RateTuning!.ClassDamageRates.Single(c => c.ClassLine == 24).PvmDamagePercent, Is.EqualTo(100));
    }

    /// <summary>bUnit test verifying Classic 0.97d hides Master-Level fields and DL/SUM/RF class rows in ConfigHelper.</summary>
    [Test]
    public async Task ConfigHelperClassicModeRendersWithoutMasterLevelOrNonClassicClassesAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        GameConfiguration config;
        using (var setup = provider.CreateNewContext())
        {
            config = CreateSampleConfiguration(setup);
            CreateSampleProgressionState(setup, config);
            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        using var ctx = CreateBunitContext(provider, config, out _);
        ctx.Services.AddSingleton(new AdminPanelSeason(HnmoSeasonInstance.Classic));
        var page = ctx.Render<ConfigHelper>();

        page.WaitForElement("#ch-prog-class-table", TimeSpan.FromSeconds(5));
        Assert.That(page.FindAll("#ch-prog-master-exp-wrap"), Is.Empty);
        var classTable = page.Find("#ch-prog-class-table").TextContent;
        Assert.That(classTable, Does.Contain("Dark Wizard"));
        Assert.That(classTable, Does.Contain("Dark Knight"));
        Assert.That(classTable, Does.Contain("Fairy Elf"));
        Assert.That(classTable, Does.Contain("Magic Gladiator"));
        Assert.That(classTable, Does.Not.Contain("Dark Lord"));
        Assert.That(classTable, Does.Not.Contain("Summoner"));
        Assert.That(classTable, Does.Not.Contain("Rage Fighter"));
        Assert.That(page.Markup, Does.Not.Contain(string.Concat("github", ".com")).IgnoreCase);
    }

    /// <summary>UX-RAW-07 presets have distinct EN/VI labels and compute non-mutating discount % previews.</summary>
    [Test]
    public void ShopVipPresetsHaveEnViLabelsAndNonMutatingDiscountPreview()
    {
        Assert.That(ConfigHelperPresetService.ShopVipPresets, Has.Count.EqualTo(4));
        foreach (var preset in ConfigHelperPresetService.ShopVipPresets)
        {
            Assert.That(preset.LocalizedName(false), Is.Not.Empty);
            Assert.That(preset.LocalizedName(true), Is.Not.Empty.And.Not.EqualTo(preset.LocalizedName(false)));
            Assert.That(preset.LocalizedDescription(false), Is.Not.Empty);
            Assert.That(preset.LocalizedDescription(true), Is.Not.Empty.And.Not.EqualTo(preset.LocalizedDescription(false)));
        }

        Assert.That(ConfigHelperPresetService.CalculateDiscountedPrice(1000, 15), Is.EqualTo(850));
        Assert.That(ConfigHelperPresetService.CalculateDiscountedPrice(200, 30), Is.EqualTo(140));
        Assert.That(ConfigHelperPresetService.CalculateDiscountedPrice(0, 50), Is.EqualTo(0));

        var provider = new InMemoryPersistenceContextProvider();
        using var setup = provider.CreateNewContext();
        var config = CreateSampleConfiguration(setup);
        var state = CreateSampleShopVipState(setup, config);

        var promo = ConfigHelperPresetService.ShopVipPresets.Single(p => p.Id == "launch-promo-15");
        var preview = ConfigHelperPresetService.PreviewShopVipTuning(state, promo.Options, vi: false);

        Assert.That(preview.ValidationError, Is.Null);
        Assert.That(preview.ViolationCount, Is.EqualTo(0));
        Assert.That(preview.Rows.Any(r => r.Id == "vip-tier-1" && r.OriginalPrice == 100 && r.DiscountPercent == 15 && r.EffectivePrice == 85), Is.True);
        Assert.That(preview.Rows.Any(r => r.Id == "cs-pkg-1" && r.OriginalPrice == 400 && r.DiscountPercent == 15 && r.EffectivePrice == 340), Is.True);
        Assert.That(preview.Rows.Any(r => r.Id == "item-webshop-ticket-perm" && r.OriginalPrice == 300 && r.DiscountPercent == 15 && r.EffectivePrice == 255), Is.True);

        // Non-mutating check
        Assert.That(state.VipConfiguration!.Enabled, Is.False);
        Assert.That(state.CashShopConfiguration!.Packages.First().Price, Is.EqualTo(400));
    }

    /// <summary>UX-RAW-07 rejects negative prices and timed permanent items cleanly in EN and VI.</summary>
    [Test]
    public void ShopVipValidationRejectsNegativePricesAndTimedPermanentItemsInEnAndVi()
    {
        var baseOpts = ConfigHelperPresetService.ShopVipPresets[0].Options;

        // Negative VIP price
        var badVipEn = ConfigHelperPresetService.ValidateShopVipTuning(baseOpts with { VipBronzeWeeklyPrice = -1 }, vi: false);
        Assert.That(badVipEn.IsValid, Is.False);
        Assert.That(badVipEn.ErrorMessage, Does.Contain("negative"));

        var badVipVi = ConfigHelperPresetService.ValidateShopVipTuning(baseOpts with { VipGoldWeeklyPrice = -50 }, vi: true);
        Assert.That(badVipVi.IsValid, Is.False);
        Assert.That(badVipVi.ErrorMessage, Does.Contain("không được âm"));

        // Negative item price
        var negItemRows = ConfigHelperPresetService.CreateDefaultShopPricingRows();
        negItemRows[0].OriginalPrice = -10;
        var badItemEn = ConfigHelperPresetService.ValidateShopVipTuning(baseOpts with { Items = negItemRows }, vi: false);
        Assert.That(badItemEn.IsValid, Is.False);
        Assert.That(badItemEn.ErrorMessage, Does.Contain("negative"));

        // Timed permanent item (days > 0)
        var timedPermDaysRows = ConfigHelperPresetService.CreateDefaultShopPricingRows();
        timedPermDaysRows[1].IsPermanent = true;
        timedPermDaysRows[1].DurationDays = 7;
        var badPermEn = ConfigHelperPresetService.ValidateShopVipTuning(baseOpts with { Items = timedPermDaysRows }, vi: false);
        Assert.That(badPermEn.IsValid, Is.False);
        Assert.That(badPermEn.ErrorMessage, Does.Contain("Permanent"));

        var badPermVi = ConfigHelperPresetService.ValidateShopVipTuning(baseOpts with { Items = timedPermDaysRows }, vi: true);
        Assert.That(badPermVi.IsValid, Is.False);
        Assert.That(badPermVi.ErrorMessage, Does.Contain("Vĩnh viễn"));

        // Timed permanent item (seconds > 0)
        var timedPermSecsRows = ConfigHelperPresetService.CreateDefaultShopPricingRows();
        timedPermSecsRows[3].IsPermanent = true;
        timedPermSecsRows[3].DurationSeconds = 3600;
        var badPermSecs = ConfigHelperPresetService.ValidateShopVipTuning(baseOpts with { Items = timedPermSecsRows }, vi: false);
        Assert.That(badPermSecs.IsValid, Is.False);
        Assert.That(badPermSecs.ErrorMessage, Does.Contain("Permanent"));

        // Out-of-bounds discount
        var badDiscount = ConfigHelperPresetService.ValidateShopVipTuning(baseOpts with { GlobalDiscountPercent = 95 }, vi: false);
        Assert.That(badDiscount.IsValid, Is.False);

        // State validation rejects negative CashShop & VIP offer prices
        var provider = new InMemoryPersistenceContextProvider();
        using var setup = provider.CreateNewContext();
        var config = CreateSampleConfiguration(setup);
        var state = CreateSampleShopVipState(setup, config);
        state.CashShopConfiguration!.Packages.First().Price = -5;
        Assert.That(ConfigHelperPresetService.ValidateShopVipState(state, vi: false).IsValid, Is.False);
    }

    /// <summary>UX-RAW-07 applies discounted pricing, rolls back cleanly, and resets to safe defaults.</summary>
    [Test]
    public void ShopVipApplyResetAndRollbackWorkSafely()
    {
        var provider = new InMemoryPersistenceContextProvider();
        using var setup = provider.CreateNewContext();
        var config = CreateSampleConfiguration(setup);
        var state = CreateSampleShopVipState(setup, config);

        var promo = ConfigHelperPresetService.ShopVipPresets.Single(p => p.Id == "launch-promo-15");
        var apply = ConfigHelperPresetService.ApplyShopVipTuning(state, promo.Options, vi: false);
        Assert.That(apply.Success, Is.True);
        Assert.That(apply.RollbackSnapshot, Is.Not.Null);
        Assert.That(state.VipConfiguration!.Enabled, Is.True);
        Assert.That(state.VipConfiguration.Levels[0].Offers[0].Price, Is.EqualTo(85));
        Assert.That(state.CashShopConfiguration!.Packages.First().Price, Is.EqualTo(340));

        // Rollback restores original values
        var restored = ConfigHelperPresetService.RollbackShopVipSnapshot(state, apply.RollbackSnapshot!);
        Assert.That(restored, Is.GreaterThan(0));
        Assert.That(state.VipConfiguration.Enabled, Is.False);
        Assert.That(state.VipConfiguration.Levels[0].Offers[0].Price, Is.EqualTo(100));
        Assert.That(state.CashShopConfiguration.Packages.First().Price, Is.EqualTo(400));

        // Apply 30% sale + inject negative CashShop price, then Reset to Defaults
        var sale = ConfigHelperPresetService.ShopVipPresets.Single(p => p.Id == "weekend-flash-30");
        Assert.That(ConfigHelperPresetService.ApplyShopVipTuning(state, sale.Options, vi: false).Success, Is.True);
        state.CashShopConfiguration.Packages.First().Price = -100;

        var rows = sale.Options.Items.Select(r => r.Clone()).ToList();
        var reset = ConfigHelperPresetService.ResetShopVipToDefaults(state, rows);
        Assert.That(reset.Success, Is.True);
        Assert.That(state.VipConfiguration.Enabled, Is.False);
        Assert.That(state.VipConfiguration.Levels[0].Offers[0].Price, Is.EqualTo(100));
        Assert.That(state.CashShopConfiguration.Packages.First().Price, Is.EqualTo(0));
        Assert.That(rows.All(r => r.DiscountPercent == 0 && r.OriginalPrice >= 0), Is.True);
    }

    /// <summary>bUnit test verifying UX-RAW-07 renders EN/VI labels, discount preview, rejects timed permanent items and negative prices, and has 0 GitHub links.</summary>
    [Test]
    public async Task ConfigHelperShopVipSectionRendersEnViWithoutGithubLinksAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        GameConfiguration config;
        using (var setup = provider.CreateNewContext())
        {
            config = CreateSampleConfiguration(setup);
            CreateSampleShopVipState(setup, config);
            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        using var ctx = CreateBunitContext(provider, config, out _);
        var page = ctx.Render<ConfigHelper>();

        page.WaitForElement("#ch-shopvip-items-table", TimeSpan.FromSeconds(5));
        Assert.That(page.Markup, Does.Contain("9. Cash Shop, VIP &amp; WebShop Pricing Safety"));
        Assert.That(page.Markup, Does.Not.Contain(string.Concat("github", ".com")).IgnoreCase);

        // Accessible <label for=...> checks
        Assert.That(page.Find("label[for='ch-shopvip-discount']").TextContent, Does.Contain("Global Discount %"));
        Assert.That(page.Find("label[for='ch-shopvip-vip-bronze']").TextContent, Does.Contain("VIP Bronze 7d"));

        // Discount % preview via preset
        page.Find("#ch-shopvip-preset-weekend-flash-30").Click();
        var previewText = page.Find("#ch-shopvip-preview-table").TextContent;
        Assert.That(previewText, Does.Contain("30%"));
        Assert.That(previewText, Does.Contain("70"));

        // Reject timed permanent item
        page.Find("#ch-shopvip-item-cashshop-pet-perm-days").Change("7");
        page.Find("#ch-apply-shopvip-preset").Click();
        Assert.That(page.Find("#ch-status-banner").TextContent, Does.Contain("Permanent"));

        // Reset to defaults clears violations
        page.Find("#ch-reset-shopvip-defaults").Click();
        Assert.That(page.Find("#ch-status-banner").TextContent, Does.Contain("safe defaults"));

        // Reject negative price
        page.Find("#ch-shopvip-vip-bronze").Change("-10");
        page.Find("#ch-apply-shopvip-preset").Click();
        Assert.That(page.Find("#ch-status-banner").TextContent, Does.Contain("negative"));

        // Vietnamese localization check
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
        var pageVi = ctx.Render<ConfigHelper>();
        pageVi.WaitForElement("#ch-shopvip-items-table", TimeSpan.FromSeconds(5));
        Assert.That(pageVi.Markup, Does.Contain("9. An toàn giá Cash Shop, VIP &amp; WebShop"));
        Assert.That(pageVi.Find("label[for='ch-shopvip-discount']").TextContent, Does.Contain("Giảm giá chung %"));
        Assert.That(pageVi.Markup, Does.Not.Contain(string.Concat("github", ".com")).IgnoreCase);
    }

    /// <summary>UX-RAW-08 presets (Classic Retail, Guild-Friendly, Solo-Friendly) have EN/VI labels and non-mutating previews.</summary>
    [Test]
    public void GuildPartySocialPresetsHaveEnViLabelsAndNonMutatingPreview()
    {
        Assert.That(
            ConfigHelperPresetService.GuildPartySocialPresets.Select(p => p.Id).ToArray(),
            Is.EqualTo(new[] { "classic-retail", "guild-friendly", "solo-friendly" }));

        foreach (var preset in ConfigHelperPresetService.GuildPartySocialPresets)
        {
            Assert.That(preset.LocalizedName(false), Is.Not.Empty);
            Assert.That(preset.LocalizedName(true), Is.Not.Empty.And.Not.EqualTo(preset.LocalizedName(false)));
            Assert.That(preset.LocalizedDescription(false), Is.Not.Empty);
            Assert.That(preset.LocalizedDescription(true), Is.Not.Empty.And.Not.EqualTo(preset.LocalizedDescription(false)));
        }

        var provider = new InMemoryPersistenceContextProvider();
        using var setup = provider.CreateNewContext();
        var config = CreateSampleConfiguration(setup);
        var state = CreateSampleGuildPartySocialState(setup, config);

        var guildFriendly = ConfigHelperPresetService.GuildPartySocialPresets.Single(p => p.Id == "guild-friendly");
        var preview = ConfigHelperPresetService.PreviewGuildPartySocialTuning(state, guildFriendly.Options, vi: false);

        Assert.That(preview.ValidationError, Is.Null);
        Assert.That(preview.RowCount, Is.EqualTo(12));
        Assert.That(preview.Rows.Any(r => r.Id == "guild-min-level" && r.CurrentValue == "150" && r.NextValue == "50"), Is.True);
        Assert.That(preview.Rows.Any(r => r.Id == "guild-max-members" && r.CurrentValue == "80" && r.NextValue == "100"), Is.True);
        Assert.That(preview.Rows.Any(r => r.Id == "party-exp-5" && r.NextValue == "270% / 360%"), Is.True);
        Assert.That(preview.Rows.Any(r => r.Id == "post-zen-cost" && r.NextValue == "500 Zen"), Is.True);

        // Non-mutating check
        Assert.That(state.GuildLimits!.MinimumCreateLevel, Is.EqualTo(150));
        Assert.That(state.GuildLimits.MaximumMembers, Is.EqualTo(80));
        Assert.That(state.PostCommand!.ZenCost, Is.EqualTo(1_000));
        Assert.That(state.RateTuning!.PartyExpBonuses, Is.Empty);
    }

    /// <summary>UX-RAW-08 strict range validation rejects out-of-bounds Guild, Party-EXP, and Social values in EN and VI.</summary>
    [Test]
    public void GuildPartySocialValidationRejectsOutOfBoundsInputsInEnAndVi()
    {
        var baseOpts = ConfigHelperPresetService.GuildPartySocialPresets[0].Options;

        var badGuildLvlEn = ConfigHelperPresetService.ValidateGuildPartySocialTuning(baseOpts with { GuildMinimumCreateLevel = 401 }, vi: false);
        Assert.That(badGuildLvlEn.IsValid, Is.False);
        Assert.That(badGuildLvlEn.ErrorMessage, Does.Contain("Guild creation min-level"));

        var badGuildCapVi = ConfigHelperPresetService.ValidateGuildPartySocialTuning(baseOpts with { GuildMaximumMembers = 250 }, vi: true);
        Assert.That(badGuildCapVi.IsValid, Is.False);
        Assert.That(badGuildCapVi.ErrorMessage, Does.Contain("thành viên tối đa"));

        var badAllianceEn = ConfigHelperPresetService.ValidateGuildPartySocialTuning(baseOpts with { MaxAlliances = 15 }, vi: false);
        Assert.That(badAllianceEn.IsValid, Is.False);
        Assert.That(badAllianceEn.ErrorMessage, Does.Contain("Max alliances"));

        var badPartyExpEn = ConfigHelperPresetService.ValidateGuildPartySocialTuning(baseOpts with { Party3ExpPercent = 40 }, vi: false);
        Assert.That(badPartyExpEn.IsValid, Is.False);
        Assert.That(badPartyExpEn.ErrorMessage, Does.Contain("Party 3-member EXP"));

        var badPartyDiffVi = ConfigHelperPresetService.ValidateGuildPartySocialTuning(baseOpts with { Party5DiffClassExpPercent = 1200 }, vi: true);
        Assert.That(badPartyDiffVi.IsValid, Is.False);
        Assert.That(badPartyDiffVi.ErrorMessage, Does.Contain("5 người khác phái"));

        var badPostZenEn = ConfigHelperPresetService.ValidateGuildPartySocialTuning(baseOpts with { PostZenCost = -1 }, vi: false);
        Assert.That(badPostZenEn.IsValid, Is.False);
        Assert.That(badPostZenEn.ErrorMessage, Does.Contain("/post Zen cost"));

        var badWhisperVi = ConfigHelperPresetService.ValidateGuildPartySocialTuning(baseOpts with { WhisperMinimumLevel = 500 }, vi: true);
        Assert.That(badWhisperVi.IsValid, Is.False);
        Assert.That(badWhisperVi.ErrorMessage, Does.Contain("Whisper"));
    }

    /// <summary>UX-RAW-08 applies presets, rolls back cleanly, and resets to Classic Retail defaults.</summary>
    [Test]
    public void GuildPartySocialApplyRollbackAndResetWorkSafely()
    {
        var provider = new InMemoryPersistenceContextProvider();
        using var setup = provider.CreateNewContext();
        var config = CreateSampleConfiguration(setup);
        var state = CreateSampleGuildPartySocialState(setup, config);

        var soloFriendly = ConfigHelperPresetService.GuildPartySocialPresets.Single(p => p.Id == "solo-friendly");
        var apply = ConfigHelperPresetService.ApplyGuildPartySocialTuning(state, soloFriendly.Options, setup, vi: false);
        Assert.That(apply.Success, Is.True);
        Assert.That(apply.RollbackSnapshot, Is.Not.Null);
        Assert.That(state.GuildLimits!.MinimumCreateLevel, Is.EqualTo(100));
        Assert.That(state.GuildLimits.MaximumMembers, Is.EqualTo(50));
        Assert.That(ConfigHelperPresetService.ReadMaxAlliances(config), Is.EqualTo(3));
        Assert.That(state.RateTuning!.Enabled, Is.True);
        Assert.That(state.RateTuning.PartyExpBonuses.Single(e => e.PartySize == 5).ExpPercent, Is.EqualTo(195));
        Assert.That(state.PostCommand!.MinimumLevel, Is.EqualTo(10));
        Assert.That(state.PostCommand.ZenCost, Is.EqualTo(0));
        Assert.That(state.ChatSpamGuard!.WhisperMinimumLevel, Is.EqualTo(0));

        // Rollback restores original values
        var restored = ConfigHelperPresetService.RollbackGuildPartySocialSnapshot(state, apply.RollbackSnapshot!, setup);
        Assert.That(restored, Is.GreaterThan(0));
        Assert.That(state.GuildLimits.MinimumCreateLevel, Is.EqualTo(150));
        Assert.That(state.GuildLimits.MaximumMembers, Is.EqualTo(80));
        Assert.That(ConfigHelperPresetService.ReadMaxAlliances(config), Is.EqualTo(5));
        Assert.That(state.RateTuning.Enabled, Is.False);
        Assert.That(state.PostCommand.MinimumLevel, Is.EqualTo(0));
        Assert.That(state.PostCommand.ZenCost, Is.EqualTo(1_000));

        // Apply Guild-Friendly then Reset to Classic Retail defaults
        var guildFriendly = ConfigHelperPresetService.GuildPartySocialPresets.Single(p => p.Id == "guild-friendly");
        Assert.That(ConfigHelperPresetService.ApplyGuildPartySocialTuning(state, guildFriendly.Options, setup).Success, Is.True);
        Assert.That(state.GuildLimits.MinimumCreateLevel, Is.EqualTo(50));
        Assert.That(state.ChatSpamGuard.WhisperMinimumLevel, Is.EqualTo(1));

        var reset = ConfigHelperPresetService.ResetGuildPartySocialToDefaults(state, setup);
        Assert.That(reset.Success, Is.True);
        Assert.That(state.GuildLimits.MinimumCreateLevel, Is.EqualTo(150));
        Assert.That(state.GuildLimits.MaximumMembers, Is.EqualTo(80));
        Assert.That(ConfigHelperPresetService.ReadMaxAlliances(config), Is.EqualTo(5));
        Assert.That(state.RateTuning.PartyExpBonuses.Single(e => e.PartySize == 5).DifferentClassesExpPercent, Is.EqualTo(300));
        Assert.That(state.PostCommand.ZenCost, Is.EqualTo(1_000));
        Assert.That(state.ChatSpamGuard.WhisperMinimumLevel, Is.EqualTo(0));
    }

    /// <summary>bUnit test verifying UX-RAW-08 renders EN/VI labels, presets, strict validation, reset-to-default, and 0 GitHub links.</summary>
    [Test]
    public async Task ConfigHelperGuildPartySocialSectionRendersEnViWithoutGithubLinksAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        GameConfiguration config;
        using (var setup = provider.CreateNewContext())
        {
            config = CreateSampleConfiguration(setup);
            CreateSampleGuildPartySocialState(setup, config);
            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        using var ctx = CreateBunitContext(provider, config, out _);
        var page = ctx.Render<ConfigHelper>();

        page.WaitForElement("#ch-gps-preview-table", TimeSpan.FromSeconds(5));
        Assert.That(page.Markup, Does.Contain("10. Guild, Alliance, Party-EXP &amp; Social Limits"));
        Assert.That(page.Markup, Does.Not.Contain(string.Concat("github", ".com")).IgnoreCase);

        // Accessible <label for=...> checks
        Assert.That(page.Find("label[for='ch-gps-guild-min-level']").TextContent, Does.Contain("Guild Create Min-Level"));
        Assert.That(page.Find("label[for='ch-gps-p5-diff']").TextContent, Does.Contain("5 Members Diff-Class %"));
        Assert.That(page.Find("label[for='ch-gps-post-zen']").TextContent, Does.Contain("/post Zen Cost"));
        Assert.That(page.Find("label[for='ch-gps-whisper-min-level']").TextContent, Does.Contain("Whisper Min Level"));

        // Load Guild-Friendly preset and verify preview
        page.Find("#ch-gps-preset-guild-friendly").Click();
        var previewText = page.Find("#ch-gps-preview-table").TextContent;
        Assert.That(previewText, Does.Contain("270% / 360%"));
        Assert.That(previewText, Does.Contain("500 Zen"));

        // Reject out-of-bounds value
        page.Find("#ch-gps-max-alliances").Change("25");
        page.Find("#ch-apply-gps-preset").Click();
        Assert.That(page.Find("#ch-status-banner").TextContent, Does.Contain("Max alliances"));

        // Reset to Classic Retail defaults
        page.Find("#ch-reset-gps-defaults").Click();
        Assert.That(page.Find("#ch-status-banner").TextContent, Does.Contain("Classic Retail defaults"));

        // Vietnamese localization check
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
        var pageVi = ctx.Render<ConfigHelper>();
        pageVi.WaitForElement("#ch-gps-preview-table", TimeSpan.FromSeconds(5));
        Assert.That(pageVi.Markup, Does.Contain("10. Bang hội, Liên minh, EXP Tổ đội &amp; Giới hạn Giao tiếp"));
        Assert.That(pageVi.Find("label[for='ch-gps-guild-min-level']").TextContent, Does.Contain("Cấp lập bang tối thiểu"));
        Assert.That(pageVi.Markup, Does.Not.Contain(string.Concat("github", ".com")).IgnoreCase);
    }

    /// <summary>UX-RAW-09 presets (Home/LAN Friendly, Public Balanced, Strict Anti-Flood) have EN/VI labels and non-mutating previews.</summary>
    [Test]
    public void SecurityGuardPresetsHaveEnViLabelsAndNonMutatingPreview()
    {
        Assert.That(
            ConfigHelperPresetService.SecurityGuardPresets.Select(p => p.Id).ToArray(),
            Is.EqualTo(new[] { "home-lan-friendly", "public-balanced", "strict-anti-flood" }));
        Assert.That(ConfigHelperPresetService.SecurityGuardPresets[0].NameEn, Is.EqualTo("Home/LAN Friendly"));
        Assert.That(ConfigHelperPresetService.SecurityGuardPresets[1].NameEn, Is.EqualTo("Public Balanced"));
        Assert.That(ConfigHelperPresetService.SecurityGuardPresets[2].NameEn, Is.EqualTo("Strict Anti-Flood"));

        foreach (var preset in ConfigHelperPresetService.SecurityGuardPresets)
        {
            Assert.That(preset.LocalizedName(false), Is.Not.Empty);
            Assert.That(preset.LocalizedName(true), Is.Not.Empty.And.Not.EqualTo(preset.LocalizedName(false)));
            Assert.That(preset.LocalizedDescription(false), Is.Not.Empty);
            Assert.That(preset.LocalizedDescription(true), Is.Not.Empty.And.Not.EqualTo(preset.LocalizedDescription(false)));
            Assert.That(preset.Options.ExemptLoopback, Is.True);
            Assert.That(preset.Options.AccountSafetyLockoutMinutes, Is.GreaterThanOrEqualTo(1));
            Assert.That(preset.Options.PreAuthBanSeconds, Is.GreaterThanOrEqualTo(1));
        }

        var state = CreateSampleSecurityGuardState();
        var strict = ConfigHelperPresetService.SecurityGuardPresets.Single(p => p.Id == "strict-anti-flood");
        var preview = ConfigHelperPresetService.PreviewSecurityGuardTuning(state, strict.Options, vi: false);

        Assert.That(preview.ValidationError, Is.Null);
        Assert.That(preview.RowCount, Is.EqualTo(10));
        Assert.That(preview.Rows.Any(r => r.Id == "sec-preauth-ip" && r.CurrentValue == "64" && r.NextValue == "24"), Is.True);
        Assert.That(preview.Rows.Any(r => r.Id == "sec-lockout-min" && r.CurrentValue == "30m" && r.NextValue == "60m"), Is.True);
        Assert.That(preview.Rows.Any(r => r.Id == "sec-flood" && r.NextValue == "180 / 3s (x2)"), Is.True);

        // Non-mutating check
        Assert.That(state.HostSettings!.PreAuthMaxConcurrentPerIp, Is.EqualTo(64));
        Assert.That(state.AccountSafety!.LockoutMinutes, Is.EqualTo(30));
        Assert.That(state.AntiCheat!.PacketFloodMaxPacketsPerWindow, Is.EqualTo(300));
    }

    /// <summary>UX-RAW-09 strict validation rejects 0 lockout, refuses 127.0.0.1/loopback lockout, and clamps safely.</summary>
    [Test]
    public void SecurityGuardValidationRejectsZeroLockoutAndLoopbackBanInEnAndVi()
    {
        var baseOpts = ConfigHelperPresetService.SecurityGuardPresets[1].Options;

        // 0 lockout minutes rejected in EN and VI
        var zeroLockoutMinEn = ConfigHelperPresetService.ValidateSecurityGuardTuning(baseOpts with { AccountSafetyLockoutMinutes = 0 }, vi: false);
        Assert.That(zeroLockoutMinEn.IsValid, Is.False);
        Assert.That(zeroLockoutMinEn.ErrorMessage, Does.Contain("cannot be 0"));

        var zeroLockoutMinVi = ConfigHelperPresetService.ValidateSecurityGuardTuning(baseOpts with { AccountSafetyLockoutMinutes = 0 }, vi: true);
        Assert.That(zeroLockoutMinVi.IsValid, Is.False);
        Assert.That(zeroLockoutMinVi.ErrorMessage, Does.Contain("không được bằng 0"));

        // 0 pre-auth ban seconds rejected in EN and VI
        var zeroBanSecEn = ConfigHelperPresetService.ValidateSecurityGuardTuning(baseOpts with { PreAuthBanSeconds = 0 }, vi: false);
        Assert.That(zeroBanSecEn.IsValid, Is.False);
        Assert.That(zeroBanSecEn.ErrorMessage, Does.Contain("cannot be 0"));

        var zeroBanSecVi = ConfigHelperPresetService.ValidateSecurityGuardTuning(baseOpts with { PreAuthBanSeconds = 0 }, vi: true);
        Assert.That(zeroBanSecVi.IsValid, Is.False);
        Assert.That(zeroBanSecVi.ErrorMessage, Does.Contain("không được bằng 0"));

        // Loopback exemption disabled or 127.0.0.1 / ::1 / localhost lockout refused
        var noLoopbackEn = ConfigHelperPresetService.ValidateSecurityGuardTuning(baseOpts with { ExemptLoopback = false }, vi: false);
        Assert.That(noLoopbackEn.IsValid, Is.False);
        Assert.That(noLoopbackEn.ErrorMessage, Does.Contain("127.0.0.1"));

        var noLoopbackVi = ConfigHelperPresetService.ValidateSecurityGuardTuning(baseOpts with { ExemptLoopback = false }, vi: true);
        Assert.That(noLoopbackVi.IsValid, Is.False);
        Assert.That(noLoopbackVi.ErrorMessage, Does.Contain("127.0.0.1"));

        Assert.That(ConfigHelperPresetService.ValidateSecurityGuardTuning(baseOpts, vi: false, targetLockoutIp: "127.0.0.1").IsValid, Is.False);
        Assert.That(ConfigHelperPresetService.ValidateSecurityGuardTuning(baseOpts, vi: false, targetLockoutIp: "::1").IsValid, Is.False);
        Assert.That(ConfigHelperPresetService.ValidateSecurityGuardTuning(baseOpts, vi: false, targetLockoutIp: "localhost").IsValid, Is.False);

        // Out-of-bounds IP-cap, packet-flood, and chat/trade limits
        Assert.That(ConfigHelperPresetService.ValidateSecurityGuardTuning(baseOpts with { PreAuthMaxConcurrentPerIp = 0 }, vi: false).IsValid, Is.False);
        Assert.That(ConfigHelperPresetService.ValidateSecurityGuardTuning(baseOpts with { PacketFloodMaxPacketsPerWindow = 5 }, vi: false).IsValid, Is.False);
        Assert.That(ConfigHelperPresetService.ValidateSecurityGuardTuning(baseOpts with { ChatRepeatSeconds = 0 }, vi: false).IsValid, Is.False);
        Assert.That(ConfigHelperPresetService.ValidateSecurityGuardTuning(baseOpts with { PostEscrowTradeCooldownHours = 200 }, vi: false).IsValid, Is.False);

        // Clamping never allows 0 lockout and always keeps loopback exempt
        var clamped = ConfigHelperPresetService.ClampSecurityGuardOptions(
            baseOpts with { ExemptLoopback = false, AccountSafetyLockoutMinutes = 0, PreAuthBanSeconds = 0, PreAuthMaxConcurrentPerIp = 0 });
        Assert.That(clamped.ExemptLoopback, Is.True);
        Assert.That(clamped.AccountSafetyLockoutMinutes, Is.GreaterThanOrEqualTo(1));
        Assert.That(clamped.PreAuthBanSeconds, Is.GreaterThanOrEqualTo(1));
        Assert.That(clamped.PreAuthMaxConcurrentPerIp, Is.GreaterThanOrEqualTo(1));
    }

    /// <summary>UX-RAW-09 applies presets, rolls back cleanly, and resets to Public Balanced defaults.</summary>
    [Test]
    public void SecurityGuardApplyRollbackAndResetWorkSafely()
    {
        var state = CreateSampleSecurityGuardState();

        var homeLan = ConfigHelperPresetService.SecurityGuardPresets.Single(p => p.Id == "home-lan-friendly");
        var apply = ConfigHelperPresetService.ApplySecurityGuardTuning(state, homeLan.Options, vi: false);
        Assert.That(apply.Success, Is.True);
        Assert.That(apply.RollbackSnapshot, Is.Not.Null);
        Assert.That(state.HostSettings!.PreAuthMaxConcurrentPerIp, Is.EqualTo(128));
        Assert.That(state.HostSettings.PreAuthExemptLoopback, Is.True);
        Assert.That(state.AntiCheat!.MaxConnectionsPerIp, Is.EqualTo(16));
        Assert.That(state.AntiCheat.ExemptLoopbackFromIpLimit, Is.True);
        Assert.That(state.LoginLimits!.MaxWindowsPerIp, Is.EqualTo(16));
        Assert.That(state.LoginLimits.ExemptHostPc, Is.True);
        Assert.That(state.AccountSafety!.LockoutMinutes, Is.EqualTo(5));
        Assert.That(state.ChatSpamGuard!.MaximumRepeats, Is.EqualTo(5));
        Assert.That(state.Escrow!.PostEscrowTradeCooldownHours, Is.EqualTo(1));

        // Rollback restores original values
        var restored = ConfigHelperPresetService.RollbackSecurityGuardSnapshot(state, apply.RollbackSnapshot!);
        Assert.That(restored, Is.GreaterThan(0));
        Assert.That(state.HostSettings.PreAuthMaxConcurrentPerIp, Is.EqualTo(64));
        Assert.That(state.AccountSafety.LockoutMinutes, Is.EqualTo(30));
        Assert.That(state.Escrow.PostEscrowTradeCooldownHours, Is.EqualTo(24));

        // Apply Strict Anti-Flood then Reset to Public Balanced defaults
        var strict = ConfigHelperPresetService.SecurityGuardPresets.Single(p => p.Id == "strict-anti-flood");
        Assert.That(ConfigHelperPresetService.ApplySecurityGuardTuning(state, strict.Options).Success, Is.True);
        Assert.That(state.AccountSafety.LockoutMinutes, Is.EqualTo(60));
        Assert.That(state.AntiCheat.PacketFloodMaxPacketsPerWindow, Is.EqualTo(180));

        var reset = ConfigHelperPresetService.ResetSecurityGuardToDefaults(state);
        Assert.That(reset.Success, Is.True);
        Assert.That(state.HostSettings.PreAuthMaxConcurrentPerIp, Is.EqualTo(64));
        Assert.That(state.HostSettings.PreAuthExemptLoopback, Is.True);
        Assert.That(state.AccountSafety.LockoutMinutes, Is.EqualTo(30));
        Assert.That(state.AntiCheat.PacketFloodMaxPacketsPerWindow, Is.EqualTo(300));
        Assert.That(state.ChatSpamGuard.MaximumRepeats, Is.EqualTo(3));
        Assert.That(state.Escrow.PostEscrowTradeCooldownHours, Is.EqualTo(24));
    }

    /// <summary>bUnit test verifying UX-RAW-09 renders EN/VI labels, presets, rejects 0 lockout and 127.0.0.1 lockout, resets to defaults, and has 0 GitHub links.</summary>
    [Test]
    public async Task ConfigHelperSecurityGuardSectionRendersEnViWithoutGithubLinksAsync()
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

        page.WaitForElement("#ch-sec-preview-table", TimeSpan.FromSeconds(5));
        Assert.That(page.Markup, Does.Contain("11. Anti-Flood, Login-Rate &amp; IP-Cap Security Guard"));
        Assert.That(page.Markup, Does.Not.Contain(string.Concat("github", ".com")).IgnoreCase);

        // Accessible <label for=...> checks
        Assert.That(page.Find("label[for='ch-sec-preauth-max-ip']").TextContent, Does.Contain("Pre-Auth Max Concurrent / IP"));
        Assert.That(page.Find("label[for='ch-sec-exempt-loopback']").TextContent, Does.Contain("127.0.0.1"));
        Assert.That(page.Find("label[for='ch-sec-lockout-minutes']").TextContent, Does.Contain("Lockout Minutes"));
        Assert.That(page.Find("label[for='ch-sec-flood-max-packets']").TextContent, Does.Contain("Max Packets / Window"));
        Assert.That(page.Find("label[for='ch-sec-trade-cooldown-hours']").TextContent, Does.Contain("Trade Cooldown Hours"));

        // Load Strict Anti-Flood preset and verify preview
        page.Find("#ch-sec-preset-strict-anti-flood").Click();
        var previewText = page.Find("#ch-sec-preview-table").TextContent;
        Assert.That(previewText, Does.Contain("60m"));
        Assert.That(previewText, Does.Contain("180 / 3s (x2)"));

        // Reject 0 lockout
        page.Find("#ch-sec-lockout-minutes").Change("0");
        page.Find("#ch-apply-sec-preset").Click();
        Assert.That(page.Find("#ch-status-banner").TextContent, Does.Contain("cannot be 0"));

        // Restore valid lockout and verify disabling 127.0.0.1 loopback exemption is refused
        page.Find("#ch-sec-lockout-minutes").Change("15");
        page.Find("#ch-sec-exempt-loopback").Change(false);
        page.Find("#ch-apply-sec-preset").Click();
        Assert.That(page.Find("#ch-status-banner").TextContent, Does.Contain("127.0.0.1"));

        // Reset to Public Balanced defaults
        page.Find("#ch-reset-sec-defaults").Click();
        Assert.That(page.Find("#ch-status-banner").TextContent, Does.Contain("Public Balanced"));

        // Vietnamese localization check
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
        var pageVi = ctx.Render<ConfigHelper>();
        pageVi.WaitForElement("#ch-sec-preview-table", TimeSpan.FromSeconds(5));
        Assert.That(pageVi.Markup, Does.Contain("11. Bảo vệ Chống Flood, Giới hạn Đăng nhập &amp; Giới hạn IP"));
        Assert.That(pageVi.Find("label[for='ch-sec-lockout-minutes']").TextContent, Does.Contain("Thời gian khóa"));
        Assert.That(pageVi.Markup, Does.Not.Contain(string.Concat("github", ".com")).IgnoreCase);
    }

    /// <summary>UX-RAW-10 presets (S9 Retail, S9 Fast Progression) have EN/VI labels and non-mutating previews.</summary>
    [Test]
    public void SeasonNinePresetsHaveEnViLabelsAndNonMutatingPreview()
    {
        Assert.That(
            ConfigHelperPresetService.SeasonNinePresets.Select(p => p.Id).ToArray(),
            Is.EqualTo(new[] { "s9-retail", "s9-fast-progression" }));
        Assert.That(ConfigHelperPresetService.SeasonNinePresets[0].NameEn, Is.EqualTo("S9 Retail"));
        Assert.That(ConfigHelperPresetService.SeasonNinePresets[1].NameEn, Is.EqualTo("S9 Fast Progression"));

        foreach (var preset in ConfigHelperPresetService.SeasonNinePresets)
        {
            Assert.That(preset.LocalizedName(false), Is.Not.Empty);
            Assert.That(preset.LocalizedName(true), Is.Not.Empty.And.Not.EqualTo(preset.LocalizedName(false)));
            Assert.That(preset.LocalizedDescription(false), Is.Not.Empty);
            Assert.That(preset.LocalizedDescription(true), Is.Not.Empty.And.Not.EqualTo(preset.LocalizedDescription(false)));
            Assert.That(preset.Options.MuunEvoPointMultiplier, Is.InRange(0.1, 10.0));
        }

        var state = CreateSampleSeasonNineState();
        var fast = ConfigHelperPresetService.SeasonNinePresets.Single(p => p.Id == "s9-fast-progression");

        // Hidden on non-S9
        var nonS9Preview = ConfigHelperPresetService.PreviewSeasonNineTuning(state, fast.Options, isSeasonNine: false, vi: false);
        Assert.That(nonS9Preview.RowCount, Is.EqualTo(0));
        Assert.That(nonS9Preview.Rows, Is.Empty);

        // Visible on S9
        var preview = ConfigHelperPresetService.PreviewSeasonNineTuning(state, fast.Options, isSeasonNine: true, vi: false);
        Assert.That(preview.ValidationError, Is.Null);
        Assert.That(preview.RowCount, Is.EqualTo(5));
        Assert.That(preview.Rows.Any(r => r.Id == "s9-master-cap" && r.CurrentValue == "330" && r.NextValue == "400"), Is.True);
        Assert.That(preview.Rows.Any(r => r.Id == "s9-muun-evo" && r.CurrentValue == "1.0x" && r.NextValue == "2.5x"), Is.True);
        Assert.That(preview.Rows.Any(r => r.Id == "s9-pentagram-materials" && r.CurrentValue == "On" && r.NextValue == "Off"), Is.True);
        Assert.That(preview.Rows.Any(r => r.Id == "s9-pentagram-monsters" && r.CurrentValue == "On" && r.NextValue == "On"), Is.True);
        Assert.That(preview.Rows.Any(r => r.Id == "s9-pentagram-crit" && r.CurrentValue == "20%" && r.NextValue == "35%"), Is.True);

        // Non-mutating check
        Assert.That(state.SeasonNineSystems!.MasterLevelMaxCap, Is.EqualTo((short)330));
        Assert.That(state.SeasonNineSystems.MuunEvoPointMultiplier, Is.EqualTo(1.0));
        Assert.That(state.SeasonNineSystems.PentagramMaterialsEnabled, Is.True);
        Assert.That(state.SeasonNineSystems.PentagramCriticalBonusPct, Is.EqualTo(20));
    }

    /// <summary>UX-RAW-10 strict numeric validation rejects out-of-bounds values in EN/VI and blocks non-S9 apply.</summary>
    [Test]
    public void SeasonNineValidationAndClampingRejectOutOfBoundsInEnAndVi()
    {
        var baseOpts = ConfigHelperPresetService.SeasonNinePresets[0].Options;

        var badMasterLow = ConfigHelperPresetService.ValidateSeasonNineTuning(baseOpts with { MasterLevelMaxCap = 199 }, vi: false);
        Assert.That(badMasterLow.IsValid, Is.False);
        Assert.That(badMasterLow.ErrorMessage, Does.Contain("200").And.Contain("400"));

        var badMasterHighVi = ConfigHelperPresetService.ValidateSeasonNineTuning(baseOpts with { MasterLevelMaxCap = 401 }, vi: true);
        Assert.That(badMasterHighVi.IsValid, Is.False);
        Assert.That(badMasterHighVi.ErrorMessage, Does.Contain("200").And.Contain("400"));

        // Decimal double 0.1..10.0 validation
        Assert.That(ConfigHelperPresetService.ValidateSeasonNineTuning(baseOpts with { MuunEvoPointMultiplier = 0.1 }, vi: false).IsValid, Is.True);
        Assert.That(ConfigHelperPresetService.ValidateSeasonNineTuning(baseOpts with { MuunEvoPointMultiplier = 1.75 }, vi: false).IsValid, Is.True);
        Assert.That(ConfigHelperPresetService.ValidateSeasonNineTuning(baseOpts with { MuunEvoPointMultiplier = 10.0 }, vi: false).IsValid, Is.True);
        Assert.That(ConfigHelperPresetService.ValidateSeasonNineTuning(baseOpts with { MuunEvoPointMultiplier = 0.05 }, vi: false).IsValid, Is.False);
        Assert.That(ConfigHelperPresetService.ValidateSeasonNineTuning(baseOpts with { MuunEvoPointMultiplier = 10.1 }, vi: true).IsValid, Is.False);
        Assert.That(ConfigHelperPresetService.ValidateSeasonNineTuning(baseOpts with { MuunEvoPointMultiplier = double.NaN }, vi: false).IsValid, Is.False);
        Assert.That(ConfigHelperPresetService.ValidateSeasonNineTuning(baseOpts with { MuunEvoPointMultiplier = double.PositiveInfinity }, vi: true).IsValid, Is.False);

        // Pentagram critical bonus pct
        Assert.That(ConfigHelperPresetService.ValidateSeasonNineTuning(baseOpts with { PentagramCriticalBonusPct = -1 }, vi: false).IsValid, Is.False);
        Assert.That(ConfigHelperPresetService.ValidateSeasonNineTuning(baseOpts with { PentagramCriticalBonusPct = 201 }, vi: true).IsValid, Is.False);

        // Clamping
        var clamped = ConfigHelperPresetService.ClampSeasonNineOptions(new ConfigHelperPresetService.SeasonNineTuningOptions(500, 15.0, false, false, 300));
        Assert.That(clamped.MasterLevelMaxCap, Is.EqualTo((short)400));
        Assert.That(clamped.MuunEvoPointMultiplier, Is.EqualTo(10.0));
        Assert.That(clamped.PentagramCriticalBonusPct, Is.EqualTo(200));

        // Non-S9 apply is rejected without mutation
        var state = CreateSampleSeasonNineState();
        var nonS9Apply = ConfigHelperPresetService.ApplySeasonNineTuning(state, baseOpts with { MasterLevelMaxCap = 400 }, isSeasonNine: false, vi: false);
        Assert.That(nonS9Apply.Success, Is.False);
        Assert.That(nonS9Apply.ErrorMessage, Does.Contain("Season 9"));
        Assert.That(state.SeasonNineSystems!.MasterLevelMaxCap, Is.EqualTo((short)330));
    }

    /// <summary>UX-RAW-10 applies presets, supports decimal double MuunEvoPointMultiplier, rolls back, and resets to S9 Retail.</summary>
    [Test]
    public void SeasonNineApplyRollbackAndResetWorkSafely()
    {
        var state = CreateSampleSeasonNineState();
        var fast = ConfigHelperPresetService.SeasonNinePresets.Single(p => p.Id == "s9-fast-progression");

        var apply = ConfigHelperPresetService.ApplySeasonNineTuning(state, fast.Options, isSeasonNine: true, vi: false);
        Assert.That(apply.Success, Is.True);
        Assert.That(apply.RollbackSnapshot, Is.Not.Null);
        Assert.That(apply.UpdatedCount, Is.EqualTo(5));
        Assert.That(state.SeasonNineSystems!.MasterLevelMaxCap, Is.EqualTo((short)400));
        Assert.That(state.SeasonNineSystems.MuunEvoPointMultiplier, Is.EqualTo(2.5));
        Assert.That(state.SeasonNineSystems.PentagramMaterialsEnabled, Is.False);
        Assert.That(state.SeasonNineSystems.PentagramMonstersHaveElements, Is.True);
        Assert.That(state.SeasonNineSystems.PentagramCriticalBonusPct, Is.EqualTo(35));

        // Rollback restores original values
        var restored = ConfigHelperPresetService.RollbackSeasonNineSnapshot(state, apply.RollbackSnapshot!, isSeasonNine: true);
        Assert.That(restored, Is.EqualTo(5));
        Assert.That(state.SeasonNineSystems.MasterLevelMaxCap, Is.EqualTo((short)330));
        Assert.That(state.SeasonNineSystems.MuunEvoPointMultiplier, Is.EqualTo(1.0));
        Assert.That(state.SeasonNineSystems.PentagramMaterialsEnabled, Is.True);
        Assert.That(state.SeasonNineSystems.PentagramCriticalBonusPct, Is.EqualTo(20));

        // Apply custom decimal double and reset to S9 Retail defaults
        var customOpts = new ConfigHelperPresetService.SeasonNineTuningOptions(360, 3.4, false, false, 50);
        Assert.That(ConfigHelperPresetService.ApplySeasonNineTuning(state, customOpts, isSeasonNine: true).Success, Is.True);
        Assert.That(state.SeasonNineSystems.MuunEvoPointMultiplier, Is.EqualTo(3.4));
        Assert.That(state.SeasonNineSystems.PentagramMonstersHaveElements, Is.False);

        var reset = ConfigHelperPresetService.ResetSeasonNineToDefaults(state, isSeasonNine: true);
        Assert.That(reset.Success, Is.True);
        Assert.That(state.SeasonNineSystems.MasterLevelMaxCap, Is.EqualTo((short)330));
        Assert.That(state.SeasonNineSystems.MuunEvoPointMultiplier, Is.EqualTo(1.0));
        Assert.That(state.SeasonNineSystems.PentagramMaterialsEnabled, Is.True);
        Assert.That(state.SeasonNineSystems.PentagramMonstersHaveElements, Is.True);
        Assert.That(state.SeasonNineSystems.PentagramCriticalBonusPct, Is.EqualTo(20));
    }

    /// <summary>bUnit test verifying UX-RAW-10 is cleanly hidden on Classic &amp; S6.3, visible on S9, localized EN/VI, and has 0 GitHub links.</summary>
    [Test]
    public async Task ConfigHelperSeasonNineSectionGatedBySeasonAndRendersEnViWithoutGithubLinksAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        GameConfiguration config;
        using (var setup = provider.CreateNewContext())
        {
            config = CreateSampleConfiguration(setup);
            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        // Cleanly hidden on Classic
        using (var classicCtx = CreateBunitContext(provider, config, out _))
        {
            classicCtx.Services.AddSingleton(new AdminPanelSeason(HnmoSeasonInstance.Classic));
            var classicPage = classicCtx.Render<ConfigHelper>();
            classicPage.WaitForElement("#ch-skill-preset-list", TimeSpan.FromSeconds(5));
            Assert.That(classicPage.FindAll("#ch-s9-tuning-section"), Is.Empty);
            Assert.That(classicPage.FindAll("#ch-s9-preset-list"), Is.Empty);
        }

        // Cleanly hidden on S6.3
        using (var s6Ctx = CreateBunitContext(provider, config, out _))
        {
            s6Ctx.Services.AddSingleton(new AdminPanelSeason(HnmoSeasonInstance.SeasonSix));
            var s6Page = s6Ctx.Render<ConfigHelper>();
            s6Page.WaitForElement("#ch-skill-preset-list", TimeSpan.FromSeconds(5));
            Assert.That(s6Page.FindAll("#ch-s9-tuning-section"), Is.Empty);
            Assert.That(s6Page.FindAll("#ch-s9-preset-list"), Is.Empty);
        }

        // Visible on S9
        using var s9Ctx = CreateBunitContext(provider, config, out _);
        s9Ctx.Services.AddSingleton(new AdminPanelSeason(HnmoSeasonInstance.SeasonNine));
        var page = s9Ctx.Render<ConfigHelper>();

        page.WaitForElement("#ch-s9-preview-table", TimeSpan.FromSeconds(5));
        Assert.That(page.Markup, Does.Contain("12. Season 9 Master Skill, Muun &amp; Pentagram Tuning"));
        Assert.That(page.Markup, Does.Not.Contain(string.Concat("github", ".com")).IgnoreCase);

        // Accessible <label for=...> checks
        Assert.That(page.Find("label[for='ch-s9-master-cap']").TextContent, Does.Contain("Master Level Max Cap"));
        Assert.That(page.Find("label[for='ch-s9-muun-evo']").TextContent, Does.Contain("Muun Evo Point Multiplier"));
        Assert.That(page.Find("label[for='ch-s9-pentagram-materials']").TextContent, Does.Contain("Pentagram Materials Enabled"));
        Assert.That(page.Find("label[for='ch-s9-pentagram-monsters']").TextContent, Does.Contain("Monsters Have Elements"));
        Assert.That(page.Find("label[for='ch-s9-pentagram-crit']").TextContent, Does.Contain("Pentagram Crit Bonus %"));

        // Load S9 Fast Progression preset and verify preview
        page.Find("#ch-s9-preset-s9-fast-progression").Click();
        var previewText = page.Find("#ch-s9-preview-table").TextContent;
        Assert.That(previewText, Does.Contain("400"));
        Assert.That(previewText, Does.Contain("2.5x"));
        Assert.That(previewText, Does.Contain("35%"));

        // Reject out-of-bounds decimal MuunEvoPointMultiplier
        page.Find("#ch-s9-muun-evo").Change("12.5");
        page.Find("#ch-apply-s9-preset").Click();
        Assert.That(page.Find("#ch-status-banner").TextContent, Does.Contain("0.1").And.Contain("10.0"));

        // Accept valid decimal MuunEvoPointMultiplier
        page.Find("#ch-s9-muun-evo").Change("1.8");
        page.Find("#ch-apply-s9-preset").Click();
        Assert.That(page.Find("#ch-status-banner").TextContent, Does.Contain("Applied Season 9"));

        // Reset to S9 Retail defaults
        page.Find("#ch-reset-s9-defaults").Click();
        Assert.That(page.Find("#ch-status-banner").TextContent, Does.Contain("S9 Retail defaults"));

        // Vietnamese localization check
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
        var pageVi = s9Ctx.Render<ConfigHelper>();
        pageVi.WaitForElement("#ch-s9-preview-table", TimeSpan.FromSeconds(5));
        Assert.That(pageVi.Markup, Does.Contain("12. Cân chỉnh Master Skill, Muun &amp; Pentagram Season 9"));
        Assert.That(pageVi.Find("label[for='ch-s9-master-cap']").TextContent, Does.Contain("Trần cấp Master"));
        Assert.That(pageVi.Find("label[for='ch-s9-muun-evo']").TextContent, Does.Contain("Hệ số điểm tiến hóa Muun"));
        Assert.That(pageVi.Markup, Does.Not.Contain(string.Concat("github", ".com")).IgnoreCase);
    }

    /// <summary>Unit tests verifying UX-RAW-11 Master Hub catalog indexing, EN/VI search, season gating, and non-mutating preview.</summary>
    [Test]
    public void MasterHubCatalogIndexesAllTenCategoriesFiltersByEnViAndSeasonAndPreviewsNonMutating()
    {
        // All 10 UX-RAW-01..10 tickets and all 12 sections are indexed
        var ticketIds = ConfigHelperPresetService.CatalogEntries
            .Select(e => e.TicketId)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(t => t, StringComparer.Ordinal)
            .ToArray();
        Assert.That(ticketIds, Is.EqualTo(new[]
        {
            "UX-RAW-01", "UX-RAW-02", "UX-RAW-03", "UX-RAW-04", "UX-RAW-05",
            "UX-RAW-06", "UX-RAW-07", "UX-RAW-08", "UX-RAW-09", "UX-RAW-10",
        }));
        Assert.That(ConfigHelperPresetService.MasterHubSections.Select(s => s.SectionAnchor), Is.EqualTo(new[]
        {
            "#section-1", "#section-2", "#section-3", "#section-4", "#section-5", "#section-6",
            "#section-7", "#section-8", "#section-9", "#section-10", "#section-11", "#section-12",
        }));

        // EN search across key presets/terms
        var darkElfHits = ConfigHelperPresetService.SearchPresetCatalog("Dark Elf", ConfigHelperPresetService.CatalogSeasonAll);
        Assert.That(darkElfHits.Any(e => e.TicketId == "UX-RAW-03" && e.PresetId == "3h"), Is.True);

        var pentagramHits = ConfigHelperPresetService.SearchPresetCatalog("Pentagram", ConfigHelperPresetService.CatalogSeasonAll);
        Assert.That(pentagramHits.Any(e => e.TicketId == "UX-RAW-10" && e.IsSeasonNineOnly), Is.True);

        var antiFloodHits = ConfigHelperPresetService.SearchPresetCatalog("Anti-Flood", ConfigHelperPresetService.CatalogSeasonAll);
        Assert.That(antiFloodHits.Any(e => e.TicketId == "UX-RAW-09"), Is.True);

        var zenHits = ConfigHelperPresetService.SearchPresetCatalog("Zen", ConfigHelperPresetService.CatalogSeasonAll);
        Assert.That(zenHits.Any(e => e.TicketId == "UX-RAW-05"), Is.True);

        var guildHits = ConfigHelperPresetService.SearchPresetCatalog("Guild", ConfigHelperPresetService.CatalogSeasonAll);
        Assert.That(guildHits.Any(e => e.TicketId == "UX-RAW-08"), Is.True);

        // VI search
        var viFloodHits = ConfigHelperPresetService.SearchPresetCatalog("Chống Flood", ConfigHelperPresetService.CatalogSeasonAll);
        Assert.That(viFloodHits.Any(e => e.TicketId == "UX-RAW-09"), Is.True);

        var viGuildHits = ConfigHelperPresetService.SearchPresetCatalog("Bang hội", ConfigHelperPresetService.CatalogSeasonAll);
        Assert.That(viGuildHits.Any(e => e.TicketId == "UX-RAW-08"), Is.True);

        // Season filtering: Classic excludes S9 Master/Muun/Pentagram AND excludes Gens
        var classicEntries = ConfigHelperPresetService.SearchPresetCatalog(null, HnmoSeasonInstance.Classic);
        Assert.That(classicEntries.Any(e => e.IsSeasonNineOnly), Is.False);
        Assert.That(classicEntries.Any(e => e.IsGensOnly), Is.False);
        Assert.That(classicEntries.Any(e => e.TicketId == "UX-RAW-04" && !e.IsGensOnly), Is.True);

        // S6.3 excludes S9-only, keeps Gens
        var s6Entries = ConfigHelperPresetService.SearchPresetCatalog(null, "S6.3");
        Assert.That(s6Entries.Any(e => e.IsSeasonNineOnly), Is.False);
        Assert.That(s6Entries.Any(e => e.IsGensOnly), Is.True);

        // S9 includes S9-only and Gens
        var s9Entries = ConfigHelperPresetService.SearchPresetCatalog(null, HnmoSeasonInstance.SeasonNine);
        Assert.That(s9Entries.Any(e => e.IsSeasonNineOnly), Is.True);
        Assert.That(s9Entries.Any(e => e.IsGensOnly), Is.True);

        // Current Season resolves via currentSeason parameter
        var currentAsClassic = ConfigHelperPresetService.SearchPresetCatalog(
            "Pentagram",
            ConfigHelperPresetService.CatalogSeasonCurrent,
            HnmoSeasonInstance.Classic);
        Assert.That(currentAsClassic, Is.Empty);

        // Quick Preset Preview is non-mutating and provides EN/VI summary & affected settings
        var targetEntry = darkElfHits.First(e => e.PresetId == "3h");
        var preview = ConfigHelperPresetService.PreviewCatalogPreset(targetEntry.EntryId);
        Assert.That(preview, Is.Not.Null);
        Assert.That(preview!.SectionAnchor, Is.EqualTo("#section-5"));
        Assert.That(preview.LocalizedAffectedSettings(vi: false), Is.Not.Empty);
        Assert.That(preview.LocalizedAffectedSettings(vi: true), Is.Not.Empty);
    }

    /// <summary>bUnit test verifying UX-RAW-11 Master Hub renders in EN &amp; VI with search, season filter, quick preview, section anchors, and 0 GitHub links.</summary>
    [Test]
    public async Task ConfigHelperMasterHubRendersEnViSearchSeasonFilterPreviewWithoutGithubLinksAsync()
    {
        var originalCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
            var provider = new InMemoryPersistenceContextProvider();
            GameConfiguration config;
            using (var setup = provider.CreateNewContext())
            {
                config = CreateSampleConfiguration(setup);
                config.MaximumInventoryMoney = 2_000_000_000;
                config.MaximumVaultMoney = 2_000_000_000;
                await setup.SaveChangesAsync().ConfigureAwait(false);
            }

            using var ctx = CreateBunitContext(provider, config, out _);
            ctx.Services.AddSingleton(new AdminPanelSeason(HnmoSeasonInstance.SeasonNine));
            var page = ctx.Render<ConfigHelper>();

            page.WaitForElement("#ch-master-hub", TimeSpan.FromSeconds(5));
            Assert.That(page.Markup, Does.Not.Contain(string.Concat("github", ".com")).IgnoreCase);
            Assert.That(page.Markup, Does.Not.Contain(string.Concat("github", ".io")).IgnoreCase);
            Assert.That(page.Markup, Does.Not.Contain(string.Concat("githubusercontent", ".com")).IgnoreCase);

            // Accessible <label for=...> checks
            Assert.That(page.Find("label[for='ch-hub-search']").TextContent, Does.Contain("Search Presets"));
            Assert.That(page.Find("label[for='ch-hub-season']").TextContent, Does.Contain("Season Filter"));

            // Quick-jump anchor links #section-1 .. #section-12
            for (var i = 1; i <= 12; i++)
            {
                var anchor = page.Find($"#ch-hub-jump-{i}");
                Assert.That(anchor.GetAttribute("href"), Is.EqualTo($"#section-{i}"));
                Assert.That(page.Find($"#section-{i}"), Is.Not.Null);
            }

            // Live search for "Dark Elf" & open Quick Preset Preview
            page.Find("#ch-hub-search").Input("Dark Elf");
            Assert.That(page.Find("#ch-hub-results").TextContent, Does.Contain("UX-RAW-03"));
            page.Find("button[id='ch-hub-preview-btn-ux-raw-03:schedule:3h']").Click();
            var previewPanel = page.Find("#ch-hub-preview-panel");
            Assert.That(previewPanel.TextContent, Does.Contain("180 minutes"));

            // Season filter to Classic hides S9 Pentagram & Gens
            page.Find("#ch-hub-search").Input("Pentagram");
            page.Find("#ch-hub-season").Change(HnmoSeasonInstance.Classic);
            Assert.That(page.Find("#ch-hub-empty").TextContent, Does.Contain("No matching presets"));
            Assert.That(page.FindAll("#ch-hub-jump-12"), Is.Empty);

            // Vietnamese localization check
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
            var pageVi = ctx.Render<ConfigHelper>();
            pageVi.WaitForElement("#ch-master-hub", TimeSpan.FromSeconds(5));
            Assert.That(pageVi.Markup, Does.Contain("Trung tâm Cấu hình &amp; Danh mục Gói Cài Sẵn"));
            Assert.That(pageVi.Find("label[for='ch-hub-search']").TextContent, Does.Contain("Tìm gói cấu hình"));
            Assert.That(pageVi.Find("label[for='ch-hub-season']").TextContent, Does.Contain("Lọc theo Mùa"));
            Assert.That(pageVi.Markup, Does.Not.Contain(string.Concat("github", ".com")).IgnoreCase);
        }
        finally
        {
            CultureInfo.CurrentUICulture = originalCulture;
        }
    }

    /// <summary>UX-RAW-12: Secret-free JSON export round-trips cleanly and contains zero secret or connection-string keys.</summary>
    [Test]
    public void PresetJsonExportRoundTripsWithoutAnySecretKeys()
    {
        var doc = CreateSamplePresetDocument();
        var json = ConfigHelperPresetService.ExportPresetJson(doc);

        Assert.That(json, Is.Not.Empty);
        Assert.That(ConfigHelperPresetService.FindSecretKeyViolation(json), Is.Null);
        Assert.That(json, Does.Not.Contain("connectionString").IgnoreCase);
        Assert.That(json, Does.Not.Contain("password").IgnoreCase);
        Assert.That(json, Does.Not.Contain("apiKey").IgnoreCase);
        Assert.That(json, Does.Not.Contain("secret").IgnoreCase);

        var imported = ConfigHelperPresetService.ImportPresetJson(json, isClassic: false, vi: false);
        Assert.That(imported.IsValid, Is.True, imported.ErrorMessage);
        Assert.That(imported.Document, Is.Not.Null);
        Assert.That(imported.Document!.SchemaVersion, Is.EqualTo(ConfigHelperPresetService.PresetJsonSchemaVersion));
        Assert.That(imported.Document.Season, Is.EqualTo(HnmoSeasonInstance.SeasonNine));
        Assert.That(imported.Document.Skill.ManaMultiplier, Is.EqualTo(doc.Skill.ManaMultiplier));
        Assert.That(imported.Document.Drop.ItemDropDurationSeconds, Is.EqualTo(doc.Drop.ItemDropDurationSeconds));
        Assert.That(imported.Document.ChaosMix.MaxSuccessPercentCap, Is.EqualTo(doc.ChaosMix.MaxSuccessPercentCap));
        Assert.That(imported.Document.SecurityGuard.PreAuthMaxConcurrentPerIp, Is.EqualTo(doc.SecurityGuard.PreAuthMaxConcurrentPerIp));
        Assert.That(imported.Document.SeasonNine!.MasterLevelMaxCap, Is.EqualTo(doc.SeasonNine!.MasterLevelMaxCap));
    }

    /// <summary>UX-RAW-12: JSON payloads containing secret or connection-string keys are rejected with EN/VI errors naming the key.</summary>
    [TestCase("ConnectionString")]
    [TestCase("Password")]
    [TestCase("ApiKey")]
    [TestCase("SecretToken")]
    public void PresetJsonImportRejectsSecretAndConnectionStringKeys(string forbiddenKey)
    {
        var baseJson = ConfigHelperPresetService.ExportPresetJson(CreateSamplePresetDocument());
        var root = JsonNode.Parse(baseJson)!.AsObject();
        root[forbiddenKey] = "sensitive-value-123";
        var poisonedJson = root.ToJsonString();

        var resultEn = ConfigHelperPresetService.ImportPresetJson(poisonedJson, vi: false);
        Assert.That(resultEn.IsValid, Is.False);
        Assert.That(resultEn.ErrorMessage, Does.Contain(forbiddenKey));

        var resultVi = ConfigHelperPresetService.ImportPresetJson(poisonedJson, vi: true);
        Assert.That(resultVi.IsValid, Is.False);
        Assert.That(resultVi.ErrorMessage, Does.Contain(forbiddenKey));

        // Also test nested secret key inside a section
        var nestedRoot = JsonNode.Parse(baseJson)!.AsObject();
        nestedRoot["skill"]!.AsObject()[forbiddenKey] = "nested-secret";
        var nestedResult = ConfigHelperPresetService.ImportPresetJson(nestedRoot.ToJsonString(), vi: false);
        Assert.That(nestedResult.IsValid, Is.False);
        Assert.That(nestedResult.ErrorMessage, Does.Contain(forbiddenKey));
    }

    /// <summary>UX-RAW-12: Out-of-bounds numeric values, invalid seasons, and malformed JSON are rejected without clamping.</summary>
    [Test]
    public void PresetJsonImportRejectsOutOfBoundsValuesAndMalformedJson()
    {
        var baseJson = ConfigHelperPresetService.ExportPresetJson(CreateSamplePresetDocument());

        // Out-of-bounds ManaMultiplier (> 5.00)
        var badManaRoot = JsonNode.Parse(baseJson)!.AsObject();
        badManaRoot["skill"]!.AsObject()["manaMultiplier"] = 99.0;
        var badMana = ConfigHelperPresetService.ImportPresetJson(badManaRoot.ToJsonString(), vi: false);
        Assert.That(badMana.IsValid, Is.False);
        Assert.That(badMana.ErrorMessage, Does.Contain("Mana multiplier"));

        // Out-of-bounds ChaosMaxSuccessCap (> 100)
        var badChaosRoot = JsonNode.Parse(baseJson)!.AsObject();
        badChaosRoot["chaosMix"]!.AsObject()["maxSuccessPercentCap"] = 150;
        var badChaosVi = ConfigHelperPresetService.ImportPresetJson(badChaosRoot.ToJsonString(), vi: true);
        Assert.That(badChaosVi.IsValid, Is.False);
        Assert.That(badChaosVi.ErrorMessage, Does.Contain("Trần tỉ lệ"));

        // Out-of-bounds SeasonNine MasterLevelMaxCap (> 400)
        var badS9Root = JsonNode.Parse(baseJson)!.AsObject();
        badS9Root["seasonNine"]!.AsObject()["masterLevelMaxCap"] = 999;
        var badS9 = ConfigHelperPresetService.ImportPresetJson(badS9Root.ToJsonString(), vi: false);
        Assert.That(badS9.IsValid, Is.False);

        // Invalid season
        var badSeasonRoot = JsonNode.Parse(baseJson)!.AsObject();
        badSeasonRoot["season"] = "s99";
        var badSeason = ConfigHelperPresetService.ImportPresetJson(badSeasonRoot.ToJsonString(), vi: false);
        Assert.That(badSeason.IsValid, Is.False);
        Assert.That(badSeason.ErrorMessage, Does.Contain("season").IgnoreCase);

        // Malformed JSON
        var malformed = ConfigHelperPresetService.ImportPresetJson("{not-valid-json", vi: false);
        Assert.That(malformed.IsValid, Is.False);
        Assert.That(malformed.ErrorMessage, Does.Contain("Malformed JSON"));
    }

    /// <summary>UX-RAW-12: Human-readable EN/VI diff preview lists only changed fields with accurate old/new values and deltas.</summary>
    [Test]
    public void PresetDiffComputesOnlyChangedFieldsWithAccurateEnViLabels()
    {
        var current = CreateSamplePresetDocument();
        var identicalDiff = ConfigHelperPresetService.ComputePresetDiff(current, current);
        Assert.That(identicalDiff, Is.Empty);

        var imported = current with
        {
            Skill = current.Skill with { ManaMultiplier = 0.75 },
            Drop = current.Drop with { ItemDropDurationSeconds = 90 },
            SecurityGuard = current.SecurityGuard with { RequirePinForTrade = false },
        };

        var diff = ConfigHelperPresetService.ComputePresetDiff(current, imported);
        Assert.That(diff, Has.Count.EqualTo(3));

        var manaRow = diff.Single(r => r.Id == "skill-mana");
        Assert.That(manaRow.LocalizedSection(false), Is.EqualTo("1. Skill Mana / AG & Buffs"));
        Assert.That(manaRow.LocalizedSection(true), Is.EqualTo("1. Mana / AG & Buff Kỹ năng"));
        Assert.That(manaRow.LocalizedSetting(false), Is.EqualTo("Mana Multiplier"));
        Assert.That(manaRow.LocalizedSetting(true), Is.EqualTo("Hệ số Mana"));
        Assert.That(manaRow.OldValue, Is.EqualTo("1x"));
        Assert.That(manaRow.NewValue, Is.EqualTo("0.75x"));
        Assert.That(manaRow.LocalizedDelta(false), Is.EqualTo("-0.25x"));

        var dropRow = diff.Single(r => r.Id == "drop-item-sec");
        Assert.That(dropRow.OldValue, Is.EqualTo("60s"));
        Assert.That(dropRow.NewValue, Is.EqualTo("90s"));
        Assert.That(dropRow.LocalizedDelta(false), Is.EqualTo("+30s"));

        var pinRow = diff.Single(r => r.Id == "sec-pin-trade");
        Assert.That(pinRow.OldValue, Is.EqualTo("Enabled"));
        Assert.That(pinRow.NewValue, Is.EqualTo("Disabled"));
        Assert.That(pinRow.LocalizedDelta(true), Is.EqualTo("Đã tắt"));
    }

    /// <summary>UX-RAW-12: bUnit test verifying /config-helper Export/Import &amp; Diff Preview UI flow in EN/VI without GitHub links.</summary>
    [Test]
    public async Task ConfigHelperPresetIoExportImportDiffPreviewAndApplyWorksInUiAsync()
    {
        var originalCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
            var provider = new InMemoryPersistenceContextProvider();
            GameConfiguration config;
            using (var setup = provider.CreateNewContext())
            {
                config = CreateSampleConfiguration(setup);
                config.MaximumInventoryMoney = 2_000_000_000;
                config.MaximumVaultMoney = 2_000_000_000;
                await setup.SaveChangesAsync().ConfigureAwait(false);
            }

            using var ctx = CreateBunitContext(provider, config, out _);
            ctx.Services.AddSingleton(new AdminPanelSeason(HnmoSeasonInstance.SeasonNine));
            var page = ctx.Render<ConfigHelper>();

            page.WaitForElement("#ch-preset-io", TimeSpan.FromSeconds(5));
            Assert.That(page.Markup, Does.Not.Contain(string.Concat("github", ".com")).IgnoreCase);

            // 1. Export current configuration to JSON
            page.Find("#ch-io-export").Click();
            var exportedJson = page.Find("#ch-io-textarea").GetAttribute("value");
            Assert.That(exportedJson, Is.Not.Null.And.Not.Empty);
            Assert.That(page.Find("#ch-io-success").TextContent, Does.Contain("secret-free JSON"));

            // 2. Reject secret key in UI
            var poisoned = JsonNode.Parse(exportedJson!)!.AsObject();
            poisoned["ApiKey"] = "secret-123";
            page.Find("#ch-io-textarea").Change(poisoned.ToJsonString());
            page.Find("#ch-io-preview").Click();
            Assert.That(page.Find("#ch-io-error").TextContent, Does.Contain("ApiKey"));
            Assert.That(page.FindAll("#ch-io-diff-panel"), Is.Empty);

            // 3. Modify non-secret field -> Preview Diff -> Apply
            var modified = JsonNode.Parse(exportedJson!)!.AsObject();
            modified["skill"]!.AsObject()["manaMultiplier"] = 0.75;
            page.Find("#ch-io-textarea").Change(modified.ToJsonString());
            page.Find("#ch-io-preview").Click();

            var errors = page.FindAll("#ch-io-error");
            Assert.That(errors, Is.Empty, errors.FirstOrDefault()?.TextContent);

            var diffTable = page.Find("#ch-io-diff-table");
            Assert.That(diffTable.TextContent, Does.Contain("Mana Multiplier"));
            Assert.That(diffTable.TextContent, Does.Contain("0.75x"));

            page.Find("#ch-io-apply").Click();
            Assert.That(page.Find("#ch-io-success").TextContent, Does.Contain("1 changed settings"));
            Assert.That(page.Find("#ch-mana-mult").GetAttribute("value"), Is.EqualTo("0.75"));

            // 4. Vietnamese UI check
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
            var pageVi = ctx.Render<ConfigHelper>();
            pageVi.WaitForElement("#ch-preset-io", TimeSpan.FromSeconds(5));
            Assert.That(pageVi.Markup, Does.Contain("Xuất / Nhập JSON Gói Cấu Hình An Toàn"));
            Assert.That(pageVi.Markup, Does.Not.Contain(string.Concat("github", ".com")).IgnoreCase);
        }
        finally
        {
            CultureInfo.CurrentUICulture = originalCulture;
        }
    }

    /// <summary>UX-RAW-13: Conflict evaluator returns 0 conflicts when current live values match selected preset.</summary>
    [Test]
    public void ConflictEvaluatorReturnsZeroConflictsWhenCurrentMatchesPreset()
    {
        var doc = CreateSamplePresetDocument();
        var report = ConfigHelperConflictEvaluator.Evaluate(doc, doc);

        Assert.That(report.HasConflicts, Is.False);
        Assert.That(report.Conflicts, Is.Empty);
        Assert.That(report.OutOfRangeCount, Is.EqualTo(0));
        Assert.That(report.HasOutOfRange, Is.False);
        Assert.That(report.RequiresConfirmation, Is.False);
    }

    /// <summary>UX-RAW-13: Conflict evaluator flags diverging manual overrides with side-by-side values and EN/VI impact notes.</summary>
    [Test]
    public void ConflictEvaluatorFlagsDivergingManualOverridesWithEnViImpactNotes()
    {
        var preset = CreateSamplePresetDocument();
        var current = preset with
        {
            Skill = preset.Skill with { ManaMultiplier = 0.60 },
            Drop = preset.Drop with { ItemDropDurationSeconds = 75 },
            Economy = preset.Economy with { MaxInventoryMoney = 500_000_000 },
        };

        var report = ConfigHelperConflictEvaluator.Evaluate(current, preset);

        Assert.That(report.HasConflicts, Is.True);
        Assert.That(report.RequiresConfirmation, Is.True);
        Assert.That(report.HasOutOfRange, Is.False);
        Assert.That(report.Conflicts, Has.Count.EqualTo(3));

        var dropConflict = report.Conflicts.Single(c => c.Id == "drop-item-sec");
        Assert.That(dropConflict.CurrentValue, Is.EqualTo("75s"));
        Assert.That(dropConflict.PresetValue, Is.EqualTo("90s").Or.EqualTo("60s"));
        Assert.That(dropConflict.IsOutOfRange, Is.False);
        Assert.That(dropConflict.LocalizedSection(false), Is.Not.Empty);
        Assert.That(dropConflict.LocalizedSection(true), Is.Not.Empty.And.Not.EqualTo(dropConflict.LocalizedSection(false)));
        Assert.That(dropConflict.LocalizedField(false), Is.EqualTo("Item Drop Duration"));
        Assert.That(dropConflict.LocalizedField(true), Is.EqualTo("Thời gian tồn tại đồ rơi"));
        Assert.That(dropConflict.LocalizedImpactNote(false), Does.Contain("75s"));
        Assert.That(dropConflict.LocalizedImpactNote(true), Does.Contain("75s"));
    }

    /// <summary>UX-RAW-13: Conflict evaluator flags out-of-range manual raw overrides clearly in EN and VI.</summary>
    [Test]
    public void ConflictEvaluatorFlagsOutOfRangeManualOverridesClearlyInEnAndVi()
    {
        var preset = CreateSamplePresetDocument();
        var current = preset with
        {
            Skill = preset.Skill with { ManaMultiplier = 9.50 },
            Drop = preset.Drop with { ItemDropDurationSeconds = 999 },
            PvpSiege = preset.PvpSiege with { PvpDamageReductionPercent = 95 },
            SecurityGuard = preset.SecurityGuard with { ExemptLoopback = false },
        };

        var report = ConfigHelperConflictEvaluator.Evaluate(current, preset);

        Assert.That(report.HasConflicts, Is.True);
        Assert.That(report.HasOutOfRange, Is.True);
        Assert.That(report.OutOfRangeCount, Is.EqualTo(4));
        Assert.That(report.Conflicts.All(c => c.IsOutOfRange), Is.True);

        var dropOor = report.Conflicts.Single(c => c.Id == "drop-item-sec");
        Assert.That(dropOor.CurrentValue, Is.EqualTo("999s"));
        Assert.That(dropOor.LocalizedImpactNote(false), Does.Contain("Out-of-range"));
        Assert.That(dropOor.LocalizedImpactNote(true), Does.Contain("ngoài giới hạn"));

        var loopbackOor = report.Conflicts.Single(c => c.Id == "sec-loopback");
        Assert.That(loopbackOor.IsOutOfRange, Is.True);
        Assert.That(loopbackOor.LocalizedImpactNote(false), Does.Contain("Loopback"));
        Assert.That(loopbackOor.LocalizedImpactNote(true), Does.Contain("Loopback"));
    }

    /// <summary>UX-RAW-13: bUnit test verifies conflict banner renders in EN/VI and blocks silent overwrite without explicit confirmation.</summary>
    [Test]
    public async Task ConfigHelperConflictBannerRendersEnViAndRequiresExplicitConfirmationAsync()
    {
        var originalCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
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
            Assert.That(page.Markup, Does.Not.Contain(string.Concat("github", ".com")).IgnoreCase);

            var conflictTable = page.Find("#ch-conflict-table");
            Assert.That(conflictTable.TextContent, Does.Contain("999s"));
            Assert.That(conflictTable.TextContent, Does.Contain("60s"));
            Assert.That(conflictTable.TextContent, Does.Contain("120s"));
            Assert.That(conflictTable.TextContent, Does.Contain("45s"));
            Assert.That(conflictTable.TextContent, Does.Contain("Out of Range"));
            Assert.That(page.Find("#ch-conflict-oor-count").TextContent, Does.Contain("1 out-of-range"));

            // Confirm Apply button must remain disabled until confirmation checkbox is checked
            Assert.That(page.Find("#ch-conflict-confirm-apply").HasAttribute("disabled"), Is.True);

            // Attempting to apply Drop preset without confirmation must be blocked
            page.Find("#ch-apply-drop-preset").Click();
            Assert.That(page.Find("#ch-status-banner").TextContent, Does.Contain("Confirm Overwrite"));
            Assert.That(config.ItemDropDuration, Is.EqualTo(TimeSpan.FromSeconds(999)));

            // Keep Manual Values preserves manual overrides
            page.Find("#ch-conflict-keep-manual").Click();
            Assert.That(page.Find("#ch-status-banner").TextContent, Does.Contain("Kept current manual values"));
            Assert.That(config.ItemDropDuration, Is.EqualTo(TimeSpan.FromSeconds(999)));

            // Vietnamese UI check while conflicts exist
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
            var pageVi = ctx.Render<ConfigHelper>();
            pageVi.WaitForElement("#ch-conflict-banner", TimeSpan.FromSeconds(5));
            Assert.That(pageVi.Find("#ch-conflict-banner").TextContent, Does.Contain("Ngoài giới hạn"));
            Assert.That(pageVi.Find("#ch-conflict-keep-manual").TextContent, Does.Contain("Giữ giá trị thủ công"));
            Assert.That(pageVi.Find("#ch-conflict-confirm-apply").TextContent, Does.Contain("Xác nhận ghi đè"));
            Assert.That(pageVi.Markup, Does.Not.Contain(string.Concat("github", ".com")).IgnoreCase);

            // Explicit confirmation allows overwrite on EN page
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
            page.Find("#ch-conflict-confirm-overwrite").Change(true);
            Assert.That(page.Find("#ch-conflict-confirm-apply").HasAttribute("disabled"), Is.False);
            page.Find("#ch-conflict-confirm-apply").Click();

            Assert.That(config.ItemDropDuration, Is.EqualTo(TimeSpan.FromSeconds(60)));
            Assert.That(config.MoneyDropDuration, Is.EqualTo(TimeSpan.FromSeconds(45)));
            Assert.That(page.FindAll("#ch-conflict-banner"), Is.Empty);
            Assert.That(page.FindAll("#ch-conflict-none"), Has.Count.EqualTo(1));
        }
        finally
        {
            CultureInfo.CurrentUICulture = originalCulture;
        }
    }

    private static ConfigHelperPresetService.ConfigHelperPresetDocument CreateSamplePresetDocument() =>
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

    private static ConfigHelperPresetService.SeasonNineState CreateSampleSeasonNineState() =>
        new()
        {
            SeasonNineSystems = new SeasonNineSystemsConfiguration(),
        };

    private static ConfigHelperPresetService.SecurityGuardState CreateSampleSecurityGuardState() =>
        new()
        {
            HostSettings = new HostSettings(),
            AntiCheat = new AntiCheatConfiguration(),
            LoginLimits = new LoginLimitsSettings(),
            AccountSafety = new AccountSafetyConfiguration(),
            ChatSpamGuard = new ChatSpamGuardConfiguration(),
            Escrow = new EscrowConfiguration(),
        };

    private static ConfigHelperPresetService.GuildPartySocialState CreateSampleGuildPartySocialState(IContext context, GameConfiguration config)
    {
        var maxAllianceDef = config.Attributes.FirstOrDefault(a => a.Id == Stats.MaximumAllianceSize.Id)
                             ?? Stats.MaximumAllianceSize;
        var maxAllianceAttr = context.CreateNew<ConstValueAttribute>(5f, maxAllianceDef, AggregateType.AddRaw);
        config.GlobalBaseAttributeValues.Add(maxAllianceAttr);

        return new ConfigHelperPresetService.GuildPartySocialState
        {
            GameConfiguration = config,
            GuildLimits = new GuildLimitsConfiguration(),
            RateTuning = new RateTuningConfiguration(),
            PostCommand = new PostChatCommandConfiguration(),
            ChatSpamGuard = new ChatSpamGuardConfiguration(),
        };
    }

    private static ConfigHelperPresetService.ShopVipState CreateSampleShopVipState(IContext context, GameConfiguration config)
    {
        var cashShop = context.CreateNew<CashShopConfiguration>();
        var bundle = context.CreateNew<CashShopPackage>();
        bundle.PackageSequence = 1;
        bundle.Name = new LocalizedString("Starter Bundle");
        bundle.IsBundle = true;
        bundle.IsForSale = true;
        bundle.Price = 400;
        bundle.CoinType = CashShopCoinType.WCoinC;
        cashShop.Packages.Add(bundle);
        config.CashShopConfiguration = cashShop;

        return new ConfigHelperPresetService.ShopVipState
        {
            CashShopConfiguration = cashShop,
            VipConfiguration = new VipConfiguration(),
        };
    }

    private static ConfigHelperPresetService.ProgressionState CreateSampleProgressionState(IContext context, GameConfiguration config)
    {
        config.ExperienceRate = 1.0f;
        config.MasterExperienceRate = 1.0f;
        config.MaximumLevel = 400;
        config.MaximumMasterLevel = 200;
        config.MinimumMonsterLevelForMasterExperience = 95;

        var classes = new (byte Number, string Name, bool IsMaster, float PtsPerLevel)[]
        {
            (0, "Dark Wizard", false, 5f),
            (2, "Grand Master", true, 5f),
            (4, "Dark Knight", false, 5f),
            (8, "Fairy Elf", false, 5f),
            (12, "Magic Gladiator", false, 7f),
            (16, "Dark Lord", false, 7f),
            (20, "Summoner", false, 5f),
            (24, "Rage Fighter", false, 5f),
        };

        foreach (var (num, name, isMaster, pts) in classes)
        {
            var cls = context.CreateNew<CharacterClass>();
            cls.Number = num;
            cls.Name = name;
            cls.IsMasterClass = isMaster;

            var ptsAttr = context.CreateNew<StatAttributeDefinition>();
            ptsAttr.Attribute = Stats.PointsPerLevelUp;
            ptsAttr.BaseValue = pts;
            cls.StatAttributes.Add(ptsAttr);

            var defRel = context.CreateNew<AttributeRelationship>();
            defRel.TargetAttribute = Stats.DefenseFinal;
            defRel.InputAttribute = Stats.DefenseBase;
            defRel.InputOperand = ConfigHelperPresetService.DefaultDefenseFinalOperand;
            cls.AttributeCombinations.Add(defRel);

            config.CharacterClasses.Add(cls);
        }

        return new ConfigHelperPresetService.ProgressionState
        {
            GameConfiguration = config,
            ResetOptions = new ResetOptionsConfiguration(),
            RateTuning = new RateTuningConfiguration(),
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

    /// <summary>Unit tests verifying UX-RAW-14 Season Applicability Matrix across Classic, S2, S6.3, S9, and Arena.</summary>
    [Test]
    public void SeasonApplicabilityMatrixCoversAllFiveSeasonsSectionsAndEnViExplanations()
    {
        var expectedSeasons = new[]
        {
            ConfigHelperSeasonApplicabilityMatrix.SeasonClassic,
            ConfigHelperSeasonApplicabilityMatrix.SeasonTwo,
            ConfigHelperSeasonApplicabilityMatrix.SeasonSix,
            ConfigHelperSeasonApplicabilityMatrix.SeasonNine,
            ConfigHelperSeasonApplicabilityMatrix.SeasonArena,
        };
        Assert.That(ConfigHelperSeasonApplicabilityMatrix.AllSeasons.Select(s => s.Key), Is.EqualTo(expectedSeasons));
        Assert.That(ConfigHelperSeasonApplicabilityMatrix.NormalizeSeason("0.97d"), Is.EqualTo(ConfigHelperSeasonApplicabilityMatrix.SeasonClassic));
        Assert.That(ConfigHelperSeasonApplicabilityMatrix.NormalizeSeason("S2"), Is.EqualTo(ConfigHelperSeasonApplicabilityMatrix.SeasonTwo));
        Assert.That(ConfigHelperSeasonApplicabilityMatrix.NormalizeSeason("S6.3"), Is.EqualTo(ConfigHelperSeasonApplicabilityMatrix.SeasonSix));
        Assert.That(ConfigHelperSeasonApplicabilityMatrix.NormalizeSeason("S9"), Is.EqualTo(ConfigHelperSeasonApplicabilityMatrix.SeasonNine));
        Assert.That(ConfigHelperSeasonApplicabilityMatrix.NormalizeSeason("Arena"), Is.EqualTo(ConfigHelperSeasonApplicabilityMatrix.SeasonArena));

        // Sections 1..11 apply to all 5 seasons; Section 12 applies only to S9.
        foreach (var season in expectedSeasons)
        {
            for (var section = 1; section <= 11; section++)
            {
                Assert.That(
                    ConfigHelperSeasonApplicabilityMatrix.IsSectionApplicable(section, season),
                    Is.True,
                    $"Section {section} should apply to {season}.");
            }

            Assert.That(
                ConfigHelperSeasonApplicabilityMatrix.IsSectionApplicable(12, season),
                Is.EqualTo(season == ConfigHelperSeasonApplicabilityMatrix.SeasonNine),
                $"Section 12 applicability mismatch for {season}.");
        }

        // Sub-controls: Pentagram & Muun -> S9 only; Master Skill -> S6.3/S9; Gens -> S6.3/S9/Arena.
        Assert.That(ConfigHelperSeasonApplicabilityMatrix.IsApplicable(ConfigHelperSeasonApplicabilityMatrix.ControlPentagramMuun, ConfigHelperSeasonApplicabilityMatrix.SeasonNine), Is.True);
        Assert.That(ConfigHelperSeasonApplicabilityMatrix.IsApplicable(ConfigHelperSeasonApplicabilityMatrix.ControlPentagramMuun, ConfigHelperSeasonApplicabilityMatrix.SeasonSix), Is.False);
        Assert.That(ConfigHelperSeasonApplicabilityMatrix.IsApplicable(ConfigHelperSeasonApplicabilityMatrix.ControlPentagramMuun, ConfigHelperSeasonApplicabilityMatrix.SeasonTwo), Is.False);
        Assert.That(ConfigHelperSeasonApplicabilityMatrix.IsApplicable(ConfigHelperSeasonApplicabilityMatrix.ControlPentagramMuun, ConfigHelperSeasonApplicabilityMatrix.SeasonClassic), Is.False);
        Assert.That(ConfigHelperSeasonApplicabilityMatrix.IsApplicable(ConfigHelperSeasonApplicabilityMatrix.ControlPentagramMuun, ConfigHelperSeasonApplicabilityMatrix.SeasonArena), Is.False);

        Assert.That(ConfigHelperSeasonApplicabilityMatrix.IsApplicable(ConfigHelperSeasonApplicabilityMatrix.ControlMasterSkill, ConfigHelperSeasonApplicabilityMatrix.SeasonSix), Is.True);
        Assert.That(ConfigHelperSeasonApplicabilityMatrix.IsApplicable(ConfigHelperSeasonApplicabilityMatrix.ControlMasterSkill, ConfigHelperSeasonApplicabilityMatrix.SeasonNine), Is.True);
        Assert.That(ConfigHelperSeasonApplicabilityMatrix.IsApplicable(ConfigHelperSeasonApplicabilityMatrix.ControlMasterSkill, ConfigHelperSeasonApplicabilityMatrix.SeasonClassic), Is.False);
        Assert.That(ConfigHelperSeasonApplicabilityMatrix.IsApplicable(ConfigHelperSeasonApplicabilityMatrix.ControlMasterSkill, ConfigHelperSeasonApplicabilityMatrix.SeasonTwo), Is.False);
        Assert.That(ConfigHelperSeasonApplicabilityMatrix.IsApplicable(ConfigHelperSeasonApplicabilityMatrix.ControlMasterSkill, ConfigHelperSeasonApplicabilityMatrix.SeasonArena), Is.False);

        Assert.That(ConfigHelperSeasonApplicabilityMatrix.IsApplicable(ConfigHelperSeasonApplicabilityMatrix.ControlGens, ConfigHelperSeasonApplicabilityMatrix.SeasonSix), Is.True);
        Assert.That(ConfigHelperSeasonApplicabilityMatrix.IsApplicable(ConfigHelperSeasonApplicabilityMatrix.ControlGens, ConfigHelperSeasonApplicabilityMatrix.SeasonNine), Is.True);
        Assert.That(ConfigHelperSeasonApplicabilityMatrix.IsApplicable(ConfigHelperSeasonApplicabilityMatrix.ControlGens, ConfigHelperSeasonApplicabilityMatrix.SeasonArena), Is.True);
        Assert.That(ConfigHelperSeasonApplicabilityMatrix.IsApplicable(ConfigHelperSeasonApplicabilityMatrix.ControlGens, ConfigHelperSeasonApplicabilityMatrix.SeasonClassic), Is.False);
        Assert.That(ConfigHelperSeasonApplicabilityMatrix.IsApplicable(ConfigHelperSeasonApplicabilityMatrix.ControlGens, ConfigHelperSeasonApplicabilityMatrix.SeasonTwo), Is.False);

        // Verify EN/VI badges, guidance notes, and non-applicable explanations for every rule & season.
        foreach (var rule in ConfigHelperSeasonApplicabilityMatrix.AllRules)
        {
            var badgeEn = ConfigHelperSeasonApplicabilityMatrix.GetBadgeText(rule.RuleId, vi: false);
            var badgeVi = ConfigHelperSeasonApplicabilityMatrix.GetBadgeText(rule.RuleId, vi: true);
            Assert.That(badgeEn, Is.Not.Empty);
            Assert.That(badgeVi, Is.Not.Empty);
            Assert.That(badgeEn, Does.Not.Contain("github").IgnoreCase);
            Assert.That(badgeVi, Does.Not.Contain("github").IgnoreCase);

            foreach (var season in expectedSeasons)
            {
                var tipEn = ConfigHelperSeasonApplicabilityMatrix.GetTooltipOrExplanation(rule.RuleId, season, vi: false);
                var tipVi = ConfigHelperSeasonApplicabilityMatrix.GetTooltipOrExplanation(rule.RuleId, season, vi: true);
                Assert.That(tipEn, Is.Not.Empty);
                Assert.That(tipVi, Is.Not.Empty.And.Not.EqualTo(tipEn));
            }
        }

        // Master Hub catalog also supports S2 filtering cleanly (hides S9-only & Gens-only).
        var s2Entries = ConfigHelperPresetService.SearchPresetCatalog(null, ConfigHelperSeasonApplicabilityMatrix.SeasonTwo);
        Assert.That(s2Entries.Any(e => e.IsSeasonNineOnly), Is.False);
        Assert.That(s2Entries.Any(e => e.IsGensOnly), Is.False);
    }

    /// <summary>bUnit test verifying UX-RAW-14 season badges, filter, and grayed-out/disabled non-applicable controls across all 5 seasons in EN and VI.</summary>
    [Test]
    public async Task ConfigHelperSeasonApplicabilityGuardRendersBadgesAndDisablesNonApplicableControlsAcrossFiveSeasonsAsync()
    {
        var originalCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
            var provider = new InMemoryPersistenceContextProvider();
            GameConfiguration config;
            using (var setup = provider.CreateNewContext())
            {
                config = CreateSampleConfiguration(setup);
                config.MaximumInventoryMoney = 2_000_000_000;
                config.MaximumVaultMoney = 2_000_000_000;
                await setup.SaveChangesAsync().ConfigureAwait(false);
            }

            using var ctx = CreateBunitContext(provider, config, out _);
            ctx.Services.AddSingleton(new AdminPanelSeason(HnmoSeasonInstance.SeasonSix));
            var page = ctx.Render<ConfigHelper>();

            page.WaitForElement("#ch-season-applicability-bar", TimeSpan.FromSeconds(5));
            Assert.That(page.Markup, Does.Not.Contain(string.Concat("github", ".com")).IgnoreCase);

            // All 5 season pills and all 12 section badges are rendered.
            foreach (var season in ConfigHelperSeasonApplicabilityMatrix.AllSeasons)
            {
                Assert.That(page.Find($"#ch-season-pill-{season.Key}"), Is.Not.Null);
            }

            for (var i = 1; i <= 12; i++)
            {
                Assert.That(page.Find($"#ch-section-{i}-season-badge"), Is.Not.Null);
            }

            // Default S6.3: Gens & Master EXP enabled; Section 12 Pentagram/Muun grayed out & disabled with EN explanation.
            Assert.That(page.FindAll("#ch-gens-section"), Has.Count.EqualTo(1));
            Assert.That(page.FindAll("#ch-prog-master-exp-wrap"), Has.Count.EqualTo(1));
            Assert.That(page.FindAll("#ch-s9-disabled-guard"), Has.Count.EqualTo(1));
            Assert.That(page.Find("#ch-s9-disabled-guard").GetAttribute("aria-disabled"), Is.EqualTo("true"));
            Assert.That(page.Find("#ch-s9-disabled-master-cap").HasAttribute("disabled"), Is.True);
            Assert.That(page.Find("#ch-s9-disabled-apply").HasAttribute("disabled"), Is.True);
            Assert.That(page.Find("#ch-s9-disabled-reason").TextContent, Does.Contain("Season 9"));

            // Switch guard to S2: Gens, Master Skill, and S9 Pentagram/Muun are all grayed out & disabled.
            page.Find("#ch-season-guard-select").Change(ConfigHelperSeasonApplicabilityMatrix.SeasonTwo);
            Assert.That(page.Find("#ch-season-active-badge").TextContent, Does.Contain("Season 2"));
            Assert.That(page.FindAll("#ch-gens-disabled-guard"), Has.Count.EqualTo(1));
            Assert.That(page.Find("#ch-gens-disabled-min-lvl").HasAttribute("disabled"), Is.True);
            Assert.That(page.FindAll("#ch-prog-master-disabled-guard"), Has.Count.EqualTo(1));
            Assert.That(page.Find("#ch-prog-master-exp-disabled").HasAttribute("disabled"), Is.True);
            Assert.That(page.FindAll("#ch-s9-disabled-guard"), Has.Count.EqualTo(1));

            // Switch guard to Arena: Gens enabled, Master Skill & S9 Pentagram/Muun disabled.
            page.Find("#ch-season-guard-select").Change(ConfigHelperSeasonApplicabilityMatrix.SeasonArena);
            Assert.That(page.FindAll("#ch-gens-section"), Has.Count.EqualTo(1));
            Assert.That(page.FindAll("#ch-prog-master-disabled-guard"), Has.Count.EqualTo(1));
            Assert.That(page.FindAll("#ch-s9-disabled-guard"), Has.Count.EqualTo(1));

            // Switch guard to Classic: Gens, Master Skill & S9 Pentagram/Muun disabled.
            page.Find("#ch-season-guard-select").Change(ConfigHelperSeasonApplicabilityMatrix.SeasonClassic);
            Assert.That(page.FindAll("#ch-gens-disabled-guard"), Has.Count.EqualTo(1));
            Assert.That(page.FindAll("#ch-prog-master-disabled-guard"), Has.Count.EqualTo(1));
            Assert.That(page.FindAll("#ch-s9-disabled-guard"), Has.Count.EqualTo(1));

            // Hide non-applicable sections hides #section-12 on Classic.
            page.Find("#ch-season-hide-non-applicable").Change(true);
            Assert.That(page.FindAll("#section-12"), Is.Empty);
            page.Find("#ch-season-hide-non-applicable").Change(false);
            Assert.That(page.FindAll("#section-12"), Has.Count.EqualTo(1));

            // Switch guard to S9: all 12 sections enabled.
            page.Find("#ch-season-guard-select").Change(ConfigHelperSeasonApplicabilityMatrix.SeasonNine);
            Assert.That(page.FindAll("#ch-gens-section"), Has.Count.EqualTo(1));
            Assert.That(page.FindAll("#ch-prog-master-exp-wrap"), Has.Count.EqualTo(1));
            Assert.That(page.FindAll("#ch-s9-tuning-section"), Has.Count.EqualTo(1));
            Assert.That(page.FindAll("#ch-s9-disabled-guard"), Is.Empty);

            // Reset guard returns to S6.3.
            page.Find("#ch-season-guard-reset").Click();
            Assert.That(page.Find("#ch-season-active-badge").TextContent, Does.Contain("Season 6.3"));

            // Vietnamese localization check on non-applicable guard.
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
            var pageVi = ctx.Render<ConfigHelper>();
            pageVi.WaitForElement("#ch-season-applicability-bar", TimeSpan.FromSeconds(5));
            Assert.That(pageVi.Find("#ch-s9-disabled-reason").TextContent, Does.Contain("Season 9"));
            Assert.That(pageVi.Find("#ch-section-12-season-badge").TextContent, Does.Contain("Chỉ S9"));
            Assert.That(pageVi.Markup, Does.Not.Contain(string.Concat("github", ".com")).IgnoreCase);
        }
        finally
        {
            CultureInfo.CurrentUICulture = originalCulture;
        }
    }

    /// <summary>UX-RAW-15: Rollback journal captures atomic snapshots with UTC timestamp + EN/VI summary and restores exact pre-apply values.</summary>
    [Test]
    public void RollbackJournalCapturesAtomicSnapshotAndRestoresExactParity()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "hnmo-ux-raw-15-" + Guid.NewGuid().ToString("N")[..8]);
        var journalPath = Path.Combine(tempDir, "rollback-journal.json");
        try
        {
            var fixedNow = new DateTimeOffset(2026, 12, 29, 19, 30, 0, TimeSpan.Zero);
            var journal = new ConfigHelperRollbackJournal(journalPath, () => fixedNow);
            Assert.That(journal.CanRestore, Is.False);
            Assert.That(journal.Count, Is.EqualTo(0));

            var baseline = CreateSamplePresetDocument(manaMultiplier: 1.00, dropMultiplier: 1.00, expRate: 1.0f);
            var entry = journal.RecordApply(
                baseline,
                "Skill Mana / AG & Buffs",
                "Mana / AG & Buff Kỹ năng",
                "Applied skill preset (0.50x Mana).",
                "Đã áp dụng gói kỹ năng (0.50x Mana).",
                changedFieldCount: 3);

            Assert.That(journal.CanRestore, Is.True);
            Assert.That(journal.Count, Is.EqualTo(1));
            Assert.That(entry.TimestampUtc, Is.EqualTo(fixedNow));
            Assert.That(entry.ChangedFieldCount, Is.EqualTo(3));
            Assert.That(entry.LocalizedPresetLabel(false), Is.EqualTo("Skill Mana / AG & Buffs"));
            Assert.That(entry.LocalizedPresetLabel(true), Is.EqualTo("Mana / AG & Buff Kỹ năng"));
            Assert.That(entry.LocalizedSummary(false), Does.Contain("0.50x Mana"));
            Assert.That(entry.LocalizedSummary(true), Does.Contain("0.50x Mana"));
            Assert.That(File.Exists(journalPath), Is.True);
            Assert.That(Directory.GetFiles(tempDir, "*.tmp"), Is.Empty);

            // Reload from disk into a fresh journal instance and verify exact parity.
            var reloaded = new ConfigHelperRollbackJournal(journalPath);
            Assert.That(reloaded.LastLoadWasCorrupt, Is.False);
            Assert.That(reloaded.Count, Is.EqualTo(1));
            var popped = reloaded.RestoreLatest();
            Assert.That(popped, Is.Not.Null);
            Assert.That(popped!.Id, Is.EqualTo(entry.Id));
            Assert.That(ConfigHelperPresetService.ExportPresetJson(popped.PreviousDocument), Is.EqualTo(ConfigHelperPresetService.ExportPresetJson(baseline)));
            Assert.That(reloaded.Count, Is.EqualTo(0));
            Assert.That(reloaded.CanRestore, Is.False);

            // RestoreEntry by ID also works when multiple entries exist.
            var doc2 = CreateSamplePresetDocument(manaMultiplier: 0.75, dropMultiplier: 1.50, expRate: 2.0f);
            var e1 = reloaded.RecordApply(baseline, "Step 1", "Bước 1", "S1", "B1", 1);
            var e2 = reloaded.RecordApply(doc2, "Step 2", "Bước 2", "S2", "B2", 2);
            Assert.That(reloaded.Count, Is.EqualTo(2));
            var restoredE1 = reloaded.RestoreEntry(e1.Id);
            Assert.That(restoredE1, Is.Not.Null);
            Assert.That(ConfigHelperPresetService.ExportPresetJson(restoredE1!.PreviousDocument), Is.EqualTo(ConfigHelperPresetService.ExportPresetJson(baseline)));
            Assert.That(reloaded.Count, Is.EqualTo(1));
            Assert.That(reloaded.Latest?.Id, Is.EqualTo(e2.Id));
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    /// <summary>UX-RAW-15: Rollback journal enforces strict max 20 history cap, evicting oldest entries.</summary>
    [Test]
    public void RollbackJournalEnforcesMax20HistoryCapEvictingOldest()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "hnmo-ux-raw-15-cap-" + Guid.NewGuid().ToString("N")[..8]);
        var journalPath = Path.Combine(tempDir, "journal.json");
        try
        {
            var tick = 0;
            var baseTime = new DateTimeOffset(2026, 12, 29, 10, 0, 0, TimeSpan.Zero);
            var journal = new ConfigHelperRollbackJournal(journalPath, () => baseTime.AddMinutes(tick++));

            for (var i = 1; i <= 25; i++)
            {
                var doc = CreateSamplePresetDocument(manaMultiplier: 1.00 + (i * 0.01), dropMultiplier: 1.00, expRate: i);
                journal.RecordApply(doc, $"Preset #{i}", $"Gói #{i}", $"Summary #{i}", $"Tóm tắt #{i}", i);
            }

            Assert.That(journal.Count, Is.EqualTo(ConfigHelperRollbackJournal.DefaultMaxEntries));
            Assert.That(journal.Entries[0].PresetLabelEn, Is.EqualTo("Preset #25"));
            Assert.That(journal.Entries[^1].PresetLabelEn, Is.EqualTo("Preset #6"));
            Assert.That(journal.Entries.Any(e => e.PresetLabelEn == "Preset #5"), Is.False);

            var reloaded = new ConfigHelperRollbackJournal(journalPath);
            Assert.That(reloaded.Count, Is.EqualTo(20));
            Assert.That(reloaded.Entries[0].PresetLabelEn, Is.EqualTo("Preset #25"));
            Assert.That(reloaded.Entries[^1].PresetLabelEn, Is.EqualTo("Preset #6"));
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    /// <summary>UX-RAW-15: Corrupt, truncated, or partially invalid journal JSON recovers gracefully without crashing.</summary>
    [Test]
    public void RollbackJournalRecoversGracefullyFromCorruptAndTruncatedJson()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "hnmo-ux-raw-15-corrupt-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tempDir);
        try
        {
            // 1. Truncated / malformed JSON
            var truncatedPath = Path.Combine(tempDir, "truncated.json");
            File.WriteAllText(truncatedPath, "{ \"schemaVersion\": 1, \"entries\": [ { \"id\": \"abc\", ");
            var j1 = new ConfigHelperRollbackJournal(truncatedPath);
            Assert.That(j1.LastLoadWasCorrupt, Is.True);
            Assert.That(j1.Count, Is.EqualTo(0));
            Assert.That(j1.CanRestore, Is.False);

            // 2. Wrong root JSON type
            var wrongRootPath = Path.Combine(tempDir, "wrong-root.json");
            File.WriteAllText(wrongRootPath, "\"not-an-object\"");
            var j2 = new ConfigHelperRollbackJournal(wrongRootPath);
            Assert.That(j2.LastLoadWasCorrupt, Is.True);
            Assert.That(j2.Count, Is.EqualTo(0));

            // 3. Partially corrupt array (1 valid entry + 1 invalid/null-document entry)
            var validPath = Path.Combine(tempDir, "valid-seed.json");
            var seedJournal = new ConfigHelperRollbackJournal(validPath);
            var baseline = CreateSamplePresetDocument(manaMultiplier: 1.25, dropMultiplier: 1.50, expRate: 3.0f);
            seedJournal.RecordApply(baseline, "Valid Entry", "Mục Hợp Lệ", "Valid summary", "Tóm tắt hợp lệ", 2);
            var validJson = File.ReadAllText(validPath);
            var partialPath = Path.Combine(tempDir, "partial.json");
            var node = JsonNode.Parse(validJson)!.AsObject();
            node["entries"]!.AsArray().Add(JsonNode.Parse("{\"id\":\"bad\",\"previousDocument\":null}"));
            File.WriteAllText(partialPath, node.ToJsonString());

            var j3 = new ConfigHelperRollbackJournal(partialPath);
            Assert.That(j3.LastLoadWasCorrupt, Is.True);
            Assert.That(j3.Count, Is.EqualTo(1));
            Assert.That(j3.Latest?.PresetLabelEn, Is.EqualTo("Valid Entry"));
            Assert.That(ConfigHelperPresetService.ExportPresetJson(j3.Latest!.PreviousDocument), Is.EqualTo(ConfigHelperPresetService.ExportPresetJson(baseline)));
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    /// <summary>UX-RAW-15: bUnit test verifying 'Restore Previous Helper Apply' on /config-helper restores pre-apply values and updates EN/VI UI.</summary>
    [Test]
    public async Task ConfigHelperRollbackJournalRestoresPreviousHelperApplyInEnAndViAsync()
    {
        var originalCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
            var provider = new InMemoryPersistenceContextProvider();
            GameConfiguration config;
            using (var setup = provider.CreateNewContext())
            {
                config = CreateSampleConfiguration(setup);
                await setup.SaveChangesAsync().ConfigureAwait(false);
            }

            var initialMana = ConfigHelperPresetService.FindConsumeRequirement(config.Skills.First(), Stats.CurrentMana)!.MinimumValue;
            var initialDropChance = config.DropItemGroups.First().Chance;

            using var ctx = CreateBunitContext(provider, config, out _);
            var journal = new ConfigHelperRollbackJournal(clock: () => new DateTimeOffset(2026, 12, 29, 19, 45, 0, TimeSpan.Zero));
            ctx.Services.AddSingleton(journal);

            var page = ctx.Render<ConfigHelper>();
            page.WaitForElement("#ch-rollback-journal", TimeSpan.FromSeconds(5));
            Assert.That(page.Find("#ch-rollback-count").TextContent.Trim(), Is.EqualTo("0 / 20"));
            Assert.That(page.Find("#ch-rollback-latest").HasAttribute("disabled"), Is.True);
            Assert.That(page.FindAll("#ch-rollback-empty"), Has.Count.EqualTo(1));

            // Step 1: Select and apply Fast-Paced skill preset (0.50x Mana).
            page.Find("#ch-skill-preset-fast-paced").Click();
            page.Find("#ch-apply-skill-preset").Click();

            var manaAfterSkillApply = ConfigHelperPresetService.FindConsumeRequirement(config.Skills.First(), Stats.CurrentMana)!.MinimumValue;
            Assert.That(manaAfterSkillApply, Is.LessThan(initialMana));
            Assert.That(page.Find("#ch-rollback-count").TextContent.Trim(), Is.EqualTo("1 / 20"));
            Assert.That(page.Find("#ch-rollback-latest").HasAttribute("disabled"), Is.False);
            Assert.That(page.Find("#ch-rollback-latest-time").TextContent, Does.Contain("2026-12-29 19:45:00 UTC"));
            Assert.That(page.Find("#ch-rollback-latest-summary").TextContent, Does.Contain("Applied skill preset"));

            // Step 2: Select and apply Drop preset (classic-low: 0.75x).
            page.Find("#ch-drop-preset-classic-low").Click();
            page.Find("#ch-apply-drop-preset").Click();

            Assert.That(config.DropItemGroups.First().Chance, Is.LessThan(initialDropChance));
            Assert.That(page.Find("#ch-rollback-count").TextContent.Trim(), Is.EqualTo("2 / 20"));

            // Toggle history list and verify 2 rows.
            page.Find("#ch-rollback-history-toggle").Click();
            Assert.That(page.FindAll("#ch-rollback-history tbody tr"), Has.Count.EqualTo(2));

            // 1-click undo #1: Restores Drop values back to pre-Drop state.
            page.Find("#ch-rollback-latest").Click();
            Assert.That(config.DropItemGroups.First().Chance, Is.EqualTo(initialDropChance).Within(0.0001));
            Assert.That(page.Find("#ch-rollback-count").TextContent.Trim(), Is.EqualTo("1 / 20"));
            Assert.That(page.Find("#ch-status-banner").TextContent, Does.Contain("Restored previous helper apply"));

            // 1-click undo #2: Restores Skill values back to exact initial Mana.
            page.Find("#ch-rollback-latest").Click();
            var restoredMana = ConfigHelperPresetService.FindConsumeRequirement(config.Skills.First(), Stats.CurrentMana)!.MinimumValue;
            Assert.That(restoredMana, Is.EqualTo(initialMana));
            Assert.That(page.Find("#ch-rollback-count").TextContent.Trim(), Is.EqualTo("0 / 20"));
            Assert.That(page.Find("#ch-rollback-latest").HasAttribute("disabled"), Is.True);

            // Vietnamese localization verification.
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
            var pageVi = ctx.Render<ConfigHelper>();
            pageVi.WaitForElement("#ch-rollback-journal", TimeSpan.FromSeconds(5));
            Assert.That(pageVi.Find("#ch-rollback-latest").TextContent, Does.Contain("Khôi phục Lần Áp dụng Trước"));

            pageVi.Find("#ch-skill-preset-fast-paced").Click();
            pageVi.Find("#ch-apply-skill-preset").Click();
            Assert.That(pageVi.Find("#ch-rollback-latest-summary").TextContent, Does.Contain("Đã áp dụng gói kỹ năng"));

            pageVi.Find("#ch-rollback-latest").Click();
            Assert.That(pageVi.Find("#ch-status-banner").TextContent, Does.Contain("Đã khôi phục trạng thái trước khi áp dụng"));
            Assert.That(pageVi.Markup, Does.Not.Contain(string.Concat("github", ".com")).IgnoreCase);
        }
        finally
        {
            CultureInfo.CurrentUICulture = originalCulture;
        }
    }

    private static ConfigHelperPresetService.ConfigHelperPresetDocument CreateSamplePresetDocument(
        double manaMultiplier,
        double dropMultiplier,
        float expRate)
    {
        return new ConfigHelperPresetService.ConfigHelperPresetDocument(
            SchemaVersion: ConfigHelperPresetService.PresetJsonSchemaVersion,
            Season: HnmoSeasonInstance.SeasonSix,
            Skill: new ConfigHelperPresetService.SkillTuningOptions(manaMultiplier, 1.00, 1.00),
            Drop: new ConfigHelperPresetService.DropTuningOptions(
                dropMultiplier,
                ConfigHelperPresetService.DropPresetScope.All,
                true,
                60,
                45,
                4,
                25),
            ChaosMix: ConfigHelperPresetService.ChaosMixPresets[1].Options,
            Monster: new ConfigHelperPresetService.MonsterTuningOptions(
                ConfigHelperPresetService.MonsterMapScope.StarterMaps,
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
            Progression: ConfigHelperPresetService.ProgressionPresets[0].Options with { ExperienceRate = expRate },
            ShopVip: ConfigHelperPresetService.ShopVipPresets[0].Options,
            GuildPartySocial: ConfigHelperPresetService.GuildPartySocialPresets[0].Options,
            SecurityGuard: ConfigHelperPresetService.SecurityGuardPresets[1].Options,
            SeasonNine: null);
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
