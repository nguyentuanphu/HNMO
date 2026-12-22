// <copyright file="ClassicOriginalContentGuardTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns;
using HNMO.Persistence.InMemory;
using HNMO.Persistence.Initialization.Updates;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// Guards the owner's decision that the Classic realm stays original 0.97d: its monsters, spawns and resistances don't change
/// by accident, updates of other realms don't reach it, and the content of the later seasons is blocked by <see cref="ClassicRules"/>.
/// </summary>
[TestFixture]
[NonParallelizable]
internal class ClassicOriginalContentGuardTests
{
    private const string SnapshotFileName = "Classic097dMonsters.snapshot";

    /// <summary>
    /// The skills which players of the Classic classes could have by the shared data, but which came after 0.97d.
    /// </summary>
    private static readonly short[] LaterSkillsOfClassicClasses =
    [
        38, 39, 40, 58, // 0.97p: Decay, Ice Storm, Nova
        44, 45, 46, 57, 73, // 1.00: castle siege skills
        67, 68, 69, 70, 71, 76, 77, // Season 1: castle siege skills of guild masters, Plasma Storm, Infinity Arrow
        210, 211, 212, 213, // Illusion Temple
        232, 233, 234, 235, 236, 237, // Season 4
        700, 701, 702, 703, 704, 705, 706, 707, 708, 709, 710, 711, 712, 713, 714, 715, // HNMO's own skills
    ];

    /// <summary>Resets the realm override.</summary>
    [TearDown]
    public void TearDown() => ClassicRules.ActiveOverride = null;

    /// <summary>
    /// The monsters and spawns of a new Classic database are the ones of the checked-in list.
    /// If this fails, a change reached Classic: keep it away from Classic, or - only when the owner wants the change there -
    /// replace the list with the file which the test wrote.
    /// </summary>
    [Test]
    public async Task ClassicMonstersAndSpawnsAreUnchangedAsync()
    {
        var provider = await CreateClassicAsync().ConfigureAwait(false);
        await AssertMonstersAreUnchangedAsync(provider).ConfigureAwait(false);
    }

