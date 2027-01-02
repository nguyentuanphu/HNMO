// <copyright file="CharacterToolsOperationsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.IO;
using System.Threading;
using HNMO.AttributeSystem;
using HNMO.DataModel.Attributes;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns.ActivityLog;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.Tests.Mcp;
using Moq;

/// <summary>Unit tests for <see cref="CharacterToolsOperations"/> (ROADMAP 14.15).</summary>
[TestFixture]
public sealed class CharacterToolsOperationsTests
{
    private string _tempStateDir = null!;
    private string _activityFile = null!;

    /// <summary>Creates an isolated temporary activity log file per test.</summary>
    [SetUp]
    public void SetUp()
    {
        this._tempStateDir = Path.Combine(Path.GetTempPath(), $"hnmo-chartools-{Guid.NewGuid():N}");
        Directory.CreateDirectory(this._tempStateDir);
        this._activityFile = Path.Combine(this._tempStateDir, "activity.json");
    }

    /// <summary>Removes temporary activity log files.</summary>
    [TearDown]
    public void TearDown()
    {
        try
        {
            if (Directory.Exists(this._tempStateDir))
            {
                Directory.Delete(this._tempStateDir, recursive: true);
            }
        }
        catch
        {
            // Ignore cleanup lock in temp folder.
        }
    }

    /// <summary>Verifies online unsafe edits (level/stats/Zen/class) are refused while live unstuck and buffs succeed.</summary>
    /// <returns>Async test task.</returns>
    [Test]
    public async Task OnlineCharacter_RefusesOfflineEdits_AndAllowsUnstuckAndBuffsAsync()
    {
        var (provider, config, _, lorencia, dkClass, buffDef) = await SeedWorldAsync().ConfigureAwait(false);
        using var players = provider.CreateNewPlayerContext(config);
        var account = players.CreateNew<Account>();
        account.LoginName = "heroacc";
        account.State = AccountState.Normal;
        var ch = CreateCharacter(players, account, "HeroOnline", lorencia, dkClass);
        await players.SaveChangesAsync().ConfigureAwait(false);

        var configSource = new Mock<IDataSource<GameConfiguration>>();
        configSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(config);

        var login = new Mock<ILoginServer>();
        login.Setup(s => s.GetSnapshotAsync()).ReturnsAsync(new Dictionary<string, byte> { ["heroacc"] = 0 });

        var server = new Mock<IGameServer>();
        server.SetupGet(s => s.Id).Returns(0);
        server.SetupGet(s => s.ServerState).Returns(ServerState.Started);
        var live = server.As<IGameServerAdministration>();
        var liveInfo = new LivePlayerInfo(ch.GetId(), "heroacc", "HeroOnline", 0, 10, 10, 50, 0, null, false);
        live.Setup(s => s.GetPlayerAsync("HeroOnline", It.IsAny<CancellationToken>())).ReturnsAsync(liveInfo);
        live.Setup(s => s.TeleportAsync("HeroOnline", liveInfo.CharacterId, 0, It.IsAny<byte>(), It.IsAny<byte>(), It.IsAny<CancellationToken>())).ReturnsAsync(GameServerAdminResult.Success);
        live.Setup(s => s.ApplyBuffAsync("HeroOnline", liveInfo.CharacterId, buffDef.Number, 600, It.IsAny<CancellationToken>())).ReturnsAsync(GameServerAdminResult.Success);
        live.Setup(s => s.ClearBuffsAsync("HeroOnline", liveInfo.CharacterId, It.IsAny<CancellationToken>())).ReturnsAsync(GameServerAdminResult.Success);

        var serverProvider = new Mock<IServerProvider>();
        serverProvider.SetupGet(s => s.Servers).Returns(new List<IManageableServer> { server.Object });

        var audit = new InMemoryAdminAuditRepository();
        var ops = new CharacterToolsOperations(provider, configSource.Object, login.Object, serverProvider.Object, AdminOperationTestServices.CreateExecutor(audit: audit), new AdminWriteSettings { ReadOnly = false })
        {
            ActivityLogFileName = this._activityFile,
        };

        // 1. Unsafe edit while online MUST be refused.
        Assert.ThrowsAsync<AdminOperationException>(async () =>
            await ops.EditOfflineCharacterAsync("HeroOnline", new CharacterEditRequest { Level = 200, Reason = "Boost player" }, CancellationToken.None).ConfigureAwait(false));

        // 2. Missing reason MUST be refused.
        Assert.ThrowsAsync<AdminOperationException>(async () =>
            await ops.MoveToTownAsync("HeroOnline", null, " ", CancellationToken.None).ConfigureAwait(false));

        // 3. Online move to town + live buff + clear buffs succeed and audit.
        var moved = await ops.MoveToTownAsync("HeroOnline", null, "Stuck on terrain", CancellationToken.None).ConfigureAwait(false);
        Assert.That(moved["online"]?.GetValue<bool>(), Is.True);

        var buffed = await ops.ApplyBuffAsync("HeroOnline", buffDef.Number, 600, "Event support", CancellationToken.None).ConfigureAwait(false);
        Assert.That(buffed["effectNumber"]?.GetValue<short>(), Is.EqualTo(buffDef.Number));

        var cleared = await ops.ClearBuffsAsync("HeroOnline", "Cleanup after test", CancellationToken.None).ConfigureAwait(false);
        Assert.That(cleared["cleared"]?.GetValue<bool>(), Is.True);

        live.Verify(s => s.TeleportAsync("HeroOnline", liveInfo.CharacterId, 0, It.IsAny<byte>(), It.IsAny<byte>(), It.IsAny<CancellationToken>()), Times.Once);
        live.Verify(s => s.ApplyBuffAsync("HeroOnline", liveInfo.CharacterId, buffDef.Number, 600, It.IsAny<CancellationToken>()), Times.Once);
        live.Verify(s => s.ClearBuffsAsync("HeroOnline", liveInfo.CharacterId, It.IsAny<CancellationToken>()), Times.Once);

        var (auditItems, _) = await audit.ReadAsync(0, 20, CancellationToken.None).ConfigureAwait(false);
        Assert.That(auditItems, Has.Count.EqualTo(3));

        var activityEntries = ActivityLogStore.Open(this._activityFile).Query(new ActivityLogQuery { Kind = ActivityKind.Administration, MaxResults = 20 });
        Assert.That(activityEntries, Has.Count.EqualTo(3));
    }

