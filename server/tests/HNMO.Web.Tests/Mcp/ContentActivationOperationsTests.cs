// <copyright file="ContentActivationOperationsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Mcp;

using System.Threading;
using Moq;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Configuration.Quests;
using HNMO.GameLogic.PlugIns.GameplayRules;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.Operations;

/// <summary>
/// Tests the <see cref="ContentActivationOperations"/>, which the panel and the agents share.
/// </summary>
[TestFixture]
public sealed class ContentActivationOperationsTests
{
    private InMemoryPersistenceContextProvider _persistence = null!;
    private GameConfiguration _config = null!;
    private InMemoryAdminAuditRepository _audit = null!;
    private GameMapDefinition _lorencia = null!;
    private GameMapDefinition _karutan = null!;
    private ItemDefinition _unknownItem = null!;
    private MonsterDefinition _monster = null!;

    /// <summary>
    /// Creates a configuration with content of different versions.
    /// </summary>
    [SetUp]
    public async Task SetUpAsync()
    {
        this._persistence = new InMemoryPersistenceContextProvider();
        using var context = this._persistence.CreateNewContext();
        this._config = context.CreateNew<GameConfiguration>();
        this._lorencia = this.AddMap(context, 0, "Lorencia", GameVersion.Version029);
        this._lorencia.IsActive = false;
        this._karutan = this.AddMap(context, 80, "Karutan 1", GameVersion.Season6Episode1);
        this._unknownItem = context.CreateNew<ItemDefinition>();
        this._unknownItem.Group = 14;
        this._unknownItem.Number = 200;
        this._unknownItem.Name = "Unknown item";
        this._config.Items.Add(this._unknownItem);
        this._monster = context.CreateNew<MonsterDefinition>();
        this._monster.Number = 459;
        this._monster.Designation = "Selupan";
        this._monster.IntroducedIn = GameVersion.Season4Episode1;
        this._config.Monsters.Add(this._monster);
        await context.SaveChangesAsync().ConfigureAwait(false);
        this._audit = new InMemoryAdminAuditRepository();
    }

    /// <summary>
    /// A preview changes nothing; the confirmed apply activates the content up to the version,
    /// deactivates the later content, keeps content of an unknown version and is audited.
    /// </summary>
    [Test]
    public async Task RestrictToGameVersionPreviewsAndAppliesAsync()
    {
        var operations = this.CreateOperations();

        var preview = await operations.RestrictToGameVersionAsync(GameVersion.Season2, false, null, default).ConfigureAwait(false);

        Assert.That(preview["affectedObjects"]!.GetValue<int>(), Is.EqualTo(3));
        Assert.That(preview["change"]!["activated"]!.GetValue<int>(), Is.EqualTo(1));
        Assert.That(preview["change"]!["deactivated"]!.GetValue<int>(), Is.EqualTo(2));
        Assert.That(preview["change"]!["types"]!["Maps"]!["deactivate"]!.AsArray().Select(k => k!.GetValue<string>()), Is.EquivalentTo(new[] { "80" }));
        Assert.That(this._lorencia.IsActive, Is.False);
        Assert.That(this._karutan.IsActive, Is.True);
        Assert.That((await this._audit.ReadAsync(0, 100).ConfigureAwait(false)).Total, Is.Zero);

        await operations.RestrictToGameVersionAsync(GameVersion.Season2, true, preview["confirmationToken"]!.GetValue<string>(), default).ConfigureAwait(false);

        Assert.That(this._lorencia.IsActive, Is.True);
        Assert.That(this._karutan.IsActive, Is.False);
        Assert.That(this._monster.IsActive, Is.False);
        Assert.That(this._unknownItem.IsActive, Is.True);
        var entry = (await this._audit.ReadAsync(0, 100).ConfigureAwait(false)).Items.Single();
        Assert.That(entry.Operation, Is.EqualTo("content_restrict_to_version"));
        Assert.That(entry.Outcome, Is.EqualTo("Succeeded"));
        Assert.That(entry.ArgumentsJson, Does.Contain("Season2"));
    }

