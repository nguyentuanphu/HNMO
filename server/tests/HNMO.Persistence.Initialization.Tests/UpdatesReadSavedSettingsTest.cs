// <copyright file="UpdatesReadSavedSettingsTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.BannedWords;
using HNMO.GameLogic.PlugIns.Missions;
using HNMO.GameLogic.PlugIns.Onboarding;
using HNMO.Persistence.Initialization.Updates;
using HNMO.Persistence.Initialization.Updates.SeasonNine;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;

/// <summary>
/// The server saves the settings of the plug-ins with reference markers. An update which can't read them does nothing, or ends
/// the start of the server when it throws. So the settings are saved here with the handler of the server, not written by hand.
/// </summary>
[TestFixture]
internal class UpdatesReadSavedSettingsTest
{
    /// <summary>
    /// All updates of a season run with the default settings of all plug-ins, saved as the server saves them, and give the same
    /// settings as from plain ones.
    /// </summary>
    /// <param name="version">The version of the data.</param>
    /// <returns>The task.</returns>
    [TestCase("season6")]
    [TestCase("classic")]
    public async Task AllUpdatesReadTheSettingsAsTheServerSavesThemAsync(string version)
    {
        var plain = await RunAllUpdatesAsync(version, asTheServer: false).ConfigureAwait(false);
        var saved = await RunAllUpdatesAsync(version, asTheServer: true).ConfigureAwait(false);

        // An old update may not find what it corrects in a new database; only a difference comes from the settings.
        Assert.That(saved.Failed, Is.EqualTo(plain.Failed), "these updates end the start of the server");
        Assert.That(saved.Updates, Is.GreaterThan(10));
        Assert.That(saved.Settings, Has.Count.GreaterThan(50));
        Assert.That(
            saved.Settings.Where(entry => plain.Settings.TryGetValue(entry.Key, out var other) && other != entry.Value).Select(entry => entry.Key),
            Is.Empty,
            "an update changed the plain settings of these plug-ins, but not the saved ones");
    }

    /// <summary>The kit of a database from before 12 Dec 2026 gets today's weapons, also where version 1 of the update ran.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task StarterKitOfAnOlderDatabaseIsReplacedAsync()
    {
        var (provider, context, configuration) = await CreateConfigurationAsync("season6").ConfigureAwait(false);
        using var _ = context;
        var plugIn = configuration.PlugInConfigurations.Single(p => p.TypeId == typeof(OnboardingPlugIn).GUID);
        plugIn.SetConfiguration(
            new OnboardingConfiguration { StarterKit = new StarterKitConfiguration { Items = StarterKitWeaponsDefaultsUpdatePlugIn.EarlierDefaultItems() } },
            CreateReferenceHandler(provider));
        var update = new StarterKitWeaponsDefaultsUpdatePlugIn();

        await update.ApplyUpdateAsync(context, configuration).ConfigureAwait(false);

        var kit = SavedPlugInSettings.Read<OnboardingConfiguration>(plugIn)!.StarterKit.Items;
        Assert.That(kit.Select(item => (item.ClassNumber, item.Group, item.Number, item.Level)), Is.EqualTo(StarterKitConfiguration.CreateDefaultItems().Select(item => (item.ClassNumber, item.Group, item.Number, item.Level))));
        Assert.That(update.Version, Is.EqualTo(2), "version 1 is installed everywhere, without an effect");
    }

    /// <summary>The words which a host added stay when the update adds the reserved names.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OwnBannedWordsStayAsync()
    {
        var (provider, context, configuration) = await CreateConfigurationAsync("season6").ConfigureAwait(false);
        using var _ = context;
        var plugIn = configuration.PlugInConfigurations.Single(p => p.TypeId == typeof(BannedWordsPlugIn).GUID);
        plugIn.SetConfiguration(new BannedWordsConfiguration { EnglishWords = ["hostword"], ReservedEnglishWords = [], FilterChat = false }, CreateReferenceHandler(provider));

        BannedWordsPlugIn.ApplyOneTimeMigration(plugIn);

        var (_, words) = BannedWordsPlugIn.ResolveConfiguration(configuration);
        Assert.That(words.EnglishWords, Is.EqualTo(new[] { "hostword" }));
        Assert.That(words.FilterChat, Is.False);
        Assert.That(words.ReservedEnglishWords, Is.Not.Empty);
    }

