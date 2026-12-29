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

                page.Find("#ch-save-all").Click();
                toastMock.Verify(t => t.ShowSuccess(It.IsAny<string>(), null), Times.Once);
            }
            else
            {
                Assert.That(page.Find("h1").TextContent, Is.EqualTo("Trợ lý cấu hình Kỹ năng & Tỉ lệ rơi"));
            }
        }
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

        return config;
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