    /// <summary>
    /// Explicit entries can be activated and deactivated, including content of an unknown version.
    /// </summary>
    [Test]
    public async Task SetActiveChangesExplicitEntriesAsync()
    {
        var operations = this.CreateOperations();
        Guid[] deactivate = [this._unknownItem.GetId(), this._karutan.GetId()];
        Guid[] activate = [this._lorencia.GetId()];

        var preview = await operations.SetActiveAsync(activate, deactivate, false, null, default).ConfigureAwait(false);
        await operations.SetActiveAsync(activate, deactivate, true, preview["confirmationToken"]!.GetValue<string>(), default).ConfigureAwait(false);

        Assert.That(this._lorencia.IsActive, Is.True);
        Assert.That(this._karutan.IsActive, Is.False);
        Assert.That(this._unknownItem.IsActive, Is.False);
        Assert.That(this._monster.IsActive, Is.True);
        Assert.That((await this._audit.ReadAsync(0, 100).ConfigureAwait(false)).Items.Single().Operation, Is.EqualTo("content_set_active"));
    }

    /// <summary>
    /// A confirmation doesn't apply when the state changed since the preview, or with other arguments.
    /// </summary>
    /// <param name="changeArguments">If set to <c>true</c>, the arguments are changed; otherwise the state.</param>
    [TestCase(true)]
    [TestCase(false)]
    public async Task ChangedStateOrArgumentsRefuseApplyAsync(bool changeArguments)
    {
        var operations = this.CreateOperations();
        var preview = await operations.RestrictToGameVersionAsync(GameVersion.Season2, false, null, default).ConfigureAwait(false);
        var token = preview["confirmationToken"]!.GetValue<string>();
        if (!changeArguments)
        {
            this._monster.IsActive = false;
        }

        var target = changeArguments ? GameVersion.Season1 : GameVersion.Season2;
        Assert.ThrowsAsync<AdminOperationException>(async () => await operations.RestrictToGameVersionAsync(target, true, token, default).ConfigureAwait(false));

        Assert.That(this._karutan.IsActive, Is.True);
        Assert.That((await this._audit.ReadAsync(0, 100).ConfigureAwait(false)).Total, Is.Zero);
    }

    /// <summary>
    /// Invalid identifiers and versions are rejected.
    /// </summary>
    [Test]
    public void RejectsInvalidInput()
    {
        var operations = this.CreateOperations();
        var map = this._karutan.GetId();

        Assert.That(Assert.ThrowsAsync<AdminOperationException>(async () => await operations.SetActiveAsync([map], [map], false, null, default).ConfigureAwait(false))!.Kind, Is.EqualTo(AdminOperationErrorKind.InvalidInput));
        Assert.That(Assert.ThrowsAsync<AdminOperationException>(async () => await operations.SetActiveAsync([], null, false, null, default).ConfigureAwait(false))!.Kind, Is.EqualTo(AdminOperationErrorKind.InvalidInput));
        Assert.That(Assert.ThrowsAsync<AdminOperationException>(async () => await operations.SetActiveAsync([this._config.GetId()], null, false, null, default).ConfigureAwait(false))!.Kind, Is.EqualTo(AdminOperationErrorKind.InvalidInput));
        Assert.That(Assert.ThrowsAsync<AdminOperationException>(async () => await operations.RestrictToGameVersionAsync(GameVersion.Unknown, false, null, default).ConfigureAwait(false))!.Kind, Is.EqualTo(AdminOperationErrorKind.InvalidInput));
    }

    /// <summary>
    /// A viewer may list the content, but not change it.
    /// </summary>
    [Test]
    public async Task ViewerCanOnlyListAsync()
    {
        var operations = this.CreateOperations(AdminRoles.Viewer);

        var list = await operations.ListAsync(ContentActivationType.Maps, isActive: true, string.Empty, 0, 10, default).ConfigureAwait(false);

        Assert.That(list["total"]!.GetValue<int>(), Is.EqualTo(1));
        Assert.That(list["items"]!.AsArray().Single()!["name"]!.GetValue<string>(), Is.EqualTo("Karutan 1"));
        Assert.That(list["items"]!.AsArray().Single()!["introducedIn"]!.GetValue<string>(), Is.EqualTo(nameof(GameVersion.Season6Episode1)));
        Assert.That(Assert.ThrowsAsync<AdminOperationException>(async () => await operations.RestrictToGameVersionAsync(GameVersion.Season2, false, null, default).ConfigureAwait(false))!.Kind, Is.EqualTo(AdminOperationErrorKind.Forbidden));
    }