    /// <summary>
    /// The update service offers a Classic database only the updates of Classic - none of Season 6, which exist for the
    /// monsters - and applying all of them leaves the monsters as they are.
    /// </summary>
    [Test]
    public async Task UpdatesOfOtherRealmsDoNotRunOnClassicAsync()
    {
        var provider = await CreateClassicAsync().ConfigureAwait(false);
        var updates = typeof(UpdatePlugInBase).Assembly.GetTypes()
            .Where(type => type is { IsAbstract: false, IsClass: true } && type.IsAssignableTo(typeof(IConfigurationUpdatePlugIn)) && type.GetConstructor(Type.EmptyTypes) is not null
                && type.GetCustomAttributes(typeof(GuidAttribute), false).Length > 0)
            .Select(type => (IConfigurationUpdatePlugIn)Activator.CreateInstance(type)!)
            .ToList();
        Assert.That(updates.OfType<MonsterValuesUpdatePlugInBase>().Count(), Is.GreaterThan(3), "The Season 6 monster updates have to be part of this test.");
        Assert.That(
            updates.OfType<MonsterValuesUpdatePlugInBase>().Where(update => update.DataInitializationKey == Version097d.DataInitialization.Id).Select(update => update.Name),
            Is.Empty,
            "Monster values of the later seasons must not be given to Classic.");

        // As if the database was created before any of the updates.
        using (var context = provider.CreateNewContext())
        {
            foreach (var installed in (await context.GetAsync<ConfigurationUpdate>().ConfigureAwait(false)).ToList())
            {
                await context.DeleteAsync(installed).ConfigureAwait(false);
            }

            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        var manager = new PlugInManager(null, new NullLoggerFactory(), null, null);
        updates.ForEach(manager.RegisterPlugInAtPlugInPoint<IConfigurationUpdatePlugIn>);
        var service = new DataUpdateService(provider, manager);
        var pending = (await service.DetermineAvailableUpdatesAsync().ConfigureAwait(false)).ToList();

        Assert.That(pending, Is.Not.Empty);
        Assert.That(pending.Select(update => update.DataInitializationKey).Distinct(), Is.EqualTo(new[] { Version097d.DataInitialization.Id }));

        await service.ApplyUpdatesAsync(pending, new Progress<(Guid CurrentUpdatingKey, bool IsCompleted)>()).ConfigureAwait(false);
        await AssertMonstersAreUnchangedAsync(provider).ConfigureAwait(false);
    }

    /// <summary>
    /// Every skill of the data which a Classic class could have is either original or known as a later one, so a new skill
    /// of a later season has to be decided here; and all skills which active Classic items give are allowed.
    /// </summary>
    [Test]
    public async Task LaterSkillsAreBlockedAndOriginalSkillsStayAsync()
    {
        var provider = await CreateClassicAsync().ConfigureAwait(false);
        using var context = provider.CreateNewContext();
        var configuration = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
        ClassicRules.ActiveOverride = true;

        var classSkills = configuration.Skills
            .Where(skill => skill.QualifiedCharacters.Any(characterClass => characterClass.IsActive))
            .ToList();
        var itemSkills = configuration.Items.Where(item => item is { IsActive: true, Skill: not null }).Select(item => item.Skill!).Distinct().ToList();

        Assert.Multiple(() =>
        {
            Assert.That(classSkills.Where(skill => !ClassicRules.IsSkillAllowed(skill.Number)).Select(skill => skill.Number), Is.EquivalentTo(LaterSkillsOfClassicClasses));
            Assert.That(classSkills.Where(skill => ClassicRules.IsSkillAllowed(skill.Number)).Select(skill => skill.Number), Is.EquivalentTo(ClassicRules.AllowedSkillNumbers));
            Assert.That(itemSkills, Is.Not.Empty);
            Assert.That(itemSkills.Where(skill => !ClassicRules.IsSkillAllowed(skill.Number)).Select(skill => skill.Name.ToString()), Is.Empty);
            Assert.That(configuration.Skills.Where(skill => skill.MasterDefinition is not null).All(skill => !ClassicRules.IsSkillAllowed(skill.Number)), Is.True);
        });
    }

    /// <summary>
    /// Classic has exactly the two class quests of Sevina; the quests of all other quest givers are blocked, also when the host
    /// switches such an NPC on.
    /// </summary>
    [Test]
    public async Task OnlyTheQuestsOfSevinaAreAllowedAsync()
    {
        const short sevina = 235;
        var provider = await CreateClassicAsync().ConfigureAwait(false);
        using var context = provider.CreateNewContext();
        var configuration = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
        ClassicRules.ActiveOverride = true;

        var quests = configuration.Monsters.SelectMany(npc => npc.Quests.Select(quest => (Npc: npc, Quest: quest))).ToList();
        var allowed = quests.Where(entry => ClassicRules.IsQuestAllowed(entry.Quest.Group, entry.Quest.Number)).ToList();

        Assert.Multiple(() =>
        {
            Assert.That(quests.Count, Is.GreaterThan(allowed.Count));
            Assert.That(allowed.Select(entry => entry.Npc.Number).Distinct(), Is.EqualTo(new[] { sevina }));
            Assert.That(allowed.Count, Is.EqualTo(quests.Count(entry => entry.Npc.Number == sevina)));
            Assert.That(configuration.Monsters.Single(npc => npc.Number == sevina).IsActive, Is.True);
            Assert.That(quests.Except(allowed).Where(entry => entry.Npc.IsActive), Is.Empty);
        });
    }

    /// <summary>
    /// A new Season 6 database (which Season 9 and Arena share) has all its skills and quests: the rules of Classic do nothing there.
    /// </summary>
    [Test]
    public async Task OtherRealmsKeepAllSkillsAndQuestsAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        await new VersionSeasonSix.DataInitialization(provider, new NullLoggerFactory()).CreateInitialDataAsync(1, false).ConfigureAwait(false);
        using var context = provider.CreateNewContext();
        var configuration = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
        ClassicRules.ActiveOverride = false;

        Assert.Multiple(() =>
        {
            Assert.That(LaterSkillsOfClassicClasses, Is.SubsetOf(configuration.Skills.Select(skill => skill.Number)));
            Assert.That(configuration.Skills.All(skill => ClassicRules.IsSkillAllowed(skill.Number)), Is.True);
            Assert.That(configuration.Monsters.SelectMany(npc => npc.Quests).All(quest => ClassicRules.IsQuestAllowed(quest.Group, quest.Number)), Is.True);
            Assert.That(ClassicRules.IsSkillComboAllowed, Is.True);
        });
    }

