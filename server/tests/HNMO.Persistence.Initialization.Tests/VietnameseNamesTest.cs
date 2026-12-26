// <copyright file="VietnameseNamesTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.Interfaces;
using HNMO.Persistence.Initialization.Captions;
using HNMO.Persistence.Initialization.Updates;
using HNMO.Persistence.Initialization.Updates.SeasonNine;
using HNMO.Persistence.InMemory;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// The Vietnamese names are the same on the server and in both games, and existing databases get corrected names
/// unless the host changed them.
/// </summary>
[TestFixture]
[NonParallelizable]
internal class VietnameseNamesTest
{
    private static readonly string[] Seasons = ["s6", "s9", "arena", "classic"];

    // Monsters which share one entry in the games, under a name for all of them: two guards of a town, and the two Berserkers.
    private static readonly int[] SharedNames = [247, 249, 435];

    private static readonly CultureInfo Vietnamese = CultureInfo.GetCultureInfo("vi");

    /// <summary>Every kind of database has exactly one such update, which isn't left to the host.</summary>
    [Test]
    public void EveryDatabaseHasTheUpdate()
    {
        UpdateVietnameseNamesUpdatePlugInBase[] updates =
            [new UpdateVietnameseNamesUpdatePlugIn075(), new UpdateVietnameseNamesUpdatePlugIn095d(), new UpdateVietnameseNamesUpdatePlugIn097d(), new UpdateVietnameseNamesUpdatePlugInSeason6()];
        Assert.That(updates.Select(update => update.DataInitializationKey), Is.EquivalentTo(new[] { "0.75", "0.95d", "0.97d", "season6" }));
        Assert.That(updates.Select(update => update.Key).Distinct().Count(), Is.EqualTo(updates.Length));
        Assert.That(updates.All(update => update.IsMandatory), Is.True);
    }