    /// <summary>
    /// Skills and quests are switched off by the settings of a plug-in: each quest once for all its classes, passive
    /// skills and skills of the master tree which strengthen another one not at all. The restriction to a version never
    /// changes them.
    /// </summary>
    [Test]
    public async Task SkillsAndQuestsAreSwitchedOffAsync()
    {
        using (var context = this._persistence.CreateNewContext())
        {
            var twister = this.AddSkill(context, 8, "Twister", SkillType.AreaSkillAutomaticHits);
            this.AddSkill(context, 300, "Durability", SkillType.PassiveBoost);
            var stronger = this.AddSkill(context, 400, "Twister Strengthener", SkillType.AreaSkillAutomaticHits);
            stronger.MasterDefinition = context.CreateNew<MasterSkillDefinition>();
            stronger.MasterDefinition.ReplacedSkill = twister;
            foreach (var minimumLevel in new[] { 10, 20 })
            {
                var quest = context.CreateNew<QuestDefinition>();
                quest.Name = "Treasure";
                quest.Group = 3;
                quest.Number = 7;
                quest.MinimumCharacterLevel = minimumLevel;
                this._monster.Quests.Add(quest);
            }

            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        var operations = this.CreateOperations();
        var skills = (await operations.GetEntriesAsync(default).ConfigureAwait(false)).Where(e => e.Type == ContentActivationType.Skills).ToList();
        var quests = (await operations.GetEntriesAsync(default).ConfigureAwait(false)).Where(e => e.Type == ContentActivationType.Quests).ToList();
        Assert.That(skills.Select(s => (s.Key, s.IsActive)), Is.EqualTo(new[] { ("8", true) }));
        Assert.That(quests.Select(q => (q.Key, q.IsActive)), Is.EqualTo(new[] { ("3/7", true) }));

        await ChangeAsync([], [skills[0].Id, quests[0].Id]).ConfigureAwait(false);
        var stored = this._config.PlugInConfigurations.Single(p => p.TypeId == typeof(PlayerRulesPlugIn).GUID);
        var rules = stored.GetConfiguration<PlayerRulesConfiguration>(null)!;
        Assert.That(stored.IsActive, Is.True);
        Assert.That(rules.DisabledSkills, Is.EqualTo(new short[] { 8 }));
        Assert.That(rules.DisabledQuests, Is.EqualTo(new[] { new DisabledQuest(3, 7) }));
        Assert.That(rules.RespawnSeconds, Is.EqualTo(PlayerRulesConfiguration.DefaultRespawnSeconds));

        var restriction = await operations.RestrictToGameVersionAsync(GameVersion.Season6Episode3, false, null, default).ConfigureAwait(false);
        Assert.That(restriction["change"]!["types"]!.AsObject().Select(t => t.Key), Has.None.AnyOf("Skills", "Quests"));

        await ChangeAsync([skills[0].Id], []).ConfigureAwait(false);
        rules = this._config.PlugInConfigurations.Single(p => p.TypeId == typeof(PlayerRulesPlugIn).GUID).GetConfiguration<PlayerRulesConfiguration>(null)!;
        Assert.That(rules.DisabledSkills, Is.Empty);
        Assert.That(rules.DisabledQuests, Has.Count.EqualTo(1));

        async Task ChangeAsync(Guid[] activate, Guid[] deactivate)
        {
            var preview = await operations.SetActiveAsync(activate, deactivate, false, null, default).ConfigureAwait(false);
            await operations.SetActiveAsync(activate, deactivate, true, preview["confirmationToken"]!.GetValue<string>(), default).ConfigureAwait(false);
        }
    }

    /// <summary>The settings which the server's first start stores (objects with an empty "$id", lists as "$values") are readable.</summary>
    [Test]
    public async Task SettingsStoredByTheServersStartAreReadableAsync()
    {
        using (var context = this._persistence.CreateNewContext())
        {
            this.AddSkill(context, 8, "Twister", SkillType.AreaSkillAutomaticHits);
            this.AddSkill(context, 9, "Evil Spirit", SkillType.AreaSkillAutomaticHits);
            var stored = context.CreateNew<PlugInConfiguration>();
            stored.TypeId = typeof(PlayerRulesPlugIn).GUID;
            stored.IsActive = true;
            stored.CustomConfiguration = """{"$id":"","RespawnSeconds":20,"DisabledSkills":{"$id":"","$values":[9]},"DisabledQuests":{"$id":"","$values":[{"$id":"","Group":3,"Number":7}]}}""";
            this._config.PlugInConfigurations.Add(stored);
            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        var operations = this.CreateOperations();
        var skills = (await operations.GetEntriesAsync(default).ConfigureAwait(false)).Where(e => e.Type == ContentActivationType.Skills).ToList();
        Assert.That(skills.Select(s => (s.Key, s.IsActive)), Is.EqualTo(new[] { ("8", true), ("9", false) }));

        var preview = await operations.SetActiveAsync([], [skills[0].Id], false, null, default).ConfigureAwait(false);
        await operations.SetActiveAsync([], [skills[0].Id], true, preview["confirmationToken"]!.GetValue<string>(), default).ConfigureAwait(false);
        var rules = this._config.PlugInConfigurations.Single(p => p.TypeId == typeof(PlayerRulesPlugIn).GUID).GetConfiguration<PlayerRulesConfiguration>(null)!;
        Assert.That(rules.DisabledSkills, Is.EqualTo(new short[] { 9, 8 }));
        Assert.That(rules.DisabledQuests, Is.EqualTo(new[] { new DisabledQuest(3, 7) }));
        Assert.That(rules.RespawnSeconds, Is.EqualTo(20));
    }

    /// <summary>
    /// A change of many entries omits their keys in the diff, so that it still fits into the audit.
    /// </summary>
    [Test]
    public async Task LargeChangeFitsIntoAuditAsync()
    {
        using (var context = this._persistence.CreateNewContext())
        {
            for (short number = 0; number < 2000; number++)
            {
                var item = context.CreateNew<ItemDefinition>();
                item.Group = 7;
                item.Number = number;
                item.Name = $"Item {number}";
                item.IntroducedIn = GameVersion.Season6Episode1;
                this._config.Items.Add(item);
            }

            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        var operations = this.CreateOperations();
        var preview = await operations.RestrictToGameVersionAsync(GameVersion.Version029, false, null, default).ConfigureAwait(false);
        await operations.RestrictToGameVersionAsync(GameVersion.Version029, true, preview["confirmationToken"]!.GetValue<string>(), default).ConfigureAwait(false);

        Assert.That(preview["change"]!["keysOmitted"]!.GetValue<bool>(), Is.True);
        Assert.That(preview["change"]!["types"]!["Items"]!["deactivate"]!.GetValue<int>(), Is.EqualTo(2000));
        Assert.That(this._config.Items.Where(i => i.Group == 7), Has.All.Property(nameof(ItemDefinition.IsActive)).False);
        Assert.That((await this._audit.ReadAsync(0, 100).ConfigureAwait(false)).Items.Single().Outcome, Is.EqualTo("Succeeded"));
    }

    private ContentActivationOperations CreateOperations(string? role = null)
    {
        var source = new Mock<IDataSource<GameConfiguration>>();
        source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(this._config);
        var executor = AdminOperationTestServices.CreateExecutor(audit: this._audit, actor: () => new AdminActor("test-id", "test", "panel", [role ?? AdminRoles.Administrator]));
        return new ContentActivationOperations(this._persistence, source.Object, executor, new AdminChangeConfirmation(TimeProvider.System), new AdminWriteSettings { ReadOnly = false });
    }

    private Skill AddSkill(IContext context, short number, string name, SkillType type)
    {
        var skill = context.CreateNew<Skill>();
        skill.Number = number;
        skill.Name = name;
        skill.SkillType = type;
        this._config.Skills.Add(skill);
        return skill;
    }

    private GameMapDefinition AddMap(IContext context, short number, string name, GameVersion introducedIn)
    {
        var map = context.CreateNew<GameMapDefinition>();
        map.Number = number;
        map.Name = name;
        map.IntroducedIn = introducedIn;
        this._config.Maps.Add(map);
        return map;
    }
}
