// <copyright file="VaultChaosRewardsPageTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Threading;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.Arena;
using HNMO.GameLogic.PlugIns.GameplayRules;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Tests.Mcp;

/// <summary>
/// bUnit tests for Chaos Machine Rates, Multi-Vault, and Event Rewards Editor (<c>/vault-chaos-rewards</c>).
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class VaultChaosRewardsPageTests
{
    private static readonly TimeSpan LoadTimeout = TimeSpan.FromSeconds(10);

    private BunitContext _context = null!;
    private CultureInfo _previousUiCulture = null!;
    private InMemoryPersistenceContextProvider _provider = null!;
    private PlugInConfiguration _chaosPlugin = null!;
    private PlugInConfiguration _vaultPlugin = null!;
    private GameConfiguration _config = null!;
    private InMemoryAdminAuditRepository _audit = null!;
    private string _file = null!;

    /// <summary>Sets up bUnit context with ChaosRates, MultiVault, and a Blood Castle level reward.</summary>
    /// <returns>The task.</returns>
    [SetUp]
    public async Task SetUpAsync()
    {
        HnmoPlayerStateRowStoreRegistry.ResetForTests();
        this._previousUiCulture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        this._file = Path.Combine(Path.GetTempPath(), $"hnmo-vcr-{Guid.NewGuid():N}.json");

        var provider = new InMemoryPersistenceContextProvider();
        this._provider = provider;
        using (var setup = provider.CreateNewContext())
        {
            this._config = setup.CreateNew<GameConfiguration>();
            var bc = setup.CreateNew<MiniGameDefinition>();
            bc.Type = MiniGameType.BloodCastle;
            bc.GameLevel = 1;
            bc.Name = "Blood Castle 1";
            var reward = setup.CreateNew<MiniGameReward>();
            reward.RewardType = MiniGameRewardType.Money;
            reward.RewardAmount = 50000;
            reward.RequiredSuccess = MiniGameSuccessFlags.Winner;
            bc.Rewards.Add(reward);
            this._config.MiniGameDefinitions.Add(bc);

            this._chaosPlugin = setup.CreateNew<PlugInConfiguration>();
            this._chaosPlugin.TypeId = typeof(ChaosRatesPlugIn).GUID;
            this._chaosPlugin.IsActive = true;

            this._vaultPlugin = setup.CreateNew<PlugInConfiguration>();
            this._vaultPlugin.TypeId = typeof(MultiVaultPlugIn).GUID;
            this._vaultPlugin.IsActive = true;
            this._vaultPlugin.CustomConfiguration = JsonSerializer.Serialize(new MultiVaultConfiguration { FileName = this._file });

            this._config.PlugInConfigurations.Add(this._chaosPlugin);
            this._config.PlugInConfigurations.Add(this._vaultPlugin);
            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        var source = new Mock<IDataSource<GameConfiguration>>();
        source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(this._config);
        var manager = new PlugInManager([], Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance, null, null);
        manager.RegisterPlugIn<IFeaturePlugIn, ChaosRatesPlugIn>();
        manager.RegisterPlugIn<IFeaturePlugIn, MultiVaultPlugIn>();
        this._audit = new InMemoryAdminAuditRepository();
        var executor = AdminOperationTestServices.CreateExecutor(audit: this._audit);
        var writes = new PluginWriteOperations(provider, source.Object, manager, executor, new AdminChangeConfirmation(TimeProvider.System), new AdminWriteSettings { ReadOnly = false });
        var rewardsOps = new EventRewardsOperations(provider, source.Object, executor);

        this._context = new BunitContext();
        this._context.JSInterop.Mode = JSRuntimeMode.Loose;
        this._context.Services.AddSingleton<IPersistenceContextProvider>(provider);
        this._context.Services.AddSingleton(writes);
        this._context.Services.AddSingleton(source.Object);
        this._context.Services.AddSingleton(rewardsOps);
        this._context.Services.AddSingleton(Mock.Of<IToastService>());
        this._context.Services.AddSingleton(Mock.Of<ILogger<VaultChaosRewards>>());
        this._context.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
    }

    /// <summary>Cleans up bUnit and temporary state.</summary>
    [TearDown]
    public void TearDown()
    {
        this._context.Dispose();
        HnmoPlayerStateRowStoreRegistry.ResetForTests();
        CultureInfo.CurrentUICulture = this._previousUiCulture;
        if (File.Exists(this._file))
        {
            File.Delete(this._file);
        }
    }

    /// <summary>Verifies Chaos rates save, Multi-vault save, and per-level Event Rewards add/save with audit entry.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SavesChaosRatesMultiVaultAndEventRewardsAsync()
    {
        var cut = this._context.Render<VaultChaosRewards>();
        cut.WaitForAssertion(() => Assert.That(cut.FindAll(".vcr-reward"), Has.Count.EqualTo(1)), LoadTimeout);

        Assert.That(cut.Find("details.page-help").TextContent, Contains.Substring("/vault"));

        cut.Find("#vcr-chaos-on").Change(true);
        cut.Find("#vcr-chaos-mult").Change("1.5");
        cut.Find("#vcr-chaos-add").Click();
        cut.Find("#vcr-chaos-save").Click();
        cut.WaitForAssertion(() =>
        {
            var cfg = JsonSerializer.Deserialize<ChaosRatesConfiguration>(this._chaosPlugin.CustomConfiguration ?? "{}");
            Assert.That(cfg?.Enabled, Is.True);
            Assert.That(cfg?.ServerWideMultiplier, Is.EqualTo(1.5).Within(0.01));
            Assert.That(cfg?.RecipeOverrides, Has.Count.EqualTo(1));
        }, LoadTimeout);

        cut.Find("#vcr-vault-on").Change(true);
        cut.Find("#vcr-v-def").Change("2");
        cut.Find("#vcr-vault-save").Click();
        cut.WaitForAssertion(() =>
        {
            var cfg = JsonSerializer.Deserialize<MultiVaultConfiguration>(this._vaultPlugin.CustomConfiguration ?? "{}");
            Assert.That(cfg?.Enabled, Is.True);
            Assert.That(cfg?.DefaultVaultCount, Is.EqualTo(2));
        }, LoadTimeout);

        cut.Find("#vcr-ev-add").Click();
        cut.Find("#vcr-ev-save").Click();
        cut.WaitForAssertion(() => Assert.That(cut.FindAll(".vcr-reward"), Has.Count.EqualTo(2)), LoadTimeout);

        var (audits, _) = await this._audit.ReadAsync(0, 50).ConfigureAwait(false);
        Assert.That(audits.Any(e => e.Operation == "event_rewards_save"), Is.True);
    }

    /// <summary>What this season doesn't have stays as it is when another value is changed, in all three parts.</summary>
    [Test]
    public void SavingKeepsEverythingElse()
    {
        var chaos = new ChaosRatesConfiguration { ServerWideMultiplier = 1.25, RecipeOverrides = [new() { RecipeNumber = 250, RecipeName = "Mine", SuccessRateOverridePercent = 33, RateMultiplier = 1.7 }, new() { RecipeNumber = 251 }] };
        this._chaosPlugin.CustomConfiguration = JsonSerializer.Serialize(chaos);
        var vault = new MultiVaultConfiguration { FileName = this._file, DefaultVaultCount = 3, MaxVaultsPerAccount = 17, VipExtraVaults = 4, PurchaseExtraVaultCost = 77, PurchaseCoinType = CashShopCoinType.GoblinPoints };
        this._vaultPlugin.CustomConfiguration = JsonSerializer.Serialize(vault);
        var reward = this._config.MiniGameDefinitions.Single().Rewards.Single();
        reward.Rank = 99;
        reward.RequiredSuccess = MiniGameSuccessFlags.Loser | MiniGameSuccessFlags.WinnerExists;

        var cut = this._context.Render<VaultChaosRewards>();
        cut.WaitForAssertion(() => Assert.That(cut.FindAll(".vcr-reward"), Has.Count.EqualTo(1)), LoadTimeout);
        cut.Find("#vcr-chaos-mult").Change("1.5");
        cut.Find("#vcr-chaos-save").Click();
        chaos.ServerWideMultiplier = 1.5;
        cut.WaitForAssertion(() => Assert.That(Again<ChaosRatesConfiguration>(this._chaosPlugin), Is.EqualTo(JsonSerializer.Serialize(chaos))), LoadTimeout);

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("#vcr-v-vip"), Has.Count.EqualTo(1)), LoadTimeout);
        cut.Find("#vcr-v-vip").Change("5");
        cut.Find("#vcr-vault-save").Click();
        vault.VipExtraVaults = 5;
        cut.WaitForAssertion(() => Assert.That(Again<MultiVaultConfiguration>(this._vaultPlugin), Is.EqualTo(JsonSerializer.Serialize(vault))), LoadTimeout);

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("#vcr-ev-0-amount"), Has.Count.EqualTo(1)), LoadTimeout);
        cut.Find("#vcr-ev-0-amount").Change("1234");
        cut.Find("#vcr-ev-save").Click();
        cut.WaitForAssertion(
            () =>
            {
                var saved = this._config.MiniGameDefinitions.Single().Rewards.Single();
                Assert.That(
                    (saved.Rank, saved.RewardAmount, saved.RewardType, saved.RequiredSuccess),
                    Is.EqualTo(((int?)99, 1234, MiniGameRewardType.Money, MiniGameSuccessFlags.Loser | MiniGameSuccessFlags.WinnerExists)));
            },
            LoadTimeout);
    }

    /// <summary>Saving one part leaves what was changed in the other two and isn't saved yet.</summary>
    /// <param name="save">The button which saves one part.</param>
    [TestCase("#vcr-chaos-save")]
    [TestCase("#vcr-vault-save")]
    [TestCase("#vcr-ev-save")]
    public void SavingOnePartLeavesTheOthersOnThePage(string save)
    {
        this._vaultPlugin.CustomConfiguration = JsonSerializer.Serialize(new MultiVaultConfiguration { FileName = this._file, Enabled = true });
        var cut = this._context.Render<VaultChaosRewards>();
        cut.WaitForAssertion(() => Assert.That(cut.FindAll(".vcr-reward"), Has.Count.EqualTo(1)), LoadTimeout);
        cut.Find("#vcr-chaos-mult").Change("1.5");
        cut.Find("#vcr-v-vip").Change("7");
        cut.Find("#vcr-ev-0-amount").Change("1234");
        cut.Find(save).Click();
        cut.WaitForAssertion(() => Assert.That(cut.Find(save).HasAttribute("disabled"), Is.False), LoadTimeout);

        string? Shown(string id) => cut.Find(id).GetAttribute("value");
        Assert.That((Shown("#vcr-chaos-mult"), Shown("#vcr-v-vip"), Shown("#vcr-ev-0-amount")), Is.EqualTo(("1.5", "7", "1234")));
        Assert.That(this._config.MiniGameDefinitions.Single().Rewards.Single().RewardAmount, Is.EqualTo(save == "#vcr-ev-save" ? 1234 : 50000));
        Assert.That(Again<MultiVaultConfiguration>(this._vaultPlugin).Contains("\"VipExtraVaults\":7", StringComparison.Ordinal), Is.EqualTo(save == "#vcr-vault-save"));
    }

    /// <summary>Choosing another level and saving it keep what was changed for the first one.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task EachLevelKeepsItsChangesAsync()
    {
        var first = this._config.MiniGameDefinitions.Single();
        MiniGameDefinition second;
        using (var setup = this._provider.CreateNewContext())
        {
            second = setup.CreateNew<MiniGameDefinition>();
            (second.Type, second.GameLevel, second.Name) = (MiniGameType.BloodCastle, 2, "Blood Castle 2");
            var reward = setup.CreateNew<MiniGameReward>();
            (reward.RewardType, reward.RewardAmount) = (MiniGameRewardType.Money, 70000);
            second.Rewards.Add(reward);
            this._config.MiniGameDefinitions.Add(second);
            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        var cut = this._context.Render<VaultChaosRewards>();
        cut.WaitForAssertion(() => Assert.That(cut.FindAll(".vcr-reward"), Has.Count.EqualTo(1)), LoadTimeout);
        string? Amount() => cut.Find("#vcr-ev-0-amount").GetAttribute("value");
        void Choose(MiniGameDefinition level) => cut.Find("#vcr-ev-select").Change(((HNMO.Persistence.IIdentifiable)level).Id.ToString());

        Choose(first);
        cut.Find("#vcr-ev-0-amount").Change("1234");
        cut.Find("#vcr-ev-add").Click();
        Choose(second);
        Assert.That(Amount(), Is.EqualTo("70000"));
        cut.Find("#vcr-ev-0-amount").Change("5678");
        Choose(first);
        Assert.That((Amount(), cut.FindAll(".vcr-reward").Count), Is.EqualTo(("1234", 2)), "choosing another level");

        Choose(second);
        Assert.That(Amount(), Is.EqualTo("5678"));
        cut.Find("#vcr-ev-save").Click();
        cut.WaitForAssertion(() => Assert.That(second.Rewards.Single().RewardAmount, Is.EqualTo(5678)), LoadTimeout);
        cut.WaitForAssertion(() => Assert.That(cut.Find("#vcr-ev-save").HasAttribute("disabled"), Is.False), LoadTimeout);
        Assert.That(first.Rewards.Single().RewardAmount, Is.EqualTo(50000));

        Choose(first);
        Assert.That((Amount(), cut.FindAll(".vcr-reward").Count), Is.EqualTo(("1234", 2)), "saving another level");
        cut.Find("#vcr-ev-save").Click();
        cut.WaitForAssertion(() => Assert.That(first.Rewards.Select(reward => reward.RewardAmount).ToList(), Has.Count.EqualTo(2).And.Contains(1234)), LoadTimeout);
    }

    /// <summary>The vault settings changed elsewhere stay; the same value isn't overwritten.</summary>
    [Test]
    public void VaultSettingsChangedElsewhereStay()
    {
        var vault = new MultiVaultConfiguration { FileName = this._file, Enabled = true, DefaultVaultCount = 3, VipExtraVaults = 4 };
        this._vaultPlugin.CustomConfiguration = JsonSerializer.Serialize(vault);
        var cut = this._context.Render<VaultChaosRewards>();
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("#vcr-v-vip"), Has.Count.EqualTo(1)), LoadTimeout);
        vault.DefaultVaultCount = 2;
        this._vaultPlugin.CustomConfiguration = JsonSerializer.Serialize(vault);
        cut.Find("#vcr-v-vip").Change("5");
        cut.Find("#vcr-vault-save").Click();
        vault.VipExtraVaults = 5;
        cut.WaitForAssertion(() => Assert.That(Again<MultiVaultConfiguration>(this._vaultPlugin), Is.EqualTo(JsonSerializer.Serialize(vault))), LoadTimeout);
        cut.WaitForAssertion(() => Assert.That(cut.Find("#vcr-v-def").GetAttribute("value"), Is.EqualTo("2")), LoadTimeout);

        vault.VipExtraVaults = 6;
        this._vaultPlugin.CustomConfiguration = JsonSerializer.Serialize(vault);
        cut.Find("#vcr-v-vip").Change("7");
        cut.Find("#vcr-vault-save").Click();
        cut.WaitForAssertion(() => Assert.That(cut.Find("#vcr-vault-save").HasAttribute("disabled"), Is.False), LoadTimeout);
        Assert.That(Again<MultiVaultConfiguration>(this._vaultPlugin), Is.EqualTo(JsonSerializer.Serialize(vault)));
        Assert.That(cut.Find("#vcr-v-vip").GetAttribute("value"), Is.EqualTo("7"));
    }

    /// <summary>The sentences say what a combination and a reward do.</summary>
    [Test]
    public void SentencesFollowTheFields()
    {
        var cut = this._context.Render<VaultChaosRewards>();
        cut.WaitForAssertion(() => Assert.That(cut.FindAll(".vcr-reward"), Has.Count.EqualTo(1)), LoadTimeout);
        cut.Find("#vcr-chaos-mult").Change("2");
        cut.Find("#vcr-chaos-add").Click();
        cut.Find("#vcr-r-0-fixed").Change(true);
        cut.Find("#vcr-r-0-rate").Change("30");
        Assert.That(cut.Find(".vcr-recipe").TextContent, Does.Contain("works in 60% of all tries"));

        cut.Find("#vcr-ev-0-rank").Change("2");
        cut.Find("#vcr-ev-0-Alive").Change(true);
        Assert.That(cut.Find(".vcr-reward").TextContent, Does.Contain("Place 2: 50,000 Zen").And.Contain("Only for: the winner + players still alive"));
    }

    /// <summary>
    /// Saving changes the rows which exist in place: the monster which has to be destroyed for a reward isn't on the
    /// page and must stay. A removed row goes, a new one comes.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SavingEventRewardsKeepsTheRequiredKillAsync()
    {
        var definition = this._config.MiniGameDefinitions.Single();
        var gate = definition.Rewards.Single();
        MiniGameReward statue;
        using (var setup = this._provider.CreateNewContext())
        {
            var monster = setup.CreateNew<MonsterDefinition>();
            monster.Number = 131;
            this._config.Monsters.Add(monster);
            gate.RequiredKill = monster;
            statue = setup.CreateNew<MiniGameReward>();
            statue.RewardType = MiniGameRewardType.Experience;
            statue.RewardAmount = 70;
            statue.RequiredKill = monster;
            definition.Rewards.Add(statue);
            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        var operations = this._context.Services.GetRequiredService<EventRewardsOperations>();
        var definitionId = ((HNMO.Persistence.IIdentifiable)definition).Id;
        var rows = (await operations.LoadRewardsAsync(default).ConfigureAwait(false)).Rewards.ToList();
        rows[0].RewardAmount = 60000;
        rows.Add(new MiniGameRewardEntryDto { MiniGameDefinitionId = definitionId, RewardType = MiniGameRewardType.Money, RewardAmount = 5 });
        await operations.SaveRewardsForDefinitionAsync(definitionId, rows, default).ConfigureAwait(false);

        Assert.That(definition.Rewards, Has.Count.EqualTo(3));
        Assert.That(definition.Rewards, Does.Contain(gate).And.Contain(statue), "The rows are changed in place.");
        Assert.That((gate.RewardAmount, gate.RequiredKill?.Number), Is.EqualTo((60000, (short?)131)));
        Assert.That((statue.RewardAmount, statue.RequiredKill?.Number), Is.EqualTo((70, (short?)131)));

        rows = (await operations.LoadRewardsAsync(default).ConfigureAwait(false)).Rewards.Where(row => row.RewardId != ((HNMO.Persistence.IIdentifiable)gate).Id).ToList();
        await operations.SaveRewardsForDefinitionAsync(definitionId, rows, default).ConfigureAwait(false);
        Assert.That(definition.Rewards, Has.Count.EqualTo(2).And.No.Member(gate));
        Assert.That(statue.RequiredKill?.Number, Is.EqualTo(131));
    }

    /// <summary>Verifies Vietnamese localization renders properly.</summary>
    [Test]
    public void RendersVietnameseLabels()
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
        var cut = this._context.Render<VaultChaosRewards>();
        cut.WaitForAssertion(() => Assert.That(cut.Find("h1").TextContent, Is.EqualTo("Tỉ lệ Chaos, Nhiều rương & Thưởng sự kiện")), LoadTimeout);
    }

    /// <summary>Verifies drop-group options render only the active language without raw localization metadata.</summary>
    [Test]
    public async Task DropGroupOptionsStripRawLocalizationMetadataAsync()
    {
        using (var setup = this._provider.CreateNewContext())
        {
            var group = setup.CreateNew<DropItemGroup>();
            group.Description = new LocalizedString("Ancient Chaos Reward||de=Uralte Chaos-Belohnung||vi=Phần thưởng Chaos||@src=DropGroupDescriptions/Test||@stamp=abc123");
            this._config.DropItemGroups.Add(group);
            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        var cutEn = this._context.Render<VaultChaosRewards>();
        cutEn.WaitForAssertion(() => Assert.That(cutEn.Markup, Contains.Substring("Ancient Chaos Reward")), LoadTimeout);
        Assert.That(cutEn.Markup, Does.Not.Contain("||de="));
        Assert.That(cutEn.Markup, Does.Not.Contain("@stamp="));
        Assert.That(cutEn.Markup, Does.Not.Contain("@src="));

        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
        var cutVi = this._context.Render<VaultChaosRewards>();
        cutVi.WaitForAssertion(() => Assert.That(cutVi.Markup, Contains.Substring("Phần thưởng Chaos")), LoadTimeout);
        Assert.That(cutVi.Markup, Does.Not.Contain("||de="));
        Assert.That(cutVi.Markup, Does.Not.Contain("@stamp="));
    }

    /// <summary>Verifies saving rewards preserves rows added concurrently by another page.</summary>
    [Test]
    public async Task SaveRewardsForDefinitionAsync_PreservesRewardsAddedConcurrentlyByAnotherPageAsync()
    {
        var source = this._context.Services.GetRequiredService<IDataSource<GameConfiguration>>();
        var operations = this._context.Services.GetRequiredService<EventRewardsOperations>();
        var definitionId = ((HNMO.Persistence.IIdentifiable)this._config.MiniGameDefinitions.First()).Id;

        var pageARows = (await operations.LoadRewardsAsync(default).ConfigureAwait(false)).Rewards
            .Where(r => r.MiniGameDefinitionId == definitionId)
            .ToList();
        var knownIds = pageARows.Select(r => r.RewardId).ToHashSet();

        // Simulate another page adding a reward for the same definition before Page A saves.
        var pageBRows = pageARows.Select(r => new MiniGameRewardEntryDto
        {
            RewardId = r.RewardId,
            MiniGameDefinitionId = r.MiniGameDefinitionId,
            RewardType = r.RewardType,
            RewardAmount = r.RewardAmount,
            RequiredSuccess = r.RequiredSuccess,
        }).ToList();
        pageBRows.Add(new MiniGameRewardEntryDto
        {
            MiniGameDefinitionId = definitionId,
            RewardType = MiniGameRewardType.Money,
            RewardAmount = 99999,
            RequiredSuccess = MiniGameSuccessFlags.Winner,
        });
        await operations.SaveRewardsForDefinitionAsync(definitionId, pageBRows, default).ConfigureAwait(false);

        pageARows[0].RewardAmount = 77777;
        await operations.SaveRewardsForDefinitionAsync(definitionId, pageARows, default, knownIds).ConfigureAwait(false);

        var reloaded = (await operations.LoadRewardsAsync(default).ConfigureAwait(false)).Rewards
            .Where(r => r.MiniGameDefinitionId == definitionId)
            .ToList();
        Assert.That(reloaded.Any(r => r.RewardAmount == 77777), Is.True);
        Assert.That(reloaded.Any(r => r.RewardAmount == 99999), Is.True, "Reward added by another page must not be deleted.");
    }

    /// <summary>
    /// Verifies Doppelganger, Imperial Guardian, and Kanturu are excluded from the reward dropdown,
    /// the page points hosts to /timetable, any legacy saved rows trigger an EN/VI warning, and Arena hides the extra-prize hint.
    /// </summary>
    [TestCase("en", "Event & Boss Timetable", "have no effect")]
    [TestCase("vi", "Lịch sự kiện & Boss", "không có tác dụng")]
    public async Task ExcludesDoppelgangerImperialGuardianAndKanturuAndWarnsOnUnusedRowsAsync(
        string language,
        string expectedTimetableLink,
        string expectedWarning)
    {
        using (var setup = this._provider.CreateNewContext())
        {
            foreach (var (type, name) in new[]
                     {
                         (MiniGameType.Doppelganger, "Doppelganger 1"),
                         (MiniGameType.ImperialGuardian, "Imperial Guardian 1"),
                         (MiniGameType.Kanturu, "Kanturu"),
                     })
            {
                var def = setup.CreateNew<MiniGameDefinition>();
                def.Type = type;
                def.GameLevel = 1;
                def.Name = name;
                var unused = setup.CreateNew<MiniGameReward>();
                unused.RewardType = MiniGameRewardType.Money;
                unused.RewardAmount = 10000;
                def.Rewards.Add(unused);
                this._config.MiniGameDefinitions.Add(def);
            }

            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        var cut = this._context.Render<VaultChaosRewards>();
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("#vcr-ev-select option"), Has.Count.EqualTo(1)), LoadTimeout);

        var optionsText = cut.Find("#vcr-ev-select").TextContent;
        Assert.Multiple(() =>
        {
            Assert.That(optionsText, Does.Contain("Blood Castle"));
            Assert.That(optionsText, Does.Not.Contain("Doppelganger"));
            Assert.That(optionsText, Does.Not.Contain("Imperial Guardian"));
            Assert.That(optionsText, Does.Not.Contain("Kanturu"));
            Assert.That(cut.Find("#vcr-extra-prize-link a").GetAttribute("href"), Is.EqualTo("timetable"));
            Assert.That(cut.Find("#vcr-extra-prize-link").TextContent, Does.Contain(expectedTimetableLink));
            Assert.That(cut.Find("#vcr-unused-rewards-note").TextContent, Does.Contain(expectedWarning));
        });

        ArenaRules.ActiveForTests.Value = true;
        try
        {
            var arenaCut = this._context.Render<VaultChaosRewards>();
            arenaCut.WaitForAssertion(() => Assert.That(arenaCut.FindAll("#vcr-ev-select"), Has.Count.EqualTo(1)), LoadTimeout);
            Assert.Multiple(() =>
            {
                Assert.That(arenaCut.FindAll("#vcr-extra-prize-link"), Is.Empty);
                var note = arenaCut.Find("#vcr-unused-rewards-note").TextContent;
                Assert.That(note, Does.Contain(expectedWarning));
                Assert.That(note, Does.Not.Contain("Timetable"));
                Assert.That(note, Does.Not.Contain("Lịch sự kiện"));
                Assert.That(note, Does.Not.Contain("extra gifts"));
                Assert.That(note, Does.Not.Contain("Quà tặng thêm"));
            });
        }
        finally
        {
            ArenaRules.ActiveForTests.Value = null;
        }
    }

    /// <summary>
    /// Verifies Experience rows render a strictly empty picture span (so desktop and phone CSS :empty matches identically)
    /// while Money rows still include their coin picture, and the rewards EventCard carries the <c>event-card</c> class.
    /// </summary>
    [Test]
    public async Task ExperienceRowPictureIsEmptyElement_AndRewardsCardUsesEventCardClassAsync()
    {
        using (var setup = this._provider.CreateNewContext())
        {
            var bc = this._config.MiniGameDefinitions.Single(d => d.Type == MiniGameType.BloodCastle);
            var exp = setup.CreateNew<MiniGameReward>();
            exp.RewardType = MiniGameRewardType.Experience;
            exp.RewardAmount = 6000;
            exp.Rank = 1;
            bc.Rewards.Add(exp);
            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        var cut = this._context.Render<VaultChaosRewards>();
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("#vcr-rewards-list .vcr-reward"), Has.Count.EqualTo(2)), LoadTimeout);

        var cardClasses = cut.Find("#vcr-rewards").GetAttribute("class") ?? string.Empty;
        var rows = cut.FindAll("#vcr-rewards-list .vcr-reward");
        var moneyRow = rows.Single(r => r.QuerySelector(".edit-row__head")?.TextContent.Contains("Zen", StringComparison.Ordinal) == true);
        var expRow = rows.Single(r => r.QuerySelector(".edit-row__head")?.TextContent.Contains("EXP", StringComparison.Ordinal) == true);

        Assert.Multiple(() =>
        {
            Assert.That(cardClasses, Does.Contain("event-card"));
            Assert.That(moneyRow.QuerySelector(".edit-row__picture")?.InnerHtml.Trim(), Is.Not.Empty);
            Assert.That(expRow.QuerySelector(".edit-row__picture")?.InnerHtml, Is.EqualTo(string.Empty));
        });
    }

    /// <summary>An out-of-range Chaos multiplier is rejected by validation and not saved.</summary>
    [Test]
    public void InvalidChaosMultiplierIsNotSaved()
    {
        var invalid = JsonSerializer.Serialize(new ChaosRatesConfiguration { Enabled = true, ServerWideMultiplier = 99 });
        this._chaosPlugin.CustomConfiguration = invalid;

        var cut = this._context.Render<VaultChaosRewards>();
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("#vcr-chaos-save"), Has.Count.EqualTo(1)), LoadTimeout);

        cut.Find("#vcr-chaos-save").Click();

        Assert.That(this._chaosPlugin.CustomConfiguration, Is.EqualTo(invalid));
    }

    private static string IdOf(MiniGameDefinition definition) => ((HNMO.Persistence.IIdentifiable)definition).Id.ToString();

    private static string Again<T>(PlugInConfiguration plugIn) => JsonSerializer.Serialize(JsonSerializer.Deserialize<T>(plugIn.CustomConfiguration ?? "{}"));
}
