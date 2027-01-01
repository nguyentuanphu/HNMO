// <copyright file="CharacterToolsLevelTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Globalization;
using System.IO;
using System.Threading;
using Bunit;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns.ActivityLog;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.Persistence.Initialization.CharacterClasses;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.Tests.AdminAuth;
using HNMO.Web.Tests.Mcp;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>
/// Levels, classes and the points for added levels in Character Tools, with the real classes of the realms. Arena uses those of Season 6.3.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class CharacterToolsLevelTests
{
    private readonly Dictionary<string, (InMemoryPersistenceContextProvider Provider, GameConfiguration Game)> _realms = [];
    private CultureInfo _previousUiCulture = null!;
    private DirectoryInfo _folder = null!;
    private Character _character = null!;
    private CharacterToolsOperations _operations = null!;
    private GameConfiguration _game = null!;

    private string ActivityFile => Path.Combine(this._folder.FullName, "activity.json");

    /// <summary>Uses English texts and an own activity log.</summary>
    [SetUp]
    public void SetUp()
    {
        this._previousUiCulture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        this._folder = Directory.CreateTempSubdirectory("hnmo-character-tools-");
    }

    /// <summary>Puts everything back.</summary>
    [TearDown]
    public void TearDown()
    {
        CultureInfo.CurrentUICulture = this._previousUiCulture;
        this._folder.Delete(true);
    }

    /// <summary>A Dark Knight of level 3 gets level 50 with master level 0 sent along: experience and points match the new level.</summary>
    /// <param name="realm">The realm.</param>
    /// <returns>The task.</returns>
    [TestCase("S6")]
    [TestCase("S9")]
    [TestCase("Classic")]
    public async Task ALevelIsSavedWithoutAMasterClassAsync(string realm)
    {
        await this.CreateAsync(realm, CharacterClassNumber.DarkKnight, 3).ConfigureAwait(false);
        await this.SaveAsync(new() { Level = 50, MasterLevel = 0, Leadership = 0 }).ConfigureAwait(false);

        Assert.That(this.Stat(Stats.Level), Is.EqualTo(50));
        Assert.That(this._character.Experience, Is.EqualTo(GameContext.BuildExperienceTable(this._game.ExperienceFormula, this._game.MaximumLevel)[50]).And.GreaterThan(0));
        Assert.That(this._character.LevelUpPoints, Is.EqualTo(7 + (47 * 5)));
        Assert.That(this._character.MasterLevelUpPoints, Is.Zero);
        var log = ActivityLogStore.Open(this.ActivityFile).Query(new ActivityLogQuery { Kind = ActivityKind.Administration, MaxResults = 5 });
        Assert.That(log.Single().Details, Does.Contain("L:3->50").And.Contain("Points:+235").And.Not.Contain("MasterPoints"));
    }

    /// <summary>The class is changed first, so its master level can be set in the same save, up to the end of the table.</summary>
    /// <param name="realm">The realm.</param>
    /// <returns>The task.</returns>
    [TestCase("S6")]
    [TestCase("S9")]
    public async Task ClassAndMasterLevelAreSavedTogetherAsync(string realm)
    {
        await this.CreateAsync(realm, CharacterClassNumber.DarkKnight, 3).ConfigureAwait(false);
        var master = this.Class(CharacterClassNumber.BladeMaster);
        await this.SaveAsync(new() { Level = 400, MasterLevel = 10, CharacterClassId = master.GetId() }).ConfigureAwait(false);

        var table = GameContext.BuildMasterExperienceTable(this._game.MasterExperienceFormula, this._game.MaximumMasterLevel);
        Assert.Multiple(() =>
        {
            Assert.That(this._character.CharacterClass, Is.SameAs(master));
            Assert.That(this._character.Attributes.Count(a => a.Definition?.Id == Stats.MasterLevel.Id), Is.EqualTo(1));
            Assert.That(this._character.Attributes.Select(a => a.Definition!.Id), Is.Unique.And.SupersetOf(master.StatAttributes.Select(a => a.Attribute!.Id)));
            Assert.That((this.Stat(Stats.Level), this.Stat(Stats.MasterLevel)), Is.EqualTo((400, 10)));
            Assert.That(this._character.MasterExperience, Is.EqualTo(table[10]));
            Assert.That((this._character.LevelUpPoints, this._character.MasterLevelUpPoints), Is.EqualTo((7 + (397 * 5) + (400 - 220), 10)));
        });

        await this.SaveAsync(new() { MasterLevel = 1, CharacterClassId = master.GetId() }).ConfigureAwait(false);
        Assert.That((this._character.MasterExperience, this._character.MasterLevelUpPoints), Is.EqualTo((table[1], 10)));
        await this.SaveAsync(new() { MasterLevel = this._game.MaximumMasterLevel }).ConfigureAwait(false);
        Assert.That(this._character.MasterExperience, Is.EqualTo(table[this._game.MaximumMasterLevel]));
    }

    /// <summary>A quest which raises the points per level counts, as in the game.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task QuestBonusCountsAsync()
    {
        await this.CreateAsync("S6", CharacterClassNumber.DarkKnight, 220).ConfigureAwait(false);
        this._character.Attributes.Single(a => a.Definition?.Id == Stats.PointsPerLevelUp.Id).Value++;
        await this.SaveAsync(new() { Level = 230 }).ConfigureAwait(false);
        Assert.That(this._character.LevelUpPoints, Is.EqualTo(7 + 60));
    }

    /// <summary>Without the tick no points are given; a lowered level takes none away; without a new level the experience stays.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PointsAndExperienceOnlyFollowTheLevelAsync()
    {
        await this.CreateAsync("S6", CharacterClassNumber.DarkKnight, 3).ConfigureAwait(false);
        this._character.Experience = 12345;
        await this.SaveAsync(new() { Level = 3, Strength = 99 }).ConfigureAwait(false);
        Assert.That((this.Stat(Stats.BaseStrength), this._character.Experience, this._character.LevelUpPoints), Is.EqualTo((99, 12345L, 7)));

        await this.SaveAsync(new() { Level = 50, GivePointsForAddedLevels = false }).ConfigureAwait(false);
        Assert.That((this.Stat(Stats.Level), this._character.LevelUpPoints), Is.EqualTo((50, 7)));

        await this.SaveAsync(new() { Level = 10 }).ConfigureAwait(false);
        Assert.That((this.Stat(Stats.Level), this._character.LevelUpPoints), Is.EqualTo((10, 7)));
        Assert.That(this._character.Experience, Is.EqualTo(GameContext.BuildExperienceTable(this._game.ExperienceFormula, this._game.MaximumLevel)[10]));
        await this.SaveAsync(new() { Level = 1 }).ConfigureAwait(false);
        Assert.That(this._character.Experience, Is.Zero);
    }

    /// <summary>A value the class can't have or which is out of range is refused with the name of its field, and nothing at all is changed.</summary>
    /// <param name="realm">The realm.</param>
    /// <param name="language">The language.</param>
    /// <param name="field">The field.</param>
    /// <param name="value">The value.</param>
    /// <param name="message">The message.</param>
    /// <returns>The task.</returns>
    [TestCase("S6", "en", "MasterLevel", 5, "Master can't be set: the class Dark Knight doesn't have it. Nothing was saved.")]
    [TestCase("S6", "vi", "MasterLevel", 5, "Không thể đặt Cấp Master: lớp ")]
    [TestCase("Classic", "en", "MasterLevel", 5, "Master can't be set: the class Dark Knight doesn't have it.")]
    [TestCase("S9", "en", "Leadership", 5, "CMD can't be set: the class Dark Knight doesn't have it.")]
    [TestCase("S6", "vi", "Leadership", 5, "Không thể đặt CMD: lớp ")]
    [TestCase("S6", "en", "Level", 401, "Level must be between 1 and 400. Nothing was saved.")]
    [TestCase("S6", "vi", "Level", 0, "Cấp phải từ 1 đến 400. Chưa lưu gì cả.")]
    [TestCase("S6", "en", "Resets", -1, "Resets must be between 0 and ")]
    [TestCase("S6", "vi", "Resets", -1, "Số lần reset phải từ 0 đến ")]
    [TestCase("S6", "en", "Strength", 40000, "STR must be between 0 and 32,767.")]
    [TestCase("S6", "en", "Zen", -1, "Zen must be between 0 and ")]
    public async Task RefusedValuesChangeNothingAsync(string realm, string language, string field, int value, string message)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        await this.CreateAsync(realm, CharacterClassNumber.DarkKnight, 3).ConfigureAwait(false);
        var request = new CharacterEditRequest { Level = 50, Agility = 77, Zen = 555, CharacterClassId = this._character.CharacterClass!.GetId() };
        typeof(CharacterEditRequest).GetProperty(field)!.SetValue(request, value);

        var error = Assert.ThrowsAsync<AdminOperationException>(async () => await this.SaveAsync(request).ConfigureAwait(false));
        Assert.That(error!.Message, Does.StartWith(message));
        Assert.That((this.Stat(Stats.Level), this.Stat(Stats.BaseAgility), this._character.Inventory!.Money, this._character.LevelUpPoints), Is.EqualTo((3, 20, 1000, 7)));
    }

    /// <summary>Master and Leadership are shown for the classes which have them, at once after choosing one; hidden fields aren't sent.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ThePageShowsTheFieldsOfTheClassAsync()
    {
        await this.CreateAsync("S6", CharacterClassNumber.DarkKnight, 3).ConfigureAwait(false);
        await using var ui = new BunitContext();
        ui.AddAdministratorAuthorization();
        ui.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
        ui.Services.AddSingleton(this._operations);
        var cut = ui.Render<CharacterTools>();
        cut.WaitForElement("#charToolsLookupName").Change(this._character.Name);
        cut.FindAll("button").First(b => b.TextContent.Contains("Load character", StringComparison.Ordinal)).Click();
        cut.WaitForElement("#editLevel");
        (int Master, int Leadership) Shown() => (cut.FindAll("#editMasterLevel").Count, cut.FindAll("#editCmd").Count);
        void Choose(CharacterClassNumber number) => cut.Find("#editClass").Change(this.Class(number).GetId().ToString());

        Assert.That(Shown(), Is.EqualTo((0, 0)));
        Choose(CharacterClassNumber.LordEmperor);
        Assert.That(Shown(), Is.EqualTo((1, 1)));
        cut.Find("#editMasterLevel").Change("9");
        cut.Find("#editCmd").Change("99");
        Choose(CharacterClassNumber.DarkLord);
        Assert.That(Shown(), Is.EqualTo((0, 1)));
        Choose(CharacterClassNumber.DarkKnight);
        Assert.That(Shown(), Is.EqualTo((0, 0)));

        Assert.That(cut.Find("#editGivePoints").HasAttribute("checked"), Is.True);
        Assert.That(cut.Markup, Does.Contain("Give the points for the added levels").And.Contain("Lowering a level takes no points away."));
        cut.Find("#editLevel").Change("50");
        cut.Find("#editReason").Change("Owner's case");
        cut.FindAll("button").First(b => b.TextContent.Contains("Save offline changes", StringComparison.Ordinal)).Click();
        cut.WaitForElement(".alert-success");
        Assert.That((this.Stat(Stats.Level), this._character.LevelUpPoints), Is.EqualTo((50, 7 + 235)));
        Assert.That(this._character.Attributes.Any(a => a.Definition?.Id == Stats.MasterLevel.Id || a.Definition?.Id == Stats.BaseLeadership.Id), Is.False);
    }

    /// <summary>N80: Changing to Muse Elf at level 220 grants Infinity Arrow (77), GainHeroStatusQuestCompleted, +1 point/level, and EN/VI result text.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ClassChange_MuseElfAt220_GrantsInfinityArrowAndHeroStatusAsync()
    {
        await this.CreateAsync("S6", CharacterClassNumber.FairyElf, 220).ConfigureAwait(false);
        var pointsBefore = this.Stat(Stats.PointsPerLevelUp);

        var res = await this._operations.EditOfflineCharacterAsync(
            this._character.Name,
            new CharacterEditRequest
            {
                Level = 220,
                CharacterClassId = this.Class(CharacterClassNumber.MuseElf).GetId(),
                Reason = "N80 MuseElf 220",
            },
            CancellationToken.None).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(this._character.LearnedSkills.Any(s => s.Skill?.Number == 77), Is.True);
            Assert.That(this.Stat(Stats.GainHeroStatusQuestCompleted), Is.EqualTo(1));
            Assert.That(this.Stat(Stats.PointsPerLevelUp), Is.EqualTo(pointsBefore + 1));
            Assert.That(res["classQuestRewardsEn"]?.GetValue<string>(), Does.Contain("Infinity Arrow").And.Contain("Gain Hero Status"));
            Assert.That(res["classQuestRewardsVi"]?.GetValue<string>(), Does.Contain("Infinity Arrow").And.Contain("Gain Hero Status"));
        });
    }

    /// <summary>N80: Changing to High Elf at level 220+ traces Muse Elf ancestor quest and grants Infinity Arrow and Gain Hero Status.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ClassChange_HighElfAt220_GrantsInfinityArrowAndHeroStatusAsync()
    {
        await this.CreateAsync("S6", CharacterClassNumber.FairyElf, 250).ConfigureAwait(false);

        var res = await this._operations.EditOfflineCharacterAsync(
            this._character.Name,
            new CharacterEditRequest
            {
                Level = 250,
                CharacterClassId = this.Class(CharacterClassNumber.HighElf).GetId(),
                Reason = "N80 HighElf 250",
            },
            CancellationToken.None).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(this._character.LearnedSkills.Any(s => s.Skill?.Number == 77), Is.True);
            Assert.That(this.Stat(Stats.GainHeroStatusQuestCompleted), Is.EqualTo(1));
            Assert.That(res["classQuestRewardsEn"]?.GetValue<string>(), Does.Contain("Infinity Arrow"));
        });
    }

    /// <summary>N80: Changing to Muse Elf at level 219 grants no Gain Hero Status rewards.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ClassChange_MuseElfAt219_GrantsNothingAsync()
    {
        await this.CreateAsync("S6", CharacterClassNumber.FairyElf, 219).ConfigureAwait(false);
        var pointsBefore = this.Stat(Stats.PointsPerLevelUp);

        var res = await this._operations.EditOfflineCharacterAsync(
            this._character.Name,
            new CharacterEditRequest
            {
                Level = 219,
                CharacterClassId = this.Class(CharacterClassNumber.MuseElf).GetId(),
                Reason = "N80 MuseElf 219",
            },
            CancellationToken.None).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(this._character.LearnedSkills.Any(s => s.Skill?.Number == 77), Is.False);
            Assert.That(this.Stat(Stats.PointsPerLevelUp), Is.EqualTo(pointsBefore));
            Assert.That(res["classQuestRewardsEn"]?.GetValue<string>(), Is.Empty);
        });
    }

    /// <summary>N80: Already-changed character with skill missing gets it via GiveClassQuestRewards tick; skill already present is never duplicated.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task GiveClassQuestRewards_AlreadyChanged_GrantsMissingOnceAndSkipsExistingAsync()
    {
        await this.CreateAsync("S6", CharacterClassNumber.MuseElf, 220).ConfigureAwait(false);
        var pointsBefore = this.Stat(Stats.PointsPerLevelUp);

        // First call with GiveClassQuestRewards = true grants missing rewards.
        await this._operations.EditOfflineCharacterAsync(
            this._character.Name,
            new CharacterEditRequest
            {
                Level = 220,
                CharacterClassId = this.Class(CharacterClassNumber.MuseElf).GetId(),
                GiveClassQuestRewards = true,
                Reason = "N80 backfill missing",
            },
            CancellationToken.None).ConfigureAwait(false);

        // Second call with skill already present does not duplicate or double-grant PointsPerLevelUp.
        var res2 = await this._operations.EditOfflineCharacterAsync(
            this._character.Name,
            new CharacterEditRequest
            {
                Level = 220,
                CharacterClassId = this.Class(CharacterClassNumber.MuseElf).GetId(),
                GiveClassQuestRewards = true,
                Reason = "N80 idempotent",
            },
            CancellationToken.None).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(this._character.LearnedSkills.Count(s => s.Skill?.Number == 77), Is.EqualTo(1));
            Assert.That(this.Stat(Stats.PointsPerLevelUp), Is.EqualTo(pointsBefore + 1));
            Assert.That(res2["classQuestRewardsEn"]?.GetValue<string>(), Is.Empty);
        });
    }

    /// <summary>N80: Muse Elf at 250 gets +(250-220) points, quest marked finished (not offered again), and already-completed quest gets nothing more.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ClassChange_MuseElf_AtLevel250_CompensatesPoints_MarksQuestFinished_AndNormalCompletionGetsNothingMoreAsync()
    {
        await this.CreateAsync("S6", CharacterClassNumber.FairyElf, 250).ConfigureAwait(false);
        var pointsBefore = this.Stat(Stats.PointsPerLevelUp);
        var levelUpBefore = this._character.LevelUpPoints;

        var res = await this._operations.EditOfflineCharacterAsync(
            this._character.Name,
            new CharacterEditRequest
            {
                Level = 250,
                CharacterClassId = this.Class(CharacterClassNumber.MuseElf).GetId(),
                Reason = "N80 level 250",
            },
            CancellationToken.None).ConfigureAwait(false);

        var group0State = this._character.QuestStates.Single(s => s.Group == 0);
        Assert.Multiple(() =>
        {
            Assert.That(this._character.LearnedSkills.Any(s => s.Skill?.Number == 77), Is.True);
            Assert.That(this.Stat(Stats.PointsPerLevelUp), Is.EqualTo(pointsBefore + 1));
            Assert.That(this._character.LevelUpPoints, Is.EqualTo(levelUpBefore + (250 - 220)));
            Assert.That(group0State.LastFinishedQuest, Is.Not.Null);
            Assert.That(group0State.ActiveQuest, Is.Null);
            Assert.That(res["classQuestRewardsEn"]?.GetValue<string>(), Does.Contain("Infinity Arrow"));
        });

        // Running again with GiveClassQuestRewards on an already-completed character grants nothing more.
        var resAgain = await this._operations.EditOfflineCharacterAsync(
            this._character.Name,
            new CharacterEditRequest
            {
                Level = 250,
                GiveClassQuestRewards = true,
                Reason = "N80 already completed",
            },
            CancellationToken.None).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(this.Stat(Stats.PointsPerLevelUp), Is.EqualTo(pointsBefore + 1));
            Assert.That(this._character.LevelUpPoints, Is.EqualTo(levelUpBefore + (250 - 220)));
            Assert.That(resAgain["classQuestRewardsEn"]?.GetValue<string>(), Is.Empty);
        });
    }

    /// <summary>N80: Classic 0.97d has no Infinity Arrow / Marlon quest rewards, so nothing is granted.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ClassChange_Classic097d_GrantsNothingAsync()
    {
        await this.CreateAsync("Classic", CharacterClassNumber.FairyElf, 220).ConfigureAwait(false);
        var pointsBefore = this.Stat(Stats.PointsPerLevelUp);

        var res = await this._operations.EditOfflineCharacterAsync(
            this._character.Name,
            new CharacterEditRequest
            {
                Level = 220,
                CharacterClassId = this.Class(CharacterClassNumber.MuseElf).GetId(),
                GiveClassQuestRewards = true,
                Reason = "N80 Classic",
            },
            CancellationToken.None).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(this._character.LearnedSkills.Any(s => s.Skill?.Number == 77), Is.False);
            Assert.That(this.Stat(Stats.PointsPerLevelUp), Is.EqualTo(pointsBefore));
            Assert.That(res["classQuestRewardsEn"]?.GetValue<string>(), Is.Empty);
        });
    }

    private CharacterClass Class(CharacterClassNumber number) => this._game.CharacterClasses.Single(c => c.Number == (byte)number);

    private int Stat(AttributeDefinition stat) => (int)this._character.Attributes.Single(a => a.Definition?.Id == stat.Id).Value;

    private async Task SaveAsync(CharacterEditRequest request)
    {
        request.Reason = "Test of the levels";
        await this._operations.EditOfflineCharacterAsync(this._character.Name, request, CancellationToken.None).ConfigureAwait(false);
    }

    private async Task CreateAsync(string realm, CharacterClassNumber number, int level)
    {
        if (!this._realms.TryGetValue(realm, out var data))
        {
            data.Provider = new InMemoryPersistenceContextProvider();
            if (realm == "Classic")
            {
                await new HNMO.Persistence.Initialization.Version097d.DataInitialization(data.Provider, NullLoggerFactory.Instance).CreateInitialDataAsync(1, false).ConfigureAwait(false);
            }
            else
            {
                await new HNMO.Persistence.Initialization.VersionSeasonSix.DataInitialization(data.Provider, NullLoggerFactory.Instance).CreateInitialDataAsync(1, false).ConfigureAwait(false);
            }

            using var setup = data.Provider.CreateNewConfigurationContext();
            data.Game = (await setup.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();
            if (realm == "S9")
            {
                // Season 9 has the same classes; its data update raises the maximum.
                data.Game.MaximumMasterLevel = 330;
            }

            this._realms.Add(realm, data);
        }

        this._game = data.Game;
        using var context = data.Provider.CreateNewPlayerContext(data.Game);
        var account = context.CreateNew<Account>();
        account.LoginName = Guid.NewGuid().ToString("N")[..10];
        account.State = AccountState.Normal;
        this._character = context.CreateNew<Character>();
        this._character.Name = account.LoginName;
        this._character.CharacterClass = this.Class(number);
        this._character.CurrentMap = this._character.CharacterClass.HomeMap;
        this._character.LevelUpPoints = 7;
        this._character.Inventory = context.CreateNew<ItemStorage>();
        this._character.Inventory.Money = 1000;
        foreach (var stat in this._character.CharacterClass.StatAttributes)
        {
            this._character.Attributes.Add(context.CreateNew<StatAttribute>(stat.Attribute!, stat.Attribute!.Id == Stats.Level.Id ? level : stat.BaseValue));
        }

        account.Characters.Add(this._character);
        await context.SaveChangesAsync().ConfigureAwait(false);

        var source = new Mock<IDataSource<GameConfiguration>>();
        source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(data.Game);
        var login = new Mock<ILoginServer>();
        login.Setup(s => s.GetSnapshotAsync()).ReturnsAsync(new Dictionary<string, byte>());
        login.Setup(s => s.TryReserveAccountAsync(It.IsAny<string>(), It.IsAny<int>())).ReturnsAsync(true);
        this._operations = new CharacterToolsOperations(data.Provider, source.Object, login.Object, Mock.Of<IServerProvider>(), AdminOperationTestServices.CreateExecutor(), new AdminWriteSettings { ReadOnly = false })
        {
            ActivityLogFileName = this.ActivityFile,
        };
    }
}