    /// <summary>Verifies offline edits update level, stats, Zen, class, position, and record audit and activity entries.</summary>
    /// <returns>Async test task.</returns>
    [Test]
    public async Task OfflineCharacter_UpdatesStatsZenClassAndTownMove_WithAuditAsync()
    {
        var (provider, config, smClass, lorencia, dkClass, _) = await SeedWorldAsync().ConfigureAwait(false);
        using var players = provider.CreateNewPlayerContext(config);
        var account = players.CreateNew<Account>();
        account.LoginName = "offacc";
        account.State = AccountState.Normal;
        var ch = CreateCharacter(players, account, "OffHero", lorencia, dkClass);
        ch.PositionX = 12;
        ch.PositionY = 12;
        await players.SaveChangesAsync().ConfigureAwait(false);

        var configSource = new Mock<IDataSource<GameConfiguration>>();
        configSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(config);

        var login = new Mock<ILoginServer>();
        login.Setup(s => s.GetSnapshotAsync()).ReturnsAsync(new Dictionary<string, byte>());
        login.Setup(s => s.TryReserveAccountAsync("offacc", It.IsAny<int>())).ReturnsAsync(true);
        login.Setup(s => s.ReleaseAccountReservationAsync("offacc", It.IsAny<int>())).Returns(ValueTask.CompletedTask);

        var serverProvider = new Mock<IServerProvider>();
        serverProvider.SetupGet(s => s.Servers).Returns(new List<IManageableServer>());

        var audit = new InMemoryAdminAuditRepository();
        var ops = new CharacterToolsOperations(provider, configSource.Object, login.Object, serverProvider.Object, AdminOperationTestServices.CreateExecutor(audit: audit), new AdminWriteSettings { ReadOnly = false })
        {
            ActivityLogFileName = this._activityFile,
        };

        await ops.MoveToTownAsync("OffHero", 0, "Relocate to spawn", CancellationToken.None).ConfigureAwait(false);
        await ops.EditOfflineCharacterAsync(
            "OffHero",
            new CharacterEditRequest
            {
                Level = 320,
                Strength = 500,
                Agility = 450,
                Zen = 9_000_000,
                CharacterClassId = smClass.GetId(),
                Reason = "Manual recovery compensation",
            },
            CancellationToken.None).ConfigureAwait(false);

        var snapshot = await ops.LoadCharacterAsync("OffHero", CancellationToken.None).ConfigureAwait(false);
        Assert.That(snapshot.IsOnline, Is.False);
        Assert.That(snapshot.Level, Is.EqualTo(320));
        Assert.That(snapshot.Strength, Is.EqualTo(500));
        Assert.That(snapshot.Agility, Is.EqualTo(450));
        Assert.That(snapshot.Zen, Is.EqualTo(9_000_000));
        Assert.That(snapshot.CharacterClassId, Is.EqualTo(smClass.GetId()));
        Assert.That(snapshot.X, Is.EqualTo(125));
        Assert.That(snapshot.Y, Is.EqualTo(125));

        var activityEntries = ActivityLogStore.Open(this._activityFile).Query(new ActivityLogQuery { Kind = ActivityKind.Administration, MaxResults = 20 });
        Assert.That(activityEntries, Has.Count.EqualTo(2));
        Assert.That(activityEntries[0].Details, Does.Contain("Manual recovery compensation"));
    }

    /// <summary>
    /// The page sends every value, also the unchanged ones. A character above a maximum the host lowered can still be
    /// edited, and keeps its level after it was saved and loaded again; a new value above the maximum is refused.
    /// </summary>
    [Test]
    public async Task OfflineCharacter_AboveTheMaximum_CanBeEditedAsync()
    {
        var (provider, config, _, lorencia, dkClass, _) = await SeedWorldAsync().ConfigureAwait(false);
        using var players = provider.CreateNewPlayerContext(config);
        var account = players.CreateNew<Account>();
        account.LoginName = "offacc";
        account.State = AccountState.Normal;
        var ch = CreateCharacter(players, account, "OffHero", lorencia, dkClass);
        ch.Attributes.Single(a => a.Definition?.Id == Stats.Level.Id).Value = 400;
        ch.Attributes.Single(a => a.Definition?.Id == Stats.MasterLevel.Id).Value = 150;
        ch.Inventory!.Money = 5000;
        config.MaximumLevel = 350;
        config.MaximumMasterLevel = 100;
        config.MaximumInventoryMoney = 4000;
        await players.SaveChangesAsync().ConfigureAwait(false);

        var configSource = new Mock<IDataSource<GameConfiguration>>();
        configSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(config);

        var login = new Mock<ILoginServer>();
        login.Setup(s => s.GetSnapshotAsync()).ReturnsAsync(new Dictionary<string, byte>());
        login.Setup(s => s.TryReserveAccountAsync("offacc", It.IsAny<int>())).ReturnsAsync(true);
        login.Setup(s => s.ReleaseAccountReservationAsync("offacc", It.IsAny<int>())).Returns(ValueTask.CompletedTask);

        var serverProvider = new Mock<IServerProvider>();
        serverProvider.SetupGet(s => s.Servers).Returns(new List<IManageableServer>());

        var audit = new InMemoryAdminAuditRepository();
        var ops = new CharacterToolsOperations(provider, configSource.Object, login.Object, serverProvider.Object, AdminOperationTestServices.CreateExecutor(audit: audit), new AdminWriteSettings { ReadOnly = false })
        {
            ActivityLogFileName = this._activityFile,
        };

        await ops.EditOfflineCharacterAsync(
            "OffHero",
            new CharacterEditRequest { Level = 400, MasterLevel = 150, Strength = 30, Zen = 5000, Reason = "Only the strength" },
            CancellationToken.None).ConfigureAwait(false);
        await ops.EditOfflineCharacterAsync(
            "OffHero",
            new CharacterEditRequest { Level = 400, MasterLevel = 150, Zen = 3000, Reason = "Only the Zen" },
            CancellationToken.None).ConfigureAwait(false);

        var snapshot = await ops.LoadCharacterAsync("OffHero", CancellationToken.None).ConfigureAwait(false);
        Assert.That(snapshot.Level, Is.EqualTo(400));
        Assert.That(snapshot.MasterLevel, Is.EqualTo(150));
        Assert.That(snapshot.Strength, Is.EqualTo(30));
        Assert.That(snapshot.Zen, Is.EqualTo(3000));

        foreach (var refused in new[]
                 {
                     new CharacterEditRequest { Level = 399, Reason = "Above the maximum" },
                     new CharacterEditRequest { MasterLevel = 149, Reason = "Above the maximum" },
                     new CharacterEditRequest { Zen = 4001, Reason = "Above the maximum" },
                 })
        {
            Assert.ThrowsAsync<AdminOperationException>(async () => await ops.EditOfflineCharacterAsync("OffHero", refused, CancellationToken.None).ConfigureAwait(false));
        }
    }