    /// <summary>An old name is corrected, a name which the host changed stays, and a second run changes nothing.</summary>
    /// <param name="season">The season.</param>
    /// <returns>The task.</returns>
    [TestCaseSource(nameof(Seasons))]
    public async Task OldNamesAreCorrectedAndOwnNamesStayAsync(string season)
    {
        var (context, game) = await CreateAsync(season).ConfigureAwait(false);
        using var _ = context;
        var bolt = game.Items.First(item => item is { Group: 4, Number: 7 });
        var kris = game.Items.First(item => item is { Group: 0, Number: 0 });
        var apple = game.Items.First(item => item is { Group: 14, Number: 0 });
        var correct = bolt.Name;
        Assert.That(correct.GetOwnTranslation(Vietnamese), Is.EqualTo("Mũi tên nỏ"));
        bolt.Name = bolt.Name.WithTranslation(Vietnamese, "bu lông").WithSourceStamp();
        kris.Name = kris.Name.WithTranslation(Vietnamese, "Dao của tôi");
        apple.Name = new LocalizedString("My Apple");
        UpdateVietnameseNamesUpdatePlugInBase update = season == "classic" ? new UpdateVietnameseNamesUpdatePlugIn097d() : new UpdateVietnameseNamesUpdatePlugInSeason6();

        await update.ApplyUpdateAsync(context, game).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(bolt.Name, Is.EqualTo(correct));
            Assert.That(bolt.Name.IsUnchangedSinceSourceStamp, Is.True, "the next correction reaches it too");
            Assert.That(kris.Name.GetOwnTranslation(Vietnamese), Is.EqualTo("Dao của tôi"));
            Assert.That(apple.Name, Is.EqualTo(new LocalizedString("My Apple")));
            Assert.That(ConfigurationCaptions.UpdateUnchangedCaptions(game, Vietnamese), Is.Zero);
        });
    }

    /// <summary>
    /// Existing databases get the unified Vietnamese name for Gemstone (<c>Đá Nguyên Thủy</c>),
    /// while a host's own customized text stays untouched.
    /// </summary>
    /// <param name="season">The season.</param>
    /// <returns>The task.</returns>
    [TestCaseSource(nameof(Seasons))]
    public async Task GemstoneGetsConsistentNameAndOwnTextStaysAsync(string season)
    {
        var (context, game) = await CreateAsync(season).ConfigureAwait(false);
        using var _ = context;
        var gemstone = game.Items.First(item => item is { Group: 14, Number: 41 });
        var bundled = game.Items.First(item => item is { Group: 12, Number: 139 });
        var expected = gemstone.Name;
        Assert.That(expected.GetOwnTranslation(Vietnamese), Is.EqualTo("Đá Nguyên Thủy"));
        Assert.That(bundled.Name.GetOwnTranslation(Vietnamese), Is.EqualTo("Gói Đá Nguyên Thủy"));

        gemstone.Name = gemstone.Name.WithTranslation(Vietnamese, "Đá quý").WithSourceStamp();
        bundled.Name = bundled.Name.WithTranslation(Vietnamese, "Đá tự đặt");

        ConsistentVietnameseNamesUpdatePlugInBase update = season == "classic"
            ? new ConsistentVietnameseNamesUpdatePlugIn097d()
            : new ConsistentVietnameseNamesUpdatePlugInSeason6();
        await update.ApplyUpdateAsync(context, game).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(gemstone.Name, Is.EqualTo(expected));
            Assert.That(bundled.Name.GetOwnTranslation(Vietnamese), Is.EqualTo("Đá tự đặt"));
        });
    }

    /// <summary>
    /// The drop groups of tickets with several levels have the name of the ticket. In older databases the level stood behind
    /// the stamp of the texts and kept corrected names away; the update corrects that and leaves the texts of the host alone.
    /// </summary>
    /// <param name="season">The season.</param>
    /// <returns>The task.</returns>
    [TestCaseSource(nameof(Seasons))]
    public async Task DropGroupsOfTicketsFollowTheirNamesAsync(string season)
    {
        var (context, game) = await CreateAsync(season).ConfigureAwait(false);
        using var _ = context;
        Assert.That(game.DropItemGroups.Select(g => g.Description.Value ?? string.Empty), Has.None.Match(@"@stamp=[0-9a-f]{8}.+$"));
        var eyes = game.DropItemGroups.Where(g => g.PossibleItems.Any(i => i is { Group: 14, Number: 17 }) && g.ItemLevel is not null).OrderBy(g => g.ItemLevel).ToList();
        Assert.That(eyes, Has.Count.GreaterThan(3));
        var name = eyes[0].PossibleItems.Single().Name;
        Assert.That(eyes.Select(g => g.Description), Is.All.EqualTo(name));

        // As older versions wrote it, with the older Vietnamese name.
        var older = name.WithTranslation(Vietnamese, "Mắt cũ").WithSourceStamp();
        eyes.ForEach(g => g.Description = older + "+" + g.ItemLevel);
        var own = new LocalizedString(older.WithTranslation(Vietnamese, "Tên của tôi").Value + "+2");
        eyes[1].Description = own;
        UpdateVietnameseNamesUpdatePlugInBase update = season == "classic" ? new UpdateVietnameseNamesUpdatePlugIn097d() : new UpdateVietnameseNamesUpdatePlugInSeason6();

        await update.ApplyUpdateAsync(context, game).ConfigureAwait(false);

        Assert.That(eyes[1].Description, Is.EqualTo(own), "the host's own text stays");
        eyes.RemoveAt(1);
        Assert.That(eyes.Select(g => g.Description), Is.All.EqualTo(name));
    }

    /// <summary>The games show the items under the names of the server.</summary>
    /// <param name="season">The season.</param>
    /// <returns>The task.</returns>
    [TestCaseSource(nameof(Seasons))]
    public async Task ItemsHaveTheSameNamesInTheGamesAsync(string season)
    {
        var (context, game) = await CreateAsync(season).ConfigureAwait(false);
        using var _ = context;
        var names = new Dictionary<(int Group, int Number), string?>();
        foreach (var file in Directory.EnumerateFiles(Path.Combine(GameData(), "Items"), "Group*.json"))
        {
            using var document = JsonDocument.Parse(await File.ReadAllTextAsync(file).ConfigureAwait(false));
            var group = document.RootElement.GetProperty("group").GetInt32();
            foreach (var item in document.RootElement.GetProperty("items").EnumerateArray().Where(item => item.TryGetProperty("name", out var _)))
            {
                names[(group, item.GetProperty("number").GetInt32())] = VietnameseOf(item);
            }
        }

        var different = game.Items
            .Where(item => names.ContainsKey((item.Group, item.Number)) && item is not { Group: 14, Number: 7 }) // one name for the two siege potions
            .Select(item => (item.Group, item.Number, Server: FirstName(item.Name), Game: names[(item.Group, item.Number)]))
            .Where(item => item.Server != item.Game)
            .Select(item => $"{item.Group}:{item.Number} server '{item.Server}', game '{item.Game}'");
        Assert.That(different, Is.Empty);
    }

    /// <summary>The games show the monsters under the names of the server.</summary>
    /// <param name="season">The season.</param>
    /// <returns>The task.</returns>
    [TestCaseSource(nameof(Seasons))]
    public async Task MonstersHaveTheSameNamesInTheGamesAsync(string season)
    {
        var (context, game) = await CreateAsync(season).ConfigureAwait(false);
        using var _ = context;
        var names = new Dictionary<int, string?>();
        string[] files = season == "s9" ? ["Monsters/Monsters.json", "Monsters/Season9/Monsters.json"] : ["Monsters/Monsters.json"];
        foreach (var file in files)
        {
            using var document = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(GameData(), file)).ConfigureAwait(false));
            foreach (var monster in document.RootElement.GetProperty("monsters").EnumerateArray().Where(monster => monster.TryGetProperty("name", out var _)))
            {
                foreach (var number in monster.GetProperty("numbers").EnumerateArray())
                {
                    names[number.GetProperty("number").GetInt32()] = VietnameseOf(monster);
                }
            }
        }

        var different = game.Monsters
            .Where(monster => names.ContainsKey(monster.Number))
            .Select(monster => (monster.Number, Server: NameOf(monster.Designation), Game: names[monster.Number]))
            .Where(monster => monster.Server != monster.Game && WithoutNumber(monster.Server) != monster.Game && !SharedNames.Contains(monster.Number))
            .Select(monster => $"{monster.Number} server '{monster.Server}', game '{monster.Game}'");
        Assert.That(different, Is.Empty);
    }

    private static string NameOf(LocalizedString name) => name.GetOwnTranslation(Vietnamese) is { Length: > 0 } own ? own : name.ValueInNeutralLanguage;

    // An item with other names at higher levels has them all in its name; its entry in the games has the first one.
    private static string FirstName(LocalizedString name) => NameOf(name).Split(';')[0];

    // The numbered monsters of an event's levels share one entry in the games, and a gate to Kalima shows no owner there.
    private static string WithoutNumber(string name) =>
        name.EndsWith(" của {0}", StringComparison.Ordinal) ? name[..^" của {0}".Length] : name.TrimEnd("0123456789".ToCharArray()).TrimEnd();

    private static string? VietnameseOf(JsonElement entry)
    {
        var name = entry.GetProperty("name");
        return name.TryGetProperty("vi", out var own) ? own.GetString() : name.GetProperty("en").GetString();
    }

    private static string GameData([CallerFilePath] string path = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(path)!, "..", "..", "..", "client", "src", "bin", "Data"));

    // Arena runs on Season 6 data, Season 9 on Season 6 data with its own items and monsters added.
    private static async Task<(IContext Context, GameConfiguration Game)> CreateAsync(string season)
    {
        var provider = new InMemoryPersistenceContextProvider();
        DataInitializationBase initialization = season == "classic"
            ? new Version097d.DataInitialization(provider, new NullLoggerFactory())
            : new VersionSeasonSix.DataInitialization(provider, new NullLoggerFactory());
        await initialization.CreateInitialDataAsync(1, true).ConfigureAwait(false);
        var context = provider.CreateNewContext();
        var game = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();
        if (season == "s9")
        {
            await new SeasonNineOnlyItemsUpdatePlugIn(() => true).ApplyUpdateAsync(context, game).ConfigureAwait(false);
            await new SeasonNineMonstersUpdatePlugIn(() => true).ApplyUpdateAsync(context, game).ConfigureAwait(false);
        }

        return (context, game);
    }
}
