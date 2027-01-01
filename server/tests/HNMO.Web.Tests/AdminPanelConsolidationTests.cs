// <copyright file="AdminPanelConsolidationTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Globalization;
using System.Text.Json;
using System.Threading;
using Bunit;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.MuHelper;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.PlugIns.UltimateAutoPlay;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Shared.Services;
using HNMO.Web.Tests.Mcp;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>
/// Regression tests for the 1.0.8 AdminPanel consolidation (nav restructure, unified /autoplay and /bots,
/// ServerControl log deduplication, and security cross-links).
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class AdminPanelConsolidationTests
{
    private static readonly TimeSpan LoadTimeout = TimeSpan.FromSeconds(10);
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

    /// <summary><see cref="AutoPlay"/> exposes both <c>/autoplay</c> and legacy <c>/ultimate-autoplay</c>, consolidates all 3 autoplay layers, and saves switches.</summary>
    [Test]
    public async Task AutoPlayConsolidatesAllLayersAndPreservesLegacyRouteAsync()
    {
        var routes = typeof(AutoPlay)
            .GetCustomAttributes(typeof(RouteAttribute), inherit: false)
            .Cast<RouteAttribute>()
            .Select(r => r.Template)
            .ToArray();
        Assert.That(routes, Is.EquivalentTo(new[] { "/autoplay", "/ultimate-autoplay" }));

        var provider = new InMemoryPersistenceContextProvider();
        GameConfiguration config;
        using (var setup = provider.CreateNewContext())
        {
            config = setup.CreateNew<GameConfiguration>();

            var uap = setup.CreateNew<PlugInConfiguration>();
            uap.TypeId = typeof(UltimateAutoPlayPlugIn).GUID;
            uap.IsActive = true;
            uap.CustomConfiguration = JsonSerializer.Serialize(new UltimateAutoPlayConfiguration());
            config.PlugInConfigurations.Add(uap);

            var helper = setup.CreateNew<PlugInConfiguration>();
            helper.TypeId = typeof(MuHelperFeaturePlugIn).GUID;
            helper.IsActive = true;
            helper.CustomConfiguration = JsonSerializer.Serialize(new MuHelperConfiguration { MinLevel = 80 });
            config.PlugInConfigurations.Add(helper);

            var offlevel = setup.CreateNew<PlugInConfiguration>();
            offlevel.TypeId = typeof(OfflineLevelingChatCommandPlugIn).GUID;
            offlevel.IsActive = false;
            config.PlugInConfigurations.Add(offlevel);

            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        using var bunit = CreateBunitContext(
            provider,
            config,
            m =>
            {
                m.RegisterPlugIn<HNMO.GameLogic.IFeaturePlugIn, MuHelperFeaturePlugIn>();
                m.RegisterPlugIn<HNMO.GameLogic.PlugIns.IPlayerStateChangedPlugIn, UltimateAutoPlayPlugIn>();
                m.RegisterPlugIn<HNMO.GameLogic.PlugIns.ChatCommands.IChatCommandPlugIn, OfflineLevelingChatCommandPlugIn>();
            });
        var page = bunit.Render<AutoPlay>();

        page.WaitForElement("#autoplay-mu-helper input[type=number]", LoadTimeout);
        Assert.That(page.FindAll("#uap-admin-settings"), Has.Count.EqualTo(1));
        Assert.That(page.FindAll("#autoplay-default-off-note"), Has.Count.EqualTo(1));
        Assert.That(page.FindAll("#autoplay-mu-helper"), Has.Count.EqualTo(1));
        Assert.That(page.FindAll("#autoplay-offlevel"), Has.Count.EqualTo(1));
        Assert.That(page.Find("#autoplay-offlevel-state").TextContent.Trim(), Is.EqualTo("Off now"));
        Assert.That(page.Find("#autoplay-link-offlevel-sessions").GetAttribute("href"), Is.EqualTo("logged-in"));
        Assert.That(page.Find("#autoplay-link-delegated-reset").GetAttribute("href"), Is.EqualTo("resets-relife#resets-delegated"));
        Assert.That(page.Find("#autoplay-link-missions-half").GetAttribute("href"), Is.EqualTo("missions-rewards#online-half"));
        Assert.That(page.Find("#autoplay-link-goblin-points").GetAttribute("href"), Is.EqualTo("coins-currencies#coins-goblin-points"));

        page.Find("#uap-preset-off").Click();
        Assert.That(page.Find("#uap-on").HasAttribute("checked"), Is.False);
        page.Find("#uap-admin-save").Click();

        page.Find("#autoplay-offlevel-active").Change(true);
        page.Find("#autoplay-offlevel-save").Click();
        page.WaitForAssertion(() => Assert.That(page.Find("#autoplay-offlevel-state").TextContent.Trim(), Is.EqualTo("On now")), LoadTimeout);
    }

    /// <summary><see cref="BotsSettings"/> exposes all grouped <see cref="BotConfiguration"/> controls, forbidden maps, and live monitor section.</summary>
    [Test]
    public async Task BotsSettingsRendersAllGroupsAndSavesConfigurationAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        GameConfiguration config;
        using (var setup = provider.CreateNewContext())
        {
            config = setup.CreateNew<GameConfiguration>();
            var map = setup.CreateNew<GameMapDefinition>();
            map.Number = 0;
            map.Name = "Lorencia";
            config.Maps.Add(map);

            var botPlugin = setup.CreateNew<PlugInConfiguration>();
            botPlugin.TypeId = typeof(BotFeaturePlugIn).GUID;
            botPlugin.IsActive = false;
            botPlugin.CustomConfiguration = JsonSerializer.Serialize(new BotConfiguration { NumberOfAccounts = 12 });
            config.PlugInConfigurations.Add(botPlugin);

            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        using var bunit = CreateBunitContext(provider, config, m => m.RegisterPlugIn<HNMO.GameLogic.IFeaturePlugIn, BotFeaturePlugIn>());
        var page = bunit.Render<BotsSettings>();

        page.WaitForElement("#bots-accounts", LoadTimeout);
        Assert.That(page.FindAll("#bots-scaling"), Has.Count.EqualTo(1));
        Assert.That(page.FindAll("#bots-capacity-advisor"), Has.Count.EqualTo(1));
        Assert.That(page.Find("#bots-capacity-advisor").TextContent, Does.Contain("CPU"));
        Assert.That(page.FindAll("#bots-lifecycle"), Has.Count.EqualTo(1));
        Assert.That(page.FindAll("#bots-maps-poc"), Has.Count.EqualTo(1));
        Assert.That(page.FindAll("#bots-monitor"), Has.Count.EqualTo(1));
        Assert.That(page.Find("#bots-smart-chat"), Is.Not.Null);
        Assert.That(page.Find("#bots-map-0").GetAttribute("type"), Is.EqualTo("checkbox"));

        // The sentence tells the result before anything is saved.
        await page.Find("#bots-plugin-active").ChangeAsync(new Microsoft.AspNetCore.Components.ChangeEventArgs { Value = true }).ConfigureAwait(false);
        await page.Find("#bots-enabled").ChangeAsync(new Microsoft.AspNetCore.Components.ChangeEventArgs { Value = false }).ConfigureAwait(false);
        Assert.That(page.Find("#bots-summary").TextContent, Is.EqualTo("No bots come online."));
        await page.Find("#bots-enabled").ChangeAsync(new Microsoft.AspNetCore.Components.ChangeEventArgs { Value = true }).ConfigureAwait(false);
        await page.Find("#bots-accounts").ChangeAsync(new Microsoft.AspNetCore.Components.ChangeEventArgs { Value = "25" }).ConfigureAwait(false);
        await page.Find("#bots-chars-per-account").ChangeAsync(new Microsoft.AspNetCore.Components.ChangeEventArgs { Value = "4" }).ConfigureAwait(false);
        Assert.That(page.Find("#bots-summary").TextContent, Is.EqualTo("Up to 100 bots in the evening and about 60 at the quietest hour, but never more than 60% of a server's places."));
        await page.Find("#bots-min-share").ChangeAsync(new Microsoft.AspNetCore.Components.ChangeEventArgs { Value = "100" }).ConfigureAwait(false);
        Assert.That(page.Find("#bots-summary").TextContent, Is.EqualTo("Up to 100 bots, day and night, but never more than 60% of a server's places."));

        // Peak hours of the host: the numbers of the pattern, still within the host's own maximum.
        Assert.That(page.FindAll("#bots-crowd-pattern"), Is.Empty, "off by default");
        await page.Find("#bots-crowd-on").ChangeAsync(new Microsoft.AspNetCore.Components.ChangeEventArgs { Value = true }).ConfigureAwait(false);
        await page.Find("#bots-crowd-pattern").ChangeAsync(new Microsoft.AspNetCore.Components.ChangeEventArgs { Value = "FreshLaunch" }).ConfigureAwait(false);
        await page.Find("#bots-crowd-start").ChangeAsync(new Microsoft.AspNetCore.Components.ChangeEventArgs { Value = "20" }).ConfigureAwait(false);
        await page.Find("#bots-crowd-end").ChangeAsync(new Microsoft.AspNetCore.Components.ChangeEventArgs { Value = "2" }).ConfigureAwait(false);
        Assert.That(page.Find("#bots-summary").TextContent, Is.EqualTo("Up to 100 bots from 20:00 to 2:00 and about 45 in the other hours, fewer when many real players are online, and never more than 60% of a server's places."));
        Assert.That(page.Find("#bots-crowd-fill").GetAttribute("title"), Is.Not.Empty);
        await page.Find("#bots-crowd-fill").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs()).ConfigureAwait(false);
        Assert.That(page.Find("#bots-accounts").GetAttribute("value"), Is.Not.EqualTo("25").And.Not.EqualTo("0"));
        Assert.That(page.Find("#bots-chars-per-account").GetAttribute("value"), Is.EqualTo("2"));
        Assert.That(page.Find("#bots-capacity-percent").GetAttribute("value"), Is.EqualTo("25"));
        await page.Find("#bots-accounts").ChangeAsync(new Microsoft.AspNetCore.Components.ChangeEventArgs { Value = "25" }).ConfigureAwait(false);
        Assert.That(page.Find("#bots-gear-tier-result").TextContent, Does.StartWith("Bots wear what they find"));
        await page.Find("#bots-gear-tier").ChangeAsync(new Microsoft.AspNetCore.Components.ChangeEventArgs { Value = "Mid9To11" }).ConfigureAwait(false);
        Assert.That(page.Find("#bots-gear-tier-result").TextContent, Does.StartWith("New bots start with items of +9 to +11."));
        page.Find("#bots-map-0").Change(true);
        page.Find("#bots-poc-accounts").Change("Ann, Bob");
        Assert.That(page.FindAll("#bots-limit"), Is.Empty);
        page.Find("#bots-save").Click();

        page.WaitForAssertion(() => Assert.That(page.Find("#bots-status-badge").TextContent.Trim(), Is.EqualTo("On now")), LoadTimeout);
        using var verifyContext = provider.CreateNewTypedContext(typeof(PlugInConfiguration), false);
        var storedRow = (await verifyContext.GetAsync<PlugInConfiguration>().ConfigureAwait(false))
            .Single(p => p.TypeId == typeof(BotFeaturePlugIn).GUID);
        var source = bunit.Services.GetRequiredService<IDataSource<GameConfiguration>>();
        var saved = storedRow.GetConfiguration<BotConfiguration>(new ByDataSourceReferenceHandler(source));
        Assert.That(storedRow.IsActive, Is.True);
        Assert.That(saved!.Enabled, Is.True);
        Assert.That(saved.NumberOfAccounts, Is.EqualTo(25));
        Assert.That(saved.MapsForbiddenForBots.Select(m => m.Number), Does.Contain((short)0));
        Assert.That(saved.ProofOfConceptAccounts, Is.EqualTo("Ann, Bob"));
        Assert.That(saved.GearTier, Is.EqualTo(HNMO.Interfaces.BotGearTierPresetId.Mid9To11));
        Assert.That(saved.MaxWearItemLevel, Is.EqualTo(15));
        Assert.That(saved.CrowdPatternEnabled, Is.True);
        Assert.That(saved.CrowdPattern, Is.EqualTo(HNMO.Interfaces.BotPopulationPresetId.FreshLaunch));
        Assert.That((saved.CrowdPeakStartHour, saved.CrowdPeakEndHour), Is.EqualTo((20, 2)));
    }

    /// <summary>
    /// Verifies that maps sharing a <see cref="GameMapDefinition.Number"/> (such as Devil Square 1..4 and 5..7)
    /// receive distinct checkbox IDs and <c>for</c> labels and toggle independently.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task BotsSettingsGivesUniqueLabelsAndIdsToDevilSquareMapsAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        GameConfiguration config;
        using (var setup = provider.CreateNewContext())
        {
            config = setup.CreateNew<GameConfiguration>();
            void AddMap(short number, int discriminator, string name)
            {
                var map = setup.CreateNew<GameMapDefinition>();
                map.Number = number;
                map.Discriminator = discriminator;
                map.Name = name;
                config.Maps.Add(map);
            }

            AddMap(0, 0, "Lorencia");
            AddMap(9, 1, "Devil Square 1");
            AddMap(9, 2, "Devil Square 2");
            AddMap(9, 3, "Devil Square 3");
            AddMap(9, 4, "Devil Square 4");
            AddMap(32, 5, "Devil Square 5");
            AddMap(32, 6, "Devil Square 6");
            AddMap(32, 7, "Devil Square 7");

            var botPlugin = setup.CreateNew<PlugInConfiguration>();
            botPlugin.TypeId = typeof(BotFeaturePlugIn).GUID;
            botPlugin.IsActive = false;
            botPlugin.CustomConfiguration = JsonSerializer.Serialize(new BotConfiguration { NumberOfAccounts = 12 });
            config.PlugInConfigurations.Add(botPlugin);

            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        using var bunit = CreateBunitContext(provider, config, m => m.RegisterPlugIn<HNMO.GameLogic.IFeaturePlugIn, BotFeaturePlugIn>());
        var page = bunit.Render<BotsSettings>();
        page.WaitForElement("#bots-forbidden-maps", LoadTimeout);

        var inputs = page.FindAll("#bots-forbidden-maps input[type=checkbox]");
        var ids = inputs.Select(i => i.GetAttribute("id")).ToList();
        Assert.That(ids, Is.Unique);
        Assert.That(ids, Is.EquivalentTo(new[]
        {
            "bots-map-0",
            "bots-map-9-1",
            "bots-map-9-2",
            "bots-map-9-3",
            "bots-map-9-4",
            "bots-map-32-5",
            "bots-map-32-6",
            "bots-map-32-7",
        }));

        foreach (var (id, expectedLabel) in new[]
        {
            ("bots-map-9-1", "Devil Square 1"),
            ("bots-map-9-2", "Devil Square 2"),
            ("bots-map-9-3", "Devil Square 3"),
            ("bots-map-9-4", "Devil Square 4"),
            ("bots-map-32-5", "Devil Square 5"),
            ("bots-map-32-6", "Devil Square 6"),
            ("bots-map-32-7", "Devil Square 7"),
        })
        {
            Assert.That(page.Find($"label[for='{id}']").TextContent.Trim(), Is.EqualTo(expectedLabel));
        }

        await page.Find("#bots-plugin-active").ChangeAsync(new Microsoft.AspNetCore.Components.ChangeEventArgs { Value = true }).ConfigureAwait(false);
        await page.Find("#bots-enabled").ChangeAsync(new Microsoft.AspNetCore.Components.ChangeEventArgs { Value = true }).ConfigureAwait(false);
        page.Find("#bots-map-9-2").Change(true);
        page.Find("#bots-save").Click();
        page.WaitForAssertion(() => Assert.That(page.Find("#bots-status-badge").TextContent.Trim(), Is.EqualTo("On now")), LoadTimeout);

        using var verifyContext = provider.CreateNewTypedContext(typeof(PlugInConfiguration), false);
        var storedRow = (await verifyContext.GetAsync<PlugInConfiguration>().ConfigureAwait(false))
            .Single(p => p.TypeId == typeof(BotFeaturePlugIn).GUID);
        var source = bunit.Services.GetRequiredService<IDataSource<GameConfiguration>>();
        var saved = storedRow.GetConfiguration<BotConfiguration>(new ByDataSourceReferenceHandler(source));
        Assert.That(saved!.MapsForbiddenForBots.Select(m => (m.Number, m.Discriminator)), Is.EqualTo(new[] { ((short)9, 2) }));
    }

    /// <summary>
    /// Next to the starter-gear switch, the Bots page must tell hosts in EN and VI that existing bots
    /// do not change until they reset and regenerate.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task BotsSettingsShowsExistingBotsResetNoteInEnglishAndVietnameseAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        GameConfiguration config;
        using (var setup = provider.CreateNewContext())
        {
            config = setup.CreateNew<GameConfiguration>();
            var map = setup.CreateNew<GameMapDefinition>();
            map.Number = 0;
            map.Name = "Lorencia";
            config.Maps.Add(map);
            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        var prevUi = CultureInfo.CurrentUICulture;
        var prevCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
            using (var enUnit = CreateBunitContext(provider, config, m => m.RegisterPlugIn<HNMO.GameLogic.IFeaturePlugIn, BotFeaturePlugIn>()))
            {
                var enPage = enUnit.Render<BotsSettings>();
                enPage.WaitForElement("#bots-fresh-chars", LoadTimeout);
                var freshBoxText = enPage.Find("#bots-fresh-chars").ParentElement!.ParentElement!.TextContent;
                Assert.That(freshBoxText, Does.Contain("until you reset and regenerate").IgnoreCase);
            }

            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi-VN");
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("vi-VN");
            using (var viUnit = CreateBunitContext(provider, config, m => m.RegisterPlugIn<HNMO.GameLogic.IFeaturePlugIn, BotFeaturePlugIn>()))
            {
                var viPage = viUnit.Render<BotsSettings>();
                viPage.WaitForElement("#bots-fresh-chars", LoadTimeout);
                var freshBoxTextVi = viPage.Find("#bots-fresh-chars").ParentElement!.ParentElement!.TextContent;
                Assert.That(freshBoxTextVi, Does.Contain("xóa và tạo lại").IgnoreCase);
            }
        }
        finally
        {
            CultureInfo.CurrentUICulture = prevUi;
            CultureInfo.CurrentCulture = prevCulture;
        }
    }

    private static (int Accounts, int Share) SavedAccounts(InMemoryPersistenceContextProvider provider)
    {
        using var context = provider.CreateNewTypedContext(typeof(PlugInConfiguration), false);
        var row = context.GetAsync<PlugInConfiguration>().GetAwaiter().GetResult().Single(p => p.TypeId == typeof(BotFeaturePlugIn).GUID);
        var json = System.Text.Json.Nodes.JsonNode.Parse(row.CustomConfiguration!)!.AsObject();
        return (json["NumberOfAccounts"]!.GetValue<int>(), json["MinOnlineSharePercent"]!.GetValue<int>());
    }

    /// <summary>Without a linked account, the page of the bots says why there are ten at most, and saves that number.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task BotsSettingsLimitsAHostWithoutAccountAsync()
    {
        BotLimit.MaximumForTests = () => 10;
        try
        {
            var provider = new InMemoryPersistenceContextProvider();
            GameConfiguration config;
            using (var setup = provider.CreateNewContext())
            {
                config = setup.CreateNew<GameConfiguration>();
                var botPlugin = setup.CreateNew<PlugInConfiguration>();
                botPlugin.TypeId = typeof(BotFeaturePlugIn).GUID;
                botPlugin.IsActive = true;
                botPlugin.CustomConfiguration = JsonSerializer.Serialize(new BotConfiguration { Enabled = true, NumberOfAccounts = 40, MinOnlineSharePercent = 100 });
                var crywolf = setup.CreateNew<GameMapDefinition>();
                crywolf.Number = 34;
                crywolf.Name = "Crywolf Fortress";
                config.Maps.Add(crywolf);
                config.PlugInConfigurations.Add(botPlugin);
                await setup.SaveChangesAsync().ConfigureAwait(false);
            }

            using var bunit = CreateBunitContext(provider, config, m => m.RegisterPlugIn<HNMO.GameLogic.IFeaturePlugIn, BotFeaturePlugIn>());
            var page = bunit.Render<BotsSettings>();
            page.WaitForElement("#bots-limit", LoadTimeout);
            Assert.That(page.Find("#bots-limit").TextContent, Does.Contain("up to 10 bots"));

            // The hint about the computer counts the bots which really come online, and forgets a map once it's forbidden.
            string Hint() => page.Find("#bots-capacity-advisor").TextContent;
            Assert.That(page.Find("#bots-can-carry").TextContent, Does.Match("About [1-9][0-9,]* bots"));
            Assert.That(Hint(), Does.Contain("Bots: 10/10 ").And.Contain("Crywolf Fortress").And.Not.Contain("Arena"));
            BotLimit.MaximumForTests = () => 25;
            page.Render();
            Assert.That(Hint(), Does.Contain("Bots: 25/25 "));
            BotLimit.MaximumForTests = () => 10;
            page.Find("#bots-map-34").Change(true);
            Assert.That(Hint(), Does.Not.Contain("Crywolf"));
            page.Find("#bots-map-34").Change(false);
            Assert.That(page.Find("#bots-limit a").GetAttribute("href"), Is.EqualTo("host-profile"));
            Assert.That(page.Find("#bots-summary").TextContent, Does.StartWith("Up to 10 bots"));
            Assert.That(page.Find("#bots-poc-accounts").HasAttribute("disabled"), Is.True);

            // Another setting is saved: the higher number stays. A new number is cut.
            page.Find("#bots-min-share").Change("90");
            await page.Find("#bots-save").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs()).ConfigureAwait(false);
            page.WaitForAssertion(() => Assert.That(SavedAccounts(provider), Is.EqualTo((40, 90))), LoadTimeout);
            page.WaitForElement("#bots-accounts", LoadTimeout);
            page.Find("#bots-accounts").Change("30");
            page.Find("#bots-make-room").Change(true);
            await page.Find("#bots-save").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs()).ConfigureAwait(false);
            page.WaitForAssertion(() => Assert.That(SavedAccounts(provider), Is.EqualTo((2, 90))), LoadTimeout);
            using var saved = provider.CreateNewTypedContext(typeof(PlugInConfiguration), false);
            Assert.That((await saved.GetAsync<PlugInConfiguration>().ConfigureAwait(false)).Single(p => p.TypeId == typeof(BotFeaturePlugIn).GUID).CustomConfiguration, Does.Match("\"MakeRoomForPlayers\":\\s*true"));
        }
        finally
        {
            BotLimit.MaximumForTests = () => null;
        }
    }

    /// <summary><see cref="BotsSettings"/> exposes and round-trips all 6 fairness, gear-cap, and load-indicator controls directly on <see cref="BotConfiguration"/>.</summary>
    [Test]
    public async Task BotsSettingsSavesFairnessAndVisibilityJsonPropertiesAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        GameConfiguration config;
        using (var setup = provider.CreateNewContext())
        {
            config = setup.CreateNew<GameConfiguration>();
            var botPlugin = setup.CreateNew<PlugInConfiguration>();
            botPlugin.TypeId = typeof(BotFeaturePlugIn).GUID;
            botPlugin.IsActive = true;
            botPlugin.CustomConfiguration = """
                {
                  "Enabled": true,
                  "ForbidBossAndGoldenTargets": false,
                  "MaxWearItemLevel": 13,
                  "AllowExcellentGear": false,
                  "AllowAncientGear": true,
                  "AutoEquipMilestoneWings": false,
                  "IncludeBotsInLoadIndicators": false
                }
                """;
            config.PlugInConfigurations.Add(botPlugin);
            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        using var bunit = CreateBunitContext(provider, config, m => m.RegisterPlugIn<HNMO.GameLogic.IFeaturePlugIn, BotFeaturePlugIn>());
        var page = bunit.Render<BotsSettings>();

        page.WaitForElement("#bots-forbid-boss-golden", LoadTimeout);
        Assert.That(page.FindAll("#bots-fairness"), Has.Count.EqualTo(1));
        Assert.That(page.Find("#bots-forbid-boss-golden").HasAttribute("checked"), Is.False);
        Assert.That(page.Find("#bots-max-wear-level").GetAttribute("value"), Is.EqualTo("13"));
        Assert.That(page.Find("#bots-allow-anc").HasAttribute("checked"), Is.True);
        Assert.That(page.FindAll("#bots-hide-public"), Is.Empty);

        page.Find("#bots-forbid-boss-golden").Change(true);
        page.Find("#bots-max-wear-level").Change("11");
        page.Find("#bots-allow-exc").Change(true);
        page.Find("#bots-allow-anc").Change(false);
        page.Find("#bots-auto-wings").Change(true);
        page.Find("#bots-include-load").Change(false);

        // Selling is on without a saved value; the host can switch it off.
        Assert.That(page.Find("#bots-stores").HasAttribute("checked"), Is.True);
        page.Find("#bots-stores").Change(true);
        page.Find("#bots-purchases").Change("500");

        // These are on without a saved value.
        foreach (var id in new[] { "#bots-long-talks", "#bots-team-play", "#bots-careful", "#bots-nature", "#bots-answers", "#bots-guilds" })
        {
            Assert.That(page.Find(id).HasAttribute("checked"), Is.True, id);
            page.Find(id).Change(false);
        }

        await page.Find("#bots-save").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

        page.WaitForAssertion(() =>
        {
            using var checkCtx = provider.CreateNewTypedContext(typeof(PlugInConfiguration), false);
            var row = checkCtx.GetAsync<PlugInConfiguration>().GetAwaiter().GetResult()
                .Single(p => p.TypeId == typeof(BotFeaturePlugIn).GUID);
            var json = System.Text.Json.Nodes.JsonNode.Parse(row.CustomConfiguration!)!.AsObject();
            Assert.That(json["ForbidBossAndGoldenTargets"]?.GetValue<bool>(), Is.True);
            Assert.That(json["MaxWearItemLevel"]?.GetValue<int>(), Is.EqualTo(11));
            Assert.That(json["AllowExcellentGear"]?.GetValue<bool>(), Is.True);
            Assert.That(json["AllowAncientGear"]?.GetValue<bool>(), Is.False);
            Assert.That(json["AutoEquipMilestoneWings"]?.GetValue<bool>(), Is.True);
            Assert.That(json["IncludeBotsInLoadIndicators"]?.GetValue<bool>(), Is.False);
            Assert.That(json["AnswerPlayers"]?.GetValue<bool>(), Is.False);
            Assert.That(json["LongConversations"]?.GetValue<bool>(), Is.False);
            Assert.That(json["TeamPlay"]?.GetValue<bool>(), Is.False);
            Assert.That(json["CarefulFighting"]?.GetValue<bool>(), Is.False);
            Assert.That(json["OwnNature"]?.GetValue<bool>(), Is.False);
            Assert.That(json["PersonalStores"]?.GetValue<bool>(), Is.True);
            Assert.That(json["MaximumPurchasesPerDay"]?.GetValue<int>(), Is.EqualTo(100));
            Assert.That(json["BotGuilds"]?.GetValue<bool>(), Is.False);

            var cfgSource = bunit.Services.GetRequiredService<IDataSource<GameConfiguration>>();
            var typedCfg = row.GetConfiguration<BotConfiguration>(new ByDataSourceReferenceHandler(cfgSource));
            Assert.That(typedCfg, Is.Not.Null);
            Assert.That(typedCfg!.ForbidBossAndGoldenTargets, Is.True);
            Assert.That(typedCfg.MaxWearItemLevel, Is.EqualTo(11));
            Assert.That(typedCfg.AllowExcellentGear, Is.True);
            Assert.That(typedCfg.AllowAncientGear, Is.False);
            Assert.That(typedCfg.AutoEquipMilestoneWings, Is.True);
            Assert.That(typedCfg.IncludeBotsInLoadIndicators, Is.False);
        }, LoadTimeout);
    }

    /// <summary><see cref="AdminNavCatalog"/> mismatches reported in QA are corrected in EN and VI.</summary>
    [Test]
    public void AdminNavCatalogDescriptionsMatchTargetPages()
    {
        Assert.That(AdminNavCatalog.FindByRoute("qol-settings")!.TitleEn, Is.EqualTo("QoL Commands & Mining"));
        Assert.That(AdminNavCatalog.FindByRoute("qol-settings")!.DescriptionEn, Does.Not.Contain("auto-play").IgnoreCase);
        Assert.That(AdminNavCatalog.FindByRoute("gameplay-rules")!.DescriptionEn, Does.Not.Contain("helper").IgnoreCase.And.Not.Contain("party EXP"));
        Assert.That(AdminNavCatalog.FindByRoute("host-settings")!.TitleEn, Does.Not.Contain("VietQR"));
        Assert.That(AdminNavCatalog.FindByRoute("topup-milestones")!.DescriptionEn, Does.Not.Contain("VietQR"));
        Assert.That(AdminNavCatalog.FindByRoute("s6-events")!.TitleEn, Is.EqualTo("S6 Events & Exchanges"));
        Assert.That(AdminNavCatalog.FindByRoute("state-retention")!.TitleEn, Does.Not.Contain("Backups"));
        Assert.That(AdminNavCatalog.FindByRoute("ultimate-autoplay"), Is.Null, "replaced by unified /autoplay");
        Assert.That(AdminNavCatalog.FindByRoute("autoplay")!.GroupId, Is.EqualTo("rules"));
        Assert.That(AdminNavCatalog.FindByRoute("bots")!.GroupId, Is.EqualTo("players"));
    }

    /// <summary><see cref="ServerControl"/> links directly to <c>server-logs</c> instead of an inline log dropdown.</summary>
    [Test]
    public void ServerControlLogsCardLinksToServerLogs()
    {
        var previousUrl = ServerControl.LauncherUrlForTests;
        try
        {
            ServerControl.LauncherUrlForTests = () => "http://127.0.0.1:18080";
            using var handler = new System.Net.Http.HttpClient(new StubStatusHandler());
            using var context = new BunitContext();
            context.Services.AddSingleton(Mock.Of<IToastService>());
            context.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
            context.AddAuthorization().SetAuthorized("admin").SetRoles("Administrator");

            var page = context.Render<ServerControl>(p => p.Add(c => c.Client, handler));
            Assert.That(page.Find("#server-control-logs-live").GetAttribute("href"), Is.EqualTo("server-logs?tab=live"));
            Assert.That(page.Find("#server-control-logs-files").GetAttribute("href"), Is.EqualTo("server-logs?tab=files"));
            Assert.That(page.FindAll("#server-control-logs select"), Is.Empty);
        }
        finally
        {
            ServerControl.LauncherUrlForTests = previousUrl;
        }
    }

    private sealed class StubStatusHandler : System.Net.Http.HttpMessageHandler
    {
        protected override Task<System.Net.Http.HttpResponseMessage> SendAsync(System.Net.Http.HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new System.Net.Http.HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new System.Net.Http.StringContent(
                    "{\"webGame\":true,\"database\":true,\"gameServer\":true,\"launcherEnabled\":true,\"isLaunching\":false,\"autoStartEnabled\":false,\"serviceInstalled\":false,\"backupTotalBytes\":0,\"backups\":[]}",
                    System.Text.Encoding.UTF8,
                    "application/json"),
            });
    }

    private static BunitContext CreateBunitContext(InMemoryPersistenceContextProvider provider, GameConfiguration config, Action<PlugInManager> registerPlugIns)
    {
        var source = new Mock<IDataSource<GameConfiguration>>();
        source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(config);
        source.Setup(s => s.GetContextAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => provider.CreateNewContext());
        var manager = new PlugInManager([], NullLoggerFactory.Instance, null, null);
        registerPlugIns(manager);

        var writes = new PluginWriteOperations(
            provider,
            source.Object,
            manager,
            AdminOperationTestServices.CreateExecutor(),
            new AdminChangeConfirmation(TimeProvider.System),
            new AdminWriteSettings { ReadOnly = false });

        var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddSingleton<IPersistenceContextProvider>(provider);
        context.Services.AddSingleton(source.Object);
        context.Services.AddSingleton(writes);
        context.Services.AddSingleton(Mock.Of<IToastService>());
        context.Services.AddSingleton<IChangeNotificationService, ChangeNotificationService>();
        context.Services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        context.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
        return context;
    }
}