    /// <summary>Verifies downgrading from a master class clears master level, experience, skills, points, and records old values in activity history.</summary>
    /// <returns>Async test task.</returns>
    [Test]
    public async Task EditOfflineCharacterAsync_DowngradingMasterClass_ClearsMasterProgressAndKeepsHistoryAsync()
    {
        var (provider, config, smClass, lorencia, dkClass, _) = await SeedWorldAsync().ConfigureAwait(false);
        CharacterClass masterClass;
        Skill normalSkill;
        Skill masterSkill1;
        Skill masterSkill2;
        using (var setupCtx = provider.CreateNewContext())
        {
            var cfg = await setupCtx.GetByIdAsync<GameConfiguration>(config.GetId()).ConfigureAwait(false) ?? config;
            var map = cfg.Maps.First();
            masterClass = setupCtx.CreateNew<CharacterClass>();
            masterClass.Number = 18;
            masterClass.Name = "Blade Master";
            masterClass.IsMasterClass = true;
            masterClass.HomeMap = map;
            foreach (var stat in new[] { Stats.Level, Stats.MasterLevel, Stats.Resets, Stats.BaseStrength, Stats.BaseAgility, Stats.BaseVitality, Stats.BaseEnergy, Stats.BaseLeadership })
            {
                masterClass.StatAttributes.Add(setupCtx.CreateNew<StatAttributeDefinition>(stat, 0f, false));
            }

            cfg.CharacterClasses.Add(masterClass);

            normalSkill = setupCtx.CreateNew<Skill>();
            normalSkill.Number = 41;
            normalSkill.Name = "Twisting Slash";
            cfg.Skills.Add(normalSkill);

            masterSkill1 = setupCtx.CreateNew<Skill>();
            masterSkill1.Number = 300;
            masterSkill1.Name = "Master Skill 1";
            masterSkill1.MasterDefinition = setupCtx.CreateNew<MasterSkillDefinition>();
            cfg.Skills.Add(masterSkill1);

            masterSkill2 = setupCtx.CreateNew<Skill>();
            masterSkill2.Number = 301;
            masterSkill2.Name = "Master Skill 2";
            masterSkill2.MasterDefinition = setupCtx.CreateNew<MasterSkillDefinition>();
            cfg.Skills.Add(masterSkill2);

            await setupCtx.SaveChangesAsync().ConfigureAwait(false);
            config = cfg;
        }

        using (var pctx = provider.CreateNewPlayerContext(config))
        {
            var acc = pctx.CreateNew<Account>();
            acc.LoginName = "masteracc";
            var ch = pctx.CreateNew<Character>();
            ch.Name = "MasterHero";
            ch.CharacterClass = masterClass;
            ch.CurrentMap = lorencia;
            ch.Inventory = pctx.CreateNew<ItemStorage>();
            ch.Attributes.Add(pctx.CreateNew<StatAttribute>(Stats.Level, 400f));
            ch.Attributes.Add(pctx.CreateNew<StatAttribute>(Stats.MasterLevel, 120f));
            ch.Attributes.Add(pctx.CreateNew<StatAttribute>(Stats.Resets, 0f));
            ch.Attributes.Add(pctx.CreateNew<StatAttribute>(Stats.BaseStrength, 20f));
            ch.Attributes.Add(pctx.CreateNew<StatAttribute>(Stats.BaseAgility, 20f));
            ch.Attributes.Add(pctx.CreateNew<StatAttribute>(Stats.BaseVitality, 20f));
            ch.Attributes.Add(pctx.CreateNew<StatAttribute>(Stats.BaseEnergy, 20f));
            ch.MasterExperience = 50000;
            ch.MasterLevelUpPoints = 25;

            var eNormal = pctx.CreateNew<SkillEntry>();
            eNormal.Skill = normalSkill;
            ch.LearnedSkills.Add(eNormal);
            var eMaster1 = pctx.CreateNew<SkillEntry>();
            eMaster1.Skill = masterSkill1;
            ch.LearnedSkills.Add(eMaster1);
            var eMaster2 = pctx.CreateNew<SkillEntry>();
            eMaster2.Skill = masterSkill2;
            ch.LearnedSkills.Add(eMaster2);

            acc.Characters.Add(ch);
            await pctx.SaveChangesAsync().ConfigureAwait(false);
        }

        var configSource = new Mock<IDataSource<GameConfiguration>>();
        configSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(config);
        var login = new Mock<ILoginServer>();
        login.Setup(s => s.GetSnapshotAsync()).ReturnsAsync(new Dictionary<string, byte>());
        login.Setup(s => s.TryReserveAccountAsync("masteracc", It.IsAny<int>())).ReturnsAsync(true);
        login.Setup(s => s.ReleaseAccountReservationAsync("masteracc", It.IsAny<int>())).Returns(ValueTask.CompletedTask);
        var serverProvider = new Mock<IServerProvider>();
        serverProvider.SetupGet(s => s.Servers).Returns(new List<IManageableServer>());

        var ops = new CharacterToolsOperations(provider, configSource.Object, login.Object, serverProvider.Object, AdminOperationTestServices.CreateExecutor(), new AdminWriteSettings { ReadOnly = false })
        {
            ActivityLogFileName = this._activityFile,
        };

        // Saving without changing class leaves master progress untouched.
        await ops.EditOfflineCharacterAsync(
            "MasterHero",
            new CharacterEditRequest { CharacterClassId = masterClass.GetId(), Reason = "No class change" },
            CancellationToken.None).ConfigureAwait(false);

        using (var check1 = provider.CreateNewPlayerContext(config))
        {
            var acc1 = await check1.GetAccountByCharacterNameAsync("MasterHero").ConfigureAwait(false);
            var ch1 = acc1!.Characters.Single();
            Assert.That(ch1.MasterExperience, Is.EqualTo(50000));
            Assert.That(ch1.MasterLevelUpPoints, Is.EqualTo(25));
            Assert.That(ch1.LearnedSkills.Count(s => s.Skill?.MasterDefinition is not null), Is.EqualTo(2));
        }

        // Changing back to a non-master class clears master level, experience, points, and master skills.
        await ops.EditOfflineCharacterAsync(
            "MasterHero",
            new CharacterEditRequest { CharacterClassId = dkClass.GetId(), Reason = "Downgrade to DK" },
            CancellationToken.None).ConfigureAwait(false);

        using (var check2 = provider.CreateNewPlayerContext(config))
        {
            var acc2 = await check2.GetAccountByCharacterNameAsync("MasterHero").ConfigureAwait(false);
            var ch2 = acc2!.Characters.Single();
            Assert.That(ch2.CharacterClass?.GetId(), Is.EqualTo(dkClass.GetId()));
            Assert.That(ch2.Attributes.Single(a => a.Definition?.Id == Stats.MasterLevel.Id).Value, Is.EqualTo(0f));
            Assert.That(ch2.MasterExperience, Is.EqualTo(0));
            Assert.That(ch2.MasterLevelUpPoints, Is.EqualTo(0));
            Assert.That(ch2.LearnedSkills.Count, Is.EqualTo(1));
            Assert.That(ch2.LearnedSkills.Single().Skill?.GetId(), Is.EqualTo(normalSkill.GetId()));
        }

        var activity = ActivityLogStore.Open(this._activityFile).Query(new ActivityLogQuery { Kind = ActivityKind.Administration, MaxResults = 10 });
        Assert.That(activity.Any(e => e.Details.Contains("M:120->0", StringComparison.Ordinal)
            && e.Details.Contains("MasterSkills:2->0", StringComparison.Ordinal)
            && e.Details.Contains("MasterPoints:25->0", StringComparison.Ordinal)), Is.True);
    }