    private static async Task<InMemoryPersistenceContextProvider> CreateClassicAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        await new Version097d.DataInitialization(provider, new NullLoggerFactory()).CreateInitialDataAsync(1, false).ConfigureAwait(false);
        return provider;
    }

    private static async Task AssertMonstersAreUnchangedAsync(InMemoryPersistenceContextProvider provider)
    {
        using var context = provider.CreateNewContext();
        var configuration = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
        var actual = Describe(configuration).ToList();
        var actualFile = Path.Combine(TestContext.CurrentContext.WorkDirectory, "actual-" + SnapshotFileName);
        await File.WriteAllLinesAsync(actualFile, actual).ConfigureAwait(false);

        var expected = await File.ReadAllLinesAsync(Path.Combine(TestContext.CurrentContext.TestDirectory, SnapshotFileName)).ConfigureAwait(false);
        var differences = expected.Except(actual).Select(line => "- " + line)
            .Concat(actual.Except(expected).Select(line => "+ " + line))
            .Take(40)
            .ToList();
        Assert.That(differences, Is.Empty, $"Classic must stay original 0.97d. The current values are in {actualFile}.");
        Assert.That(actual, Is.EqualTo(expected));
    }

    /// <summary>
    /// One line for the values of every active monster and one for its spawns on every active map.
    /// The places of the spawns are a hash, because they would be thousands of lines.
    /// </summary>
    private static IEnumerable<string> Describe(GameConfiguration configuration)
    {
        foreach (var monster in configuration.Monsters.Where(monster => monster.IsActive).OrderBy(monster => monster.Number))
        {
            var attributes = monster.Attributes
                .Select(attribute => $"{attribute.AttributeDefinition!.Designation}={attribute.Value.ToString("R", CultureInfo.InvariantCulture)}")
                .Order(StringComparer.Ordinal);
            yield return FormattableString.Invariant($"MONSTER {monster.Number} {monster.ObjectKind} range={monster.MoveRange}/{monster.AttackRange}/{monster.ViewRange} delay={monster.MoveDelay.TotalMilliseconds}/{monster.AttackDelay.TotalMilliseconds}/{monster.RespawnDelay.TotalMilliseconds} attribute={monster.Attribute} drops={monster.NumberOfMaximumItemDrops} skill={monster.AttackSkill?.Number} | {string.Join("; ", attributes)}").TrimEnd();
        }

        foreach (var map in configuration.Maps.Where(map => map.IsActive).OrderBy(map => map.Number).ThenBy(map => map.Discriminator))
        {
            foreach (var spawns in map.MonsterSpawns.Where(spawn => spawn.MonsterDefinition is { IsActive: true }).GroupBy(spawn => spawn.MonsterDefinition!.Number).OrderBy(group => group.Key))
            {
                var places = spawns
                    .Select(spawn => FormattableString.Invariant($"{spawn.X1},{spawn.Y1},{spawn.X2},{spawn.Y2},{spawn.Direction},{spawn.Quantity},{spawn.SpawnTrigger},{spawn.WaveNumber},{spawn.MaximumHealthOverride}"))
                    .Order(StringComparer.Ordinal);
                var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join(';', places))))[..16];
                yield return FormattableString.Invariant($"SPAWN map={map.Number}/{map.Discriminator} monster={spawns.Key} areas={spawns.Count()} quantity={spawns.Sum(spawn => spawn.Quantity)} places={hash}");
            }
        }
    }
}