    /// <summary>
    /// Settings with a reference to another object can't be read without it: the updates leave them as they are instead of
    /// losing that part.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SettingsWithAReferenceStayAsTheyAreAsync()
    {
        const string text = """{"$id":"","EnglishWords":{"$id":"","$values":["hostword"]},"WordMatchModes":{"$ref":"1"}}""";
        Assert.Throws<JsonException>(() => SavedPlugInSettings.Read<BannedWordsConfiguration>(text));

        var (_, context, configuration) = await CreateConfigurationAsync("season6").ConfigureAwait(false);
        using var _ = context;
        var plugIn = configuration.PlugInConfigurations.Single(p => p.TypeId == typeof(BannedWordsPlugIn).GUID);
        plugIn.CustomConfiguration = text;

        Assert.That(BannedWordsPlugIn.ApplyOneTimeMigration(plugIn), Is.False);
        Assert.That(plugIn.CustomConfiguration, Is.EqualTo(text));
    }

    private static async Task<(int Updates, List<string> Failed, Dictionary<string, string?> Settings)> RunAllUpdatesAsync(string version, bool asTheServer)
    {
        var (provider, context, configuration) = await CreateConfigurationAsync(version).ConfigureAwait(false);
        using var _ = context;
        var referenceHandler = asTheServer ? CreateReferenceHandler(provider) : null;
        var plugIns = new Dictionary<Guid, string>();
        foreach (var type in typeof(MissionsPlugIn).Assembly.GetTypes().Where(type => type is { IsAbstract: false, IsClass: true } && type.IsAssignableTo(typeof(ISupportDefaultCustomConfiguration)) && !type.IsAssignableTo(typeof(NpcTalkPlugInBase)) && type.GetConstructor(Type.EmptyTypes) is not null
            && type != typeof(WebsitePlugIn))) // Its default settings have a random path.
        {
            if (configuration.PlugInConfigurations.FirstOrDefault(p => p.TypeId == type.GUID) is not { } plugIn)
            {
                plugIn = context.CreateNew<PlugInConfiguration>();
                plugIn.TypeId = type.GUID;
                configuration.PlugInConfigurations.Add(plugIn);
            }

            plugIn.SetConfiguration(((ISupportDefaultCustomConfiguration)Activator.CreateInstance(type)!).CreateDefaultConfig(), referenceHandler);
            plugIns.Add(type.GUID, type.Name);
        }

        var key = version == "classic" ? Version097d.DataInitialization.Id : VersionSeasonSix.DataInitialization.Id;
        var updates = typeof(UpdatePlugInBase).Assembly.GetTypes()
            .Where(type => type is { IsAbstract: false } && type.IsAssignableTo(typeof(UpdatePlugInBase)))
            .Select(CreateUpdate)
            .Where(update => update.DataInitializationKey == key)
            .OrderBy(update => update.UpdatedAt)
            .ToList();
        var failed = new List<string>();
        foreach (var update in updates)
        {
            try
            {
                await update.ApplyUpdateAsync(context, configuration).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                failed.Add($"{update.GetType().Name}: {ex.GetType().Name} {ex.Message}");
            }
        }

        return (updates.Count, failed, configuration.PlugInConfigurations.Where(p => plugIns.ContainsKey(p.TypeId))
            .ToDictionary(p => plugIns[p.TypeId], p => p.CustomConfiguration is { Length: > 0 } text ? SavedPlugInSettings.WithoutReferences(JsonNode.Parse(text))?.ToJsonString() : null));
    }

    private static UpdatePlugInBase CreateUpdate(Type type)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        return type.GetConstructor(flags, [typeof(Func<bool>)]) is { } seasonNine
            ? (UpdatePlugInBase)seasonNine.Invoke([() => true])
            : (UpdatePlugInBase)Activator.CreateInstance(type)!;
    }

    private static ByDataSourceReferenceHandler CreateReferenceHandler(IPersistenceContextProvider provider)
        => new(new GameConfigurationDataSource(new NullLogger<GameConfigurationDataSource>(), provider));

    private static async Task<(IPersistenceContextProvider Provider, IContext Context, GameConfiguration Configuration)> CreateConfigurationAsync(string version)
    {
        var provider = new InMemoryPersistenceContextProvider();
        IDataInitializationPlugIn initialization = version == "classic"
            ? new Version097d.DataInitialization(provider, new NullLoggerFactory())
            : new VersionSeasonSix.DataInitialization(provider, new NullLoggerFactory());
        await initialization.CreateInitialDataAsync(1, false).ConfigureAwait(false);
        var context = provider.CreateNewContext();
        return (provider, context, (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single());
    }
}