    private static async ValueTask<(InMemoryPersistenceContextProvider Provider, GameConfiguration Config, CharacterClass SmClass, GameMapDefinition Lorencia, CharacterClass DkClass, MagicEffectDefinition BuffDef)> SeedWorldAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        using var ctx = provider.CreateNewContext();
        var config = ctx.CreateNew<GameConfiguration>();
        config.MaximumLevel = 400;
        config.MaximumMasterLevel = 200;
        config.MaximumInventoryMoney = 2_000_000_000;

        var lorencia = ctx.CreateNew<GameMapDefinition>();
        lorencia.Number = 0;
        lorencia.Name = "Lorencia";
        lorencia.IsActive = true;
        lorencia.TerrainData = new byte[ushort.MaxValue + 3];
        var gate = ctx.CreateNew<ExitGate>();
        gate.IsSpawnGate = true;
        gate.X1 = 125;
        gate.X2 = 125;
        gate.Y1 = 125;
        gate.Y2 = 125;
        gate.Map = lorencia;
        lorencia.ExitGates.Add(gate);
        config.Maps.Add(lorencia);

        var dk = ctx.CreateNew<CharacterClass>();
        dk.Number = 16;
        dk.Name = "Dark Knight";
        dk.HomeMap = lorencia;
        config.CharacterClasses.Add(dk);

        var sm = ctx.CreateNew<CharacterClass>();
        sm.Number = 0;
        sm.Name = "Dark Wizard";
        sm.HomeMap = lorencia;
        config.CharacterClasses.Add(sm);
        foreach (var stat in new[] { Stats.Level, Stats.MasterLevel, Stats.Resets, Stats.BaseStrength, Stats.BaseAgility, Stats.BaseVitality, Stats.BaseEnergy, Stats.BaseLeadership })
        {
            dk.StatAttributes.Add(ctx.CreateNew<StatAttributeDefinition>(stat, 0f, false));
            sm.StatAttributes.Add(ctx.CreateNew<StatAttributeDefinition>(stat, 0f, false));
        }

        var buff = ctx.CreateNew<MagicEffectDefinition>();
        buff.Number = 3;
        buff.Name = "Greater Damage";
        var dur = ctx.CreateNew<PowerUpDefinitionValue>();
        dur.ConstantValue!.Value = 60f;
        buff.Duration = dur;
        var pd = ctx.CreateNew<PowerUpDefinition>();
        pd.TargetAttribute = Stats.MinimumPhysBaseDmg;
        var boost = ctx.CreateNew<PowerUpDefinitionValue>();
        boost.ConstantValue!.Value = 50f;
        pd.Boost = boost;
        buff.PowerUpDefinitions.Add(pd);
        config.MagicEffects.Add(buff);

