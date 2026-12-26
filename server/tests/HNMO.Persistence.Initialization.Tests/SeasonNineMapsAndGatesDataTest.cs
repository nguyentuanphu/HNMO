// <copyright file="SeasonNineMapsAndGatesDataTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using System.Collections;
using System.Globalization;
using HNMO.DataModel.Configuration;
using HNMO.Interfaces;
using HNMO.Persistence.Initialization.Properties;
using HNMO.Persistence.Initialization.Updates.SeasonNine;

/// <summary>
/// Verifies <see cref="SeasonNineMapsAndGatesUpdatePlugIn"/> adds the 10 Season 9 maps, embedded terrain data,
/// gates (417-461, 474-482), and Season 9 field spawns only in Season 9 mode, with full localization.
/// </summary>
[TestFixture]
internal class SeasonNineMapsAndGatesDataTest
{
    /// <summary>
    /// The desktop client has its own table of the entrances, because its gate file is Season 6.3's: both must be the same.
    /// </summary>
    [Test]
    public void TheDesktopClientKnowsEveryEntrance()
    {
        var folder = new System.IO.DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !System.IO.Directory.Exists(System.IO.Path.Combine(folder.FullName, "client", "src", "source")))
        {
            folder = folder.Parent;
        }

        Assert.That(folder, Is.Not.Null);
        var table = System.IO.File.ReadAllText(System.IO.Path.Combine(folder!.FullName, "client", "src", "source", "World", "MapInfra", "SeasonNineGates.h"));
        var entrances = System.Text.RegularExpressions.Regex.Matches(table, @"^    \{([\d, ]+)\},\r?$", System.Text.RegularExpressions.RegexOptions.Multiline)
            .Select(match => string.Join(' ', match.Groups[1].Value.Split(',').Select(value => value.Trim())))
            .ToList();
        var exits = SeasonNineMapsCatalog.ExitGates.ToDictionary(gate => (int)gate.Index, gate => gate.MapNumber);
        var expected = SeasonNineMapsCatalog.EnterGates
            .Select(gate => FormattableString.Invariant($"{gate.Number} {gate.MapNumber} {gate.X1} {gate.Y1} {gate.X2} {gate.Y2} {gate.TargetGateIndex} {exits[gate.TargetGateIndex]} {gate.LevelRequirement}"))
            .ToList();
        Assert.That(entrances, Is.EqualTo(expected));
    }

    /// <summary>
    /// Verifies Season 9 mode adds the 10 maps with valid 65539-byte terrains, safezones, gates, and spawns.
    /// </summary>
    [Test]
    public async Task SeasonNineModeAddsSeasonNineMapsAndGatesAsync()
    {
        var (context, config) = await TestGameConfiguration.CreateSeason6Async().ConfigureAwait(false);
        var beforeMapCount = config.Maps.Count;

        // Add synthetic Adniel (582) & Devil Fairy (586) to verify spawn wiring runs cleanly when monsters are present.
        var adniel = context.CreateNew<MonsterDefinition>();
        adniel.Number = 582;
        adniel.Designation = new LocalizedString("Element Master Adniel");
        adniel.ObjectKind = NpcObjectKind.PassiveNpc;
        config.Monsters.Add(adniel);

        var plugin = new SeasonNineMapsAndGatesUpdatePlugIn(() => true);
        await plugin.ApplyUpdateAsync(context, config).ConfigureAwait(false);

        Assert.That(config.Maps.Count, Is.EqualTo(beforeMapCount + 10));

        var chinese = CultureInfo.GetCultureInfo("zh-CN");
        var vietnamese = CultureInfo.GetCultureInfo("vi");
        var german = CultureInfo.GetCultureInfo("de");

        var acheron = config.Maps.First(m => m.Number == 91);
        var acheronWar = config.Maps.First(m => m.Number == 92);
        var debenter = config.Maps.First(m => m.Number == 95);
        var debenterWar = config.Maps.First(m => m.Number == 96);
        var ccSurvival = config.Maps.First(m => m.Number == 97);
        var itLeague1 = config.Maps.First(m => m.Number == 98);
        var itLeague2 = config.Maps.First(m => m.Number == 99);
        var uruk = config.Maps.First(m => m.Number == 100);
        var urukWar = config.Maps.First(m => m.Number == 101);
        var tormented = config.Maps.First(m => m.Number == 102);
        var dungeon = config.Maps.First(m => m.Number == 1);

        Assert.Multiple(() =>
        {
            Assert.That(acheron.Name.ValueInNeutralLanguage, Is.EqualTo("Acheron"));
            Assert.That(acheron.TerrainData, Has.Length.EqualTo(65539));
            Assert.That(acheron.SafezoneMap, Is.SameAs(acheron));
            Assert.That(acheron.ExitGates.Any(g => g.IsSpawnGate && g.X1 == 51 && g.Y1 == 190), Is.True);
            Assert.That(acheron.EnterGates.Any(g => g.Number == 435 && g.TargetGate?.Map == debenter), Is.True);
            Assert.That(acheron.EnterGates.Any(g => g.Number == 450 && g.TargetGate?.Map == uruk), Is.True);
            Assert.That(acheron.DropItemGroups, Is.Not.Empty);
            Assert.That(acheron.MonsterSpawns.Any(s => s.MonsterDefinition?.Number == 240), Is.True);
            Assert.That(acheron.MonsterSpawns.Any(s => s.MonsterDefinition?.Number == 582), Is.True);

            Assert.That(acheronWar.TerrainData, Is.EqualTo(acheron.TerrainData));
            Assert.That(acheronWar.SafezoneMap, Is.SameAs(acheronWar));
            Assert.That(debenter.TerrainData, Has.Length.EqualTo(65539));
            Assert.That(debenter.SafezoneMap, Is.SameAs(acheron));
            Assert.That(debenterWar.TerrainData, Has.Length.EqualTo(65539));
            Assert.That(ccSurvival.TerrainData, Has.Length.EqualTo(65539));
            Assert.That(itLeague1.TerrainData, Has.Length.EqualTo(65539));
            Assert.That(itLeague2.TerrainData, Has.Length.EqualTo(65539));
            Assert.That(uruk.TerrainData, Has.Length.EqualTo(65539));
            Assert.That(uruk.SafezoneMap, Is.SameAs(acheron));
            Assert.That(uruk.EnterGates.Any(g => g.Number == 452 && g.TargetGate?.Map == acheron), Is.True);
            Assert.That(uruk.EnterGates.Any(g => g.Number == 454 && g.TargetGate?.Map == uruk), Is.True);
            Assert.That(urukWar.TerrainData, Is.EqualTo(uruk.TerrainData));
            Assert.That(tormented.TerrainData, Has.Length.EqualTo(65539));

            Assert.That(dungeon.EnterGates.Any(g => g.Number == 475), Is.True);
            Assert.That(dungeon.EnterGates.Any(g => g.Number == 477), Is.True);
            Assert.That(dungeon.EnterGates.Any(g => g.Number == 479), Is.True);
            Assert.That(dungeon.EnterGates.Any(g => g.Number == 481), Is.True);

            var addedMaps = config.Maps.Where(m => m.Number >= 91).ToList();
            Assert.That(addedMaps, Has.Count.EqualTo(10));
            foreach (var map in addedMaps)
            {
                Assert.That(map.Name.GetOwnTranslation(chinese), Is.Not.Null.And.Not.Empty, map.Name.SourceKey);
                Assert.That(map.Name.GetOwnTranslation(vietnamese), Is.Not.Null.And.Not.Empty, map.Name.SourceKey);
                Assert.That(map.Name.GetOwnTranslation(german), Is.Not.Null.And.Not.Empty, map.Name.SourceKey);
            }
        });
    }

    /// <summary>
    /// Verifies every game server configuration hosts the 10 Season 9 maps (a warp to one of them needs a game server
    /// hosting it), and that running the update again, as for a database with version 1 installed, adds the missing
    /// hosting without adding a map, gate or spawn twice.
    /// </summary>
    [Test]
    public async Task SeasonNineMapsAreHostedByEveryGameServerAsync()
    {
        var (context, config) = await TestGameConfiguration.CreateSeason6Async().ConfigureAwait(false);
        var plugin = new SeasonNineMapsAndGatesUpdatePlugIn(() => true);
        Assert.That(plugin.Version, Is.EqualTo(2));
        await plugin.ApplyUpdateAsync(context, config).ConfigureAwait(false);

        var serverConfigurations = (await context.GetAsync<GameServerConfiguration>().ConfigureAwait(false)).ToList();
        Assert.That(serverConfigurations, Is.Not.Empty);
        var seasonNineNumbers = new short[] { 91, 92, 95, 96, 97, 98, 99, 100, 101, 102 };
        foreach (var serverConfiguration in serverConfigurations)
        {
            Assert.That(serverConfiguration.Maps.Select(m => m.Number), Is.SupersetOf(seasonNineNumbers));
            Assert.That(serverConfiguration.Maps.Any(m => m.Number == 0), Is.True, "Lorencia stays hosted");
        }

        // A database where version 1 ran: the maps exist but no game server hosts them.
        foreach (var serverConfiguration in serverConfigurations)
        {
            foreach (var map in serverConfiguration.Maps.Where(m => m.Number >= 91).ToList())
            {
                serverConfiguration.Maps.Remove(map);
            }
        }

        var mapCount = config.Maps.Count;
        var acheron = config.Maps.First(m => m.Number == 91);
        var (exitGates, enterGates, spawns) = (acheron.ExitGates.Count, acheron.EnterGates.Count, acheron.MonsterSpawns.Count);
        await plugin.ApplyUpdateAsync(context, config).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            foreach (var serverConfiguration in serverConfigurations)
            {
                Assert.That(serverConfiguration.Maps.Select(m => m.Number), Is.SupersetOf(seasonNineNumbers));
                Assert.That(serverConfiguration.Maps.Count(m => m.Number == 91), Is.EqualTo(1));
            }

            Assert.That(config.Maps.Count, Is.EqualTo(mapCount));
            Assert.That(acheron.ExitGates.Count, Is.EqualTo(exitGates));
            Assert.That(acheron.EnterGates.Count, Is.EqualTo(enterGates));
            Assert.That(acheron.MonsterSpawns.Count, Is.EqualTo(spawns));
        });
    }

    /// <summary>
    /// Verifies Season 6 mode leaves maps and gates unchanged and records the update installed.
    /// </summary>
    [Test]
    public async Task SeasonSixModeLeavesMapsUnchangedAsync()
    {
        var (context, config) = await TestGameConfiguration.CreateSeason6Async().ConfigureAwait(false);
        var beforeMapCount = config.Maps.Count;
        var dungeonGateCount = config.Maps.First(m => m.Number == 1).EnterGates.Count;
        var plugin = new SeasonNineMapsAndGatesUpdatePlugIn(() => false);

        Assert.That(plugin.RunsOnNewDatabase, Is.False);
        await plugin.ApplyUpdateAsync(context, config).ConfigureAwait(false);

        Assert.That(config.Maps.Count, Is.EqualTo(beforeMapCount));
        Assert.That(config.Maps.First(m => m.Number == 1).EnterGates.Count, Is.EqualTo(dungeonGateCount));
        var entries = await context.GetAsync<ConfigurationUpdate>().ConfigureAwait(false);
        Assert.That(entries.Any(e => e.Key == plugin.Key && e.InstalledAt is not null), Is.True);
    }

    /// <summary>
    /// Verifies every SeasonNineMapNames resource key has non-empty translations in vi, de, zh-CN.
    /// </summary>
    [Test]
    public void SeasonNineMapNameResourcesAreComplete()
    {
        ConfigurationNameSources.Register();
        var neutralKeys = SeasonNineMapNames.ResourceManager.GetResourceSet(CultureInfo.InvariantCulture, true, false)!
            .Cast<DictionaryEntry>()
            .Select(e => (string)e.Key)
            .ToArray();
        Assert.That(neutralKeys, Has.Length.EqualTo(10));

        foreach (var cultureName in new[] { "vi", "de", "zh-CN" })
        {
            var culture = CultureInfo.GetCultureInfo(cultureName);
            foreach (var key in neutralKeys)
            {
                Assert.That(SeasonNineMapNames.ResourceManager.GetString(key, culture), Is.Not.Null.And.Not.Empty, $"{key} ({cultureName})");
            }
        }
    }

    /// <summary>
    /// Verifies that the two NPCs without a function leave their maps on an existing database, that an NPC which the host
    /// moved or gave a window stays, and that a new database doesn't get them.
    /// </summary>
    /// <param name="hostChange">What the host changed at the first NPC.</param>
    /// <param name="stays">Whether the first NPC stays.</param>
    /// <returns>A task.</returns>
    [TestCase("nothing", false)]
    [TestCase("moved", true)]
    [TestCase("window", true)]
    public async Task IdleNpcsLeaveTheirMapsAsync(string hostChange, bool stays)
    {
        var (context, config) = await TestGameConfiguration.CreateSeason6Async().ConfigureAwait(false);
        MonsterDefinition AddNpc(short number)
        {
            var npc = context.CreateNew<MonsterDefinition>();
            npc.Number = number;
            npc.Designation = new LocalizedString("NPC");
            npc.ObjectKind = NpcObjectKind.PassiveNpc;
            config.Monsters.Add(npc);
            return npc;
        }

        var deruvish = AddNpc(581);
        var ellin = AddNpc(669);
        var adniel = AddNpc(582);
        await new SeasonNineMapsAndGatesUpdatePlugIn(() => true).ApplyUpdateAsync(context, config).ConfigureAwait(false);
        var acheron = config.Maps.First(m => m.Number == 91);
        var market = config.Maps.First(m => m.Number == 79);
        bool IsOn(GameMapDefinition map, MonsterDefinition npc) => map.MonsterSpawns.Any(s => s.MonsterDefinition == npc);
        Assert.That(IsOn(acheron, deruvish) || IsOn(market, ellin), Is.False, "new database");

        void AddSpawn(GameMapDefinition map, MonsterDefinition npc, byte x, byte y)
        {
            var area = context.CreateNew<MonsterSpawnArea>();
            area.GameMap = map;
            area.MonsterDefinition = npc;
            area.X1 = area.X2 = x;
            area.Y1 = area.Y2 = y;
            area.Quantity = 1;
            map.MonsterSpawns.Add(area);
        }

        AddSpawn(acheron, deruvish, hostChange == "moved" ? (byte)30 : (byte)29, 210);
        AddSpawn(market, ellin, 113, 132);
        if (hostChange == "window")
        {
            deruvish.NpcWindow = NpcWindow.LegacyQuest;
        }

        var update = new SeasonNineIdleNpcsUpdatePlugIn(() => true);
        await update.ApplyUpdateAsync(context, config).ConfigureAwait(false);
        await update.ApplyUpdateAsync(context, config).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(IsOn(acheron, deruvish), Is.EqualTo(stays));
            Assert.That(IsOn(market, ellin), Is.False);
            Assert.That(IsOn(acheron, adniel), Is.True);
            Assert.That(config.Monsters, Does.Contain(deruvish));
        });
    }
}