        await ctx.SaveChangesAsync().ConfigureAwait(false);
        return (provider, config, sm, lorencia, dk, buff);
    }

    private static Character CreateCharacter(IPlayerContext ctx, Account account, string name, GameMapDefinition map, CharacterClass cc)
    {
        var ch = ctx.CreateNew<Character>();
        ch.Name = name;
        ch.CurrentMap = map;
        ch.CharacterClass = cc;
        ch.Inventory = ctx.CreateNew<ItemStorage>();
        ch.Inventory.Money = 1000;
        AddStat(ctx, ch, Stats.Level, 10);
        AddStat(ctx, ch, Stats.MasterLevel, 0);
        AddStat(ctx, ch, Stats.Resets, 0);
        AddStat(ctx, ch, Stats.BaseStrength, 25);
        AddStat(ctx, ch, Stats.BaseAgility, 20);
        AddStat(ctx, ch, Stats.BaseVitality, 20);
        AddStat(ctx, ch, Stats.BaseEnergy, 15);
        AddStat(ctx, ch, Stats.BaseLeadership, 0);
        account.Characters.Add(ch);
        return ch;
    }

    private static void AddStat(IPlayerContext ctx, Character ch, AttributeDefinition def, float value)
    {
        var sa = ctx.CreateNew<StatAttribute>(def, value);
        ch.Attributes.Add(sa);
    }

    /// <summary>
    /// Verifies changing a Fairy Elf below level 220 to Muse Elf in the admin panel marks prior class quests (0 &amp; 1)
    /// finished so she can start Gain Hero Status (Infinity Arrow) in game at level 220+, while >= 220 grants it directly.
    /// </summary>
    [Test]
    public async Task EditOfflineCharacter_ElfToMuseElf_MarksPriorQuestsForInGameInfinityArrowAsync()
    {
        var (provider, config, _, lorencia, _, _) = await SeedWorldAsync().ConfigureAwait(false);
        CharacterClass fairyElf;
        CharacterClass museElf;
        Skill infinityArrow;
        using (var setup = provider.CreateNewContext())
        {
            setup.Attach(config);
            setup.Attach(lorencia);

            museElf = setup.CreateNew<CharacterClass>();
            museElf.Number = 33;
            museElf.Name = "Muse Elf";
            museElf.HomeMap = lorencia;
            config.CharacterClasses.Add(museElf);

            fairyElf = setup.CreateNew<CharacterClass>();
            fairyElf.Number = 32;
            fairyElf.Name = "Fairy Elf";
            fairyElf.HomeMap = lorencia;
            fairyElf.NextGenerationClass = museElf;
            config.CharacterClasses.Add(fairyElf);

            foreach (var stat in new[] { Stats.Level, Stats.MasterLevel, Stats.Resets, Stats.BaseStrength, Stats.BaseAgility, Stats.BaseVitality, Stats.BaseEnergy, Stats.BaseLeadership })
            {
                fairyElf.StatAttributes.Add(setup.CreateNew<StatAttributeDefinition>(stat, 0f, false));
                museElf.StatAttributes.Add(setup.CreateNew<StatAttributeDefinition>(stat, 0f, false));
            }

            infinityArrow = setup.CreateNew<Skill>();
            infinityArrow.Number = 77;
            infinityArrow.Name = "Infinity Arrow";
            config.Skills.Add(infinityArrow);

            var sebina = setup.CreateNew<MonsterDefinition>();
            sebina.Number = 235;
            sebina.Designation = "Sebina";
            var q0 = setup.CreateNew<HNMO.DataModel.Configuration.Quests.QuestDefinition>();
            q0.Group = HNMO.GameLogic.PlayerActions.Quests.QuestExtensions.ClassQuestGroup;
            q0.Number = 0;
            q0.MinimumCharacterLevel = 150;
            q0.QualifiedCharacter = fairyElf;
            sebina.Quests.Add(q0);

            var q1 = setup.CreateNew<HNMO.DataModel.Configuration.Quests.QuestDefinition>();
            q1.Group = HNMO.GameLogic.PlayerActions.Quests.QuestExtensions.ClassQuestGroup;
            q1.Number = 1;
            q1.MinimumCharacterLevel = 150;
            q1.QualifiedCharacter = fairyElf;
            sebina.Quests.Add(q1);
            config.Monsters.Add(sebina);

            var marlon = setup.CreateNew<MonsterDefinition>();
            marlon.Number = 229;
            marlon.Designation = "Marlon";
            var q2 = setup.CreateNew<HNMO.DataModel.Configuration.Quests.QuestDefinition>();
            q2.Group = HNMO.GameLogic.PlayerActions.Quests.QuestExtensions.ClassQuestGroup;
            q2.Number = 2;
            q2.MinimumCharacterLevel = 220;
            q2.QualifiedCharacter = museElf;
            var sr = setup.CreateNew<HNMO.DataModel.Configuration.Quests.QuestReward>();
            sr.RewardType = HNMO.DataModel.Configuration.Quests.QuestRewardType.Skill;
            sr.SkillReward = infinityArrow;
            q2.Rewards.Add(sr);
            marlon.Quests.Add(q2);
            config.Monsters.Add(marlon);

            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        using (var pctx = provider.CreateNewPlayerContext(config))
        {
            var acc = pctx.CreateNew<Account>();
            acc.LoginName = "elfacc";
            var ch = CreateCharacter(pctx, acc, "ElfOne", lorencia, fairyElf);
            ch.Attributes.Single(a => a.Definition?.Id == Stats.Level.Id).Value = 150;
            await pctx.SaveChangesAsync().ConfigureAwait(false);
        }

        var configSource = new Mock<IDataSource<GameConfiguration>>();
        configSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(config);
        var login = new Mock<ILoginServer>();
        login.Setup(s => s.GetSnapshotAsync()).ReturnsAsync(new Dictionary<string, byte>());
        login.Setup(s => s.TryReserveAccountAsync("elfacc", It.IsAny<int>())).ReturnsAsync(true);
        login.Setup(s => s.ReleaseAccountReservationAsync("elfacc", It.IsAny<int>())).Returns(ValueTask.CompletedTask);
        var serverProvider = new Mock<IServerProvider>();
        serverProvider.SetupGet(s => s.Servers).Returns(new List<IManageableServer>());

        var ops = new CharacterToolsOperations(provider, configSource.Object, login.Object, serverProvider.Object, AdminOperationTestServices.CreateExecutor(), new AdminWriteSettings { ReadOnly = false })
        {
            ActivityLogFileName = this._activityFile,
        };

        await ops.EditOfflineCharacterAsync(
            "ElfOne",
            new CharacterEditRequest { CharacterClassId = museElf.GetId(), Reason = "Promote to Muse Elf" },
            CancellationToken.None).ConfigureAwait(false);

        using (var check1 = provider.CreateNewPlayerContext(config))
        {
            var acc1 = await check1.GetAccountByCharacterNameAsync("ElfOne").ConfigureAwait(false);
            var ch1 = acc1!.Characters.Single();
            var qs = ch1.QuestStates.Single(s => s.Group == HNMO.GameLogic.PlayerActions.Quests.QuestExtensions.ClassQuestGroup);
            Assert.That(qs.LastFinishedQuest?.Number, Is.EqualTo(1));
            Assert.That(ch1.LearnedSkills.Any(s => s.Skill?.Number == 77), Is.False);
        }
    }

    /// <summary>
    /// Verifies promoting a first-class character straight to third class marks prior-class quests (0, 1, 2)
    /// finished, and editing a character who already finished the third-class quest (e.g. quest 4) never regresses <c>LastFinishedQuest</c>.
    /// </summary>
    [Test]
    public async Task EditOfflineCharacter_FirstToThirdClass_AndAlreadyFinishedThirdQuest_PreservesProgressAsync()
    {
        var (provider, config, _, lorencia, _, _) = await SeedWorldAsync().ConfigureAwait(false);
        CharacterClass fairyElf;
        CharacterClass museElf;
        CharacterClass highElf;
        Skill infinityArrow;
        HNMO.DataModel.Configuration.Quests.QuestDefinition q4;
        using (var setup = provider.CreateNewContext())
        {
            setup.Attach(config);
            setup.Attach(lorencia);

            highElf = setup.CreateNew<CharacterClass>();
            highElf.Number = 34;
            highElf.Name = "High Elf";
            highElf.HomeMap = lorencia;
            config.CharacterClasses.Add(highElf);

            museElf = setup.CreateNew<CharacterClass>();
            museElf.Number = 33;
            museElf.Name = "Muse Elf";
            museElf.HomeMap = lorencia;
            museElf.NextGenerationClass = highElf;
            config.CharacterClasses.Add(museElf);

            fairyElf = setup.CreateNew<CharacterClass>();
            fairyElf.Number = 32;
            fairyElf.Name = "Fairy Elf";
            fairyElf.HomeMap = lorencia;
            fairyElf.NextGenerationClass = museElf;
            config.CharacterClasses.Add(fairyElf);

            foreach (var stat in new[] { Stats.Level, Stats.MasterLevel, Stats.Resets, Stats.BaseStrength, Stats.BaseAgility, Stats.BaseVitality, Stats.BaseEnergy, Stats.BaseLeadership })
            {
                fairyElf.StatAttributes.Add(setup.CreateNew<StatAttributeDefinition>(stat, 0f, false));
                museElf.StatAttributes.Add(setup.CreateNew<StatAttributeDefinition>(stat, 0f, false));
                highElf.StatAttributes.Add(setup.CreateNew<StatAttributeDefinition>(stat, 0f, false));
            }

            infinityArrow = setup.CreateNew<Skill>();
            infinityArrow.Number = 77;
            infinityArrow.Name = "Infinity Arrow";
            config.Skills.Add(infinityArrow);

            var sebina = setup.CreateNew<MonsterDefinition>();
            sebina.Number = 235;
            sebina.Designation = "Sebina";
            var q0 = setup.CreateNew<HNMO.DataModel.Configuration.Quests.QuestDefinition>();
            q0.Group = HNMO.GameLogic.PlayerActions.Quests.QuestExtensions.ClassQuestGroup;
            q0.Number = 0;
            q0.MinimumCharacterLevel = 150;
            q0.QualifiedCharacter = fairyElf;
            sebina.Quests.Add(q0);

            var q1 = setup.CreateNew<HNMO.DataModel.Configuration.Quests.QuestDefinition>();
            q1.Group = HNMO.GameLogic.PlayerActions.Quests.QuestExtensions.ClassQuestGroup;
            q1.Number = 1;
            q1.MinimumCharacterLevel = 150;
            q1.QualifiedCharacter = fairyElf;
            sebina.Quests.Add(q1);
            config.Monsters.Add(sebina);

            var marlon = setup.CreateNew<MonsterDefinition>();
            marlon.Number = 229;
            marlon.Designation = "Marlon";
            var q2 = setup.CreateNew<HNMO.DataModel.Configuration.Quests.QuestDefinition>();
            q2.Group = HNMO.GameLogic.PlayerActions.Quests.QuestExtensions.ClassQuestGroup;
            q2.Number = 2;
            q2.MinimumCharacterLevel = 220;
            q2.QualifiedCharacter = museElf;
            var sr = setup.CreateNew<HNMO.DataModel.Configuration.Quests.QuestReward>();
            sr.RewardType = HNMO.DataModel.Configuration.Quests.QuestRewardType.Skill;
            sr.SkillReward = infinityArrow;
            q2.Rewards.Add(sr);
            marlon.Quests.Add(q2);
            config.Monsters.Add(marlon);

            var devin = setup.CreateNew<MonsterDefinition>();
            devin.Number = 406;
            devin.Designation = "Devin";
            q4 = setup.CreateNew<HNMO.DataModel.Configuration.Quests.QuestDefinition>();
            q4.Group = HNMO.GameLogic.PlayerActions.Quests.QuestExtensions.ClassQuestGroup;
            q4.Number = 4;
            q4.MinimumCharacterLevel = 400;
            q4.QualifiedCharacter = highElf;
            devin.Quests.Add(q4);
            config.Monsters.Add(devin);

            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        using (var pctx = provider.CreateNewPlayerContext(config))
        {
            var acc = pctx.CreateNew<Account>();
            acc.LoginName = "elf3acc";

            // Case 1: first-class character at level 220 moved straight to third class (High Elf).
            var chFirst = CreateCharacter(pctx, acc, "ElfFirst", lorencia, fairyElf);
            chFirst.Attributes.Single(a => a.Definition?.Id == Stats.Level.Id).Value = 220;

            // Case 2: character that already finished the 3rd-class quest (quest 4).
            var chDone = CreateCharacter(pctx, acc, "ElfDone", lorencia, highElf);
            chDone.Attributes.Single(a => a.Definition?.Id == Stats.Level.Id).Value = 400;
            var doneState = pctx.CreateNew<HNMO.DataModel.Entities.CharacterQuestState>();
            doneState.Group = HNMO.GameLogic.PlayerActions.Quests.QuestExtensions.ClassQuestGroup;
            doneState.LastFinishedQuest = q4;
            chDone.QuestStates.Add(doneState);

            await pctx.SaveChangesAsync().ConfigureAwait(false);
        }

        var configSource = new Mock<IDataSource<GameConfiguration>>();
        configSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(config);
        var login = new Mock<ILoginServer>();
        login.Setup(s => s.GetSnapshotAsync()).ReturnsAsync(new Dictionary<string, byte>());
        login.Setup(s => s.TryReserveAccountAsync("elf3acc", It.IsAny<int>())).ReturnsAsync(true);
        login.Setup(s => s.ReleaseAccountReservationAsync("elf3acc", It.IsAny<int>())).Returns(ValueTask.CompletedTask);
        var serverProvider = new Mock<IServerProvider>();
        serverProvider.SetupGet(s => s.Servers).Returns(new List<IManageableServer>());

        var ops = new CharacterToolsOperations(provider, configSource.Object, login.Object, serverProvider.Object, AdminOperationTestServices.CreateExecutor(), new AdminWriteSettings { ReadOnly = false })
        {
            ActivityLogFileName = this._activityFile,
        };

        await ops.EditOfflineCharacterAsync(
            "ElfFirst",
            new CharacterEditRequest { CharacterClassId = highElf.GetId(), Reason = "Promote straight to High Elf" },
            CancellationToken.None).ConfigureAwait(false);

        await ops.EditOfflineCharacterAsync(
            "ElfDone",
            new CharacterEditRequest { CharacterClassId = highElf.GetId(), Reason = "Re-save High Elf with quest 4 finished" },
            CancellationToken.None).ConfigureAwait(false);

        using (var check = provider.CreateNewPlayerContext(config))
        {
            var acc = await check.GetAccountByCharacterNameAsync("ElfFirst").ConfigureAwait(false);
            var chFirst = acc!.Characters.Single(c => c.Name == "ElfFirst");
            var qsFirst = chFirst.QuestStates.Single(s => s.Group == HNMO.GameLogic.PlayerActions.Quests.QuestExtensions.ClassQuestGroup);
            Assert.That(qsFirst.LastFinishedQuest?.Number, Is.EqualTo(2));
            Assert.That(chFirst.LearnedSkills.Any(s => s.Skill?.Number == 77), Is.True);

            var chDone = acc.Characters.Single(c => c.Name == "ElfDone");
            var qsDone = chDone.QuestStates.Single(s => s.Group == HNMO.GameLogic.PlayerActions.Quests.QuestExtensions.ClassQuestGroup);
            Assert.That(qsDone.LastFinishedQuest?.Number, Is.EqualTo(4));
        }
    }

    /// <summary>
    /// Verifies Season 9 third-class promotion from first class (e.g. Fairy Elf -&gt; High Elf and Dark Knight -&gt; Blade Master)
    /// marks prior-class quests finished and grants Infinity Arrow + Marlon's hero status without regressing an already finished 3rd-class quest.
    /// </summary>
    /// <returns>Async test task.</returns>
    [Test]
    public async Task EditOfflineCharacter_SeasonNine_FirstToThirdClass_AndAlreadyFinishedThirdQuest_PreservesProgressAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        await new HNMO.Persistence.Initialization.VersionSeasonSix.DataInitialization(provider, Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance).CreateInitialDataAsync(1, false).ConfigureAwait(false);
        GameConfiguration config;
        using (var setup = provider.CreateNewContext())
        {
            config = (await setup.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();
            config.MaximumMasterLevel = 330; // Season 9 master level cap
            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        Assert.That(config.MaximumMasterLevel, Is.EqualTo(330));

        var lorencia = config.Maps.First(m => m.Number == 0);
        var fairyElf = config.CharacterClasses.Single(c => c.Number == (byte)HNMO.Persistence.Initialization.CharacterClasses.CharacterClassNumber.FairyElf);
        var highElf = config.CharacterClasses.Single(c => c.Number == (byte)HNMO.Persistence.Initialization.CharacterClasses.CharacterClassNumber.HighElf);
        var darkKnight = config.CharacterClasses.Single(c => c.Number == (byte)HNMO.Persistence.Initialization.CharacterClasses.CharacterClassNumber.DarkKnight);
        var bladeMaster = config.CharacterClasses.Single(c => c.Number == (byte)HNMO.Persistence.Initialization.CharacterClasses.CharacterClassNumber.BladeMaster);
        var devinElfQ4 = config.Monsters.SelectMany(m => m.Quests).Single(q =>
            q.Group == HNMO.GameLogic.PlayerActions.Quests.QuestExtensions.ClassQuestGroup
            && q.Number == 4);

        using (var pctx = provider.CreateNewPlayerContext(config))
        {
            var acc = pctx.CreateNew<Account>();
            acc.LoginName = "s9elf3acc";

            var chElfFirst = CreateCharacter(pctx, acc, "S9ElfFirst", lorencia, fairyElf);
            chElfFirst.Attributes.Single(a => a.Definition?.Id == Stats.Level.Id).Value = 220;

            var chDkFirst = CreateCharacter(pctx, acc, "S9DkFirst", lorencia, darkKnight);
            chDkFirst.Attributes.Single(a => a.Definition?.Id == Stats.Level.Id).Value = 220;

            var chElfDone = CreateCharacter(pctx, acc, "S9ElfDone", lorencia, highElf);
            chElfDone.Attributes.Single(a => a.Definition?.Id == Stats.Level.Id).Value = 400;
            var doneState = pctx.CreateNew<CharacterQuestState>();
            doneState.Group = HNMO.GameLogic.PlayerActions.Quests.QuestExtensions.ClassQuestGroup;
            doneState.LastFinishedQuest = devinElfQ4;
            chElfDone.QuestStates.Add(doneState);

            await pctx.SaveChangesAsync().ConfigureAwait(false);
        }

        var configSource = new Mock<IDataSource<GameConfiguration>>();
        configSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(config);
        var login = new Mock<ILoginServer>();
        login.Setup(s => s.GetSnapshotAsync()).ReturnsAsync(new Dictionary<string, byte>());
        login.Setup(s => s.TryReserveAccountAsync("s9elf3acc", It.IsAny<int>())).ReturnsAsync(true);
        login.Setup(s => s.ReleaseAccountReservationAsync("s9elf3acc", It.IsAny<int>())).Returns(ValueTask.CompletedTask);
        var serverProvider = new Mock<IServerProvider>();
        serverProvider.SetupGet(s => s.Servers).Returns(new List<IManageableServer>());

        var ops = new CharacterToolsOperations(provider, configSource.Object, login.Object, serverProvider.Object, AdminOperationTestServices.CreateExecutor(), new AdminWriteSettings { ReadOnly = false })
        {
            ActivityLogFileName = this._activityFile,
        };

        await ops.EditOfflineCharacterAsync(
            "S9ElfFirst",
            new CharacterEditRequest { CharacterClassId = highElf.GetId(), Reason = "S9 promote Fairy Elf straight to High Elf" },
            CancellationToken.None).ConfigureAwait(false);

        await ops.EditOfflineCharacterAsync(
            "S9DkFirst",
            new CharacterEditRequest { CharacterClassId = bladeMaster.GetId(), Reason = "S9 promote Dark Knight straight to Blade Master" },
            CancellationToken.None).ConfigureAwait(false);

        await ops.EditOfflineCharacterAsync(
            "S9ElfDone",
            new CharacterEditRequest { CharacterClassId = highElf.GetId(), Reason = "S9 re-save High Elf with quest 4 finished" },
            CancellationToken.None).ConfigureAwait(false);

        using (var check = provider.CreateNewPlayerContext(config))
        {
            var acc = await check.GetAccountByCharacterNameAsync("S9ElfFirst").ConfigureAwait(false);
            var chElfFirst = acc!.Characters.Single(c => c.Name == "S9ElfFirst");
            var qsElfFirst = chElfFirst.QuestStates.Single(s => s.Group == HNMO.GameLogic.PlayerActions.Quests.QuestExtensions.ClassQuestGroup);
            Assert.That(qsElfFirst.LastFinishedQuest?.Number, Is.EqualTo(2));
            Assert.That(chElfFirst.LearnedSkills.Any(s => s.Skill?.Number == 77), Is.True);
            Assert.That(chElfFirst.Attributes.FirstOrDefault(a => a.Definition?.Id == Stats.GainHeroStatusQuestCompleted.Id)?.Value, Is.EqualTo(1));

            var chDkFirst = acc.Characters.Single(c => c.Name == "S9DkFirst");
            var qsDkFirst = chDkFirst.QuestStates.Single(s => s.Group == HNMO.GameLogic.PlayerActions.Quests.QuestExtensions.ClassQuestGroup);
            Assert.That(qsDkFirst.LastFinishedQuest?.Number, Is.EqualTo(3));
            Assert.That(chDkFirst.Attributes.FirstOrDefault(a => a.Definition?.Id == Stats.GainHeroStatusQuestCompleted.Id)?.Value, Is.EqualTo(1));

            var chElfDone = acc.Characters.Single(c => c.Name == "S9ElfDone");
            var qsElfDone = chElfDone.QuestStates.Single(s => s.Group == HNMO.GameLogic.PlayerActions.Quests.QuestExtensions.ClassQuestGroup);
            Assert.That(qsElfDone.LastFinishedQuest?.Number, Is.EqualTo(4));
        }
    }

    /// <summary>
    /// Row N80: High Elf at level 1 with GiveClassQuestRewards does NOT mark level-220 quests finished
    /// and reports which rewards were skipped and from which level (EN/VI).
    /// </summary>
    /// <returns>Async test task.</returns>
    [Test]
    public async Task HighElfAtLevel1_DoesNotMarkLevel220QuestsFinishedAndReportsSkippedRewardsAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        await new HNMO.Persistence.Initialization.VersionSeasonSix.DataInitialization(provider, Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance).CreateInitialDataAsync(1, false).ConfigureAwait(false);
        GameConfiguration config;
        using (var setup = provider.CreateNewContext())
        {
            config = (await setup.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();
        }

        var lorencia = config.Maps.First(m => m.Number == 0);
        var highElf = config.CharacterClasses.Single(c => c.Number == (byte)HNMO.Persistence.Initialization.CharacterClasses.CharacterClassNumber.HighElf);
        using (var pctx = provider.CreateNewPlayerContext(config))
        {
            var acc = pctx.CreateNew<Account>();
            acc.LoginName = "n80elf1";
            var ch = CreateCharacter(pctx, acc, "N80Elf1", lorencia, highElf);
            ch.Attributes.Single(a => a.Definition?.Id == Stats.Level.Id).Value = 1;
            await pctx.SaveChangesAsync().ConfigureAwait(false);
        }

        var configSource = new Mock<IDataSource<GameConfiguration>>();
        configSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(config);
        var login = new Mock<ILoginServer>();
        login.Setup(s => s.GetSnapshotAsync()).ReturnsAsync(new Dictionary<string, byte>());
        login.Setup(s => s.TryReserveAccountAsync("n80elf1", It.IsAny<int>())).ReturnsAsync(true);
        login.Setup(s => s.ReleaseAccountReservationAsync("n80elf1", It.IsAny<int>())).Returns(ValueTask.CompletedTask);
        var serverProvider = new Mock<IServerProvider>();
        serverProvider.SetupGet(s => s.Servers).Returns(new List<IManageableServer>());
        var ops = new CharacterToolsOperations(provider, configSource.Object, login.Object, serverProvider.Object, AdminOperationTestServices.CreateExecutor(), new AdminWriteSettings { ReadOnly = false })
        {
            ActivityLogFileName = this._activityFile,
        };

        var res = await ops.EditOfflineCharacterAsync(
            "N80Elf1",
            new CharacterEditRequest { Level = 1, CharacterClassId = highElf.GetId(), GiveClassQuestRewards = true, Reason = "N80 level 1 check" },
            CancellationToken.None).ConfigureAwait(false);

        var noteEn = res["classQuestRewardsEn"]?.GetValue<string>() ?? string.Empty;
        var noteVi = res["classQuestRewardsVi"]?.GetValue<string>() ?? string.Empty;
        Assert.That(noteEn, Does.Contain("Not granted (level too low)"));
        Assert.That(noteEn, Does.Contain("Infinity Arrow"));
        Assert.That(noteEn, Does.Contain("from level 220"));
        Assert.That(noteVi, Does.Contain("Chưa tặng (chưa đủ cấp)"));
        Assert.That(noteVi, Does.Contain("Infinity Arrow"));
        Assert.That(noteVi, Does.Contain("từ cấp 220"));

        using (var check = provider.CreateNewPlayerContext(config))
        {
            var acc = await check.GetAccountByCharacterNameAsync("N80Elf1").ConfigureAwait(false);
            var ch = acc!.Characters.Single();
            Assert.That(ch.LearnedSkills.Any(s => s.Skill?.Number == 77), Is.False);
            Assert.That(ch.Attributes.FirstOrDefault(a => a.Definition?.Id == Stats.GainHeroStatusQuestCompleted.Id)?.Value ?? 0f, Is.EqualTo(0f));
            var qs = ch.QuestStates.FirstOrDefault(s => s.Group == HNMO.GameLogic.PlayerActions.Quests.QuestExtensions.ClassQuestGroup);
            Assert.That(qs?.LastFinishedQuest?.Number ?? -1, Is.LessThan(2));
        }
    }

    /// <summary>
    /// Row N80: High Elf at level 220 with GiveClassQuestRewards grants Infinity Arrow and Gain Hero Status.
    /// </summary>
    /// <returns>Async test task.</returns>
    [Test]
    public async Task HighElfAtLevel220_GrantsInfinityArrowAndGainHeroStatusAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        await new HNMO.Persistence.Initialization.VersionSeasonSix.DataInitialization(provider, Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance).CreateInitialDataAsync(1, false).ConfigureAwait(false);
        GameConfiguration config;
        using (var setup = provider.CreateNewContext())
        {
            config = (await setup.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();
        }

        var lorencia = config.Maps.First(m => m.Number == 0);
        var highElf = config.CharacterClasses.Single(c => c.Number == (byte)HNMO.Persistence.Initialization.CharacterClasses.CharacterClassNumber.HighElf);
        using (var pctx = provider.CreateNewPlayerContext(config))
        {
            var acc = pctx.CreateNew<Account>();
            acc.LoginName = "n80elf220";
            var ch = CreateCharacter(pctx, acc, "N80Elf220", lorencia, highElf);
            ch.Attributes.Single(a => a.Definition?.Id == Stats.Level.Id).Value = 220;
            await pctx.SaveChangesAsync().ConfigureAwait(false);
        }

        var configSource = new Mock<IDataSource<GameConfiguration>>();
        configSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(config);
        var login = new Mock<ILoginServer>();
        login.Setup(s => s.GetSnapshotAsync()).ReturnsAsync(new Dictionary<string, byte>());
        login.Setup(s => s.TryReserveAccountAsync("n80elf220", It.IsAny<int>())).ReturnsAsync(true);
        login.Setup(s => s.ReleaseAccountReservationAsync("n80elf220", It.IsAny<int>())).Returns(ValueTask.CompletedTask);
        var serverProvider = new Mock<IServerProvider>();
        serverProvider.SetupGet(s => s.Servers).Returns(new List<IManageableServer>());
        var ops = new CharacterToolsOperations(provider, configSource.Object, login.Object, serverProvider.Object, AdminOperationTestServices.CreateExecutor(), new AdminWriteSettings { ReadOnly = false })
        {
            ActivityLogFileName = this._activityFile,
        };

        var res = await ops.EditOfflineCharacterAsync(
            "N80Elf220",
            new CharacterEditRequest { Level = 220, CharacterClassId = highElf.GetId(), GiveClassQuestRewards = true, Reason = "N80 level 220 check" },
            CancellationToken.None).ConfigureAwait(false);

        var noteEn = res["classQuestRewardsEn"]?.GetValue<string>() ?? string.Empty;
        Assert.That(noteEn, Does.Contain("Class-quest rewards granted:"));
        Assert.That(noteEn, Does.Contain("Infinity Arrow"));

        using (var check = provider.CreateNewPlayerContext(config))
        {
            var acc = await check.GetAccountByCharacterNameAsync("N80Elf220").ConfigureAwait(false);
            var ch = acc!.Characters.Single();
            Assert.That(ch.LearnedSkills.Any(s => s.Skill?.Number == 77), Is.True);
            Assert.That(ch.Attributes.FirstOrDefault(a => a.Definition?.Id == Stats.GainHeroStatusQuestCompleted.Id)?.Value, Is.EqualTo(1f));
        }
    }
}
