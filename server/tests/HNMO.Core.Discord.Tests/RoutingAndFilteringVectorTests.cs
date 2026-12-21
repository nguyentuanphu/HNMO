// <copyright file="RoutingAndFilteringVectorTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.Discord.Tests;

using System.ComponentModel;
using System.IO;
using System.Text.Json;
using HNMO.DataModel.Entities;
using HNMO.Interfaces;

/// <summary>
/// Verifies all 96 vectors in <c>routing-and-filtering.json</c>, including all 4 realms (<c>s6</c>, <c>s9</c>, <c>arena</c>, <c>classic</c>).
/// </summary>
[TestFixture]
public sealed class RoutingAndFilteringVectorTests
{
    /// <summary>Executes all 72 delivery route matrix vectors.</summary>
    [Test]
    public void DeliveryRouteVectorsMatchSpec()
    {
        using var doc = TestSupport.LoadVector("routing-and-filtering.json");
        var vectors = doc.RootElement.GetProperty("deliveryRoutes");
        Assert.That(vectors.GetArrayLength(), Is.EqualTo(72));

        foreach (var item in vectors.EnumerateArray())
        {
            var useBot = item.GetProperty("useBot").ValueKind == JsonValueKind.Null ? (bool?)null : item.GetProperty("useBot").GetBoolean();
            var botState = Enum.Parse<ServerState>(item.GetProperty("botState").GetString()!);
            var disabled = item.GetProperty("categoryDisabled").GetBoolean();
            var hasBotChannel = item.GetProperty("hasBotChannel").GetBoolean();
            var hasWebhook = item.GetProperty("hasWebhook").GetBoolean();

            var settings = new DiscordSettings { UseBot = useBot };
            if (disabled)
            {
                settings.DisabledNotifications.Add(DiscordChannelCategory.Events);
            }

            if (hasWebhook)
            {
                settings.Webhooks[DiscordChannelCategory.Events] = TestSupport.FakeWebhookUrl;
            }

            var fakeBot = new StubManageableBot(botState);
            var route = DiscordDeliveryRoute.Resolve(settings, DiscordChannelCategory.Events, fakeBot, _ => hasBotChannel ? 42UL : null);

            var expectedChannel = item.GetProperty("resolvedChannelId").ValueKind == JsonValueKind.Null ? (ulong?)null : item.GetProperty("resolvedChannelId").GetUInt64();
            var expectedWebhook = item.GetProperty("resolvedWebhook").ValueKind == JsonValueKind.Null ? null : TestSupport.FakeWebhookUrl;
            Assert.That(route.ChannelId, Is.EqualTo(expectedChannel));
            Assert.That(route.WebhookUrl, Is.EqualTo(expectedWebhook));
        }
    }

    /// <summary>Executes both channel routing precedence vectors.</summary>
    [Test]
    public void ChannelRoutingVectorsMatchSpec()
    {
        using var doc = TestSupport.LoadVector("routing-and-filtering.json");
        var vectors = doc.RootElement.GetProperty("channelRouting");
        Assert.That(vectors.GetArrayLength(), Is.EqualTo(2));

        var layout = DiscordServerLayout.LoadDefault();
        var discovered = new Dictionary<string, ulong>
        {
            ["events"] = 10UL,
            ["server-status"] = 20UL,
            ["world-chat"] = 30UL,
            ["staff-alerts"] = 40UL,
        };

        foreach (var item in vectors.EnumerateArray())
        {
            var scenario = item.GetProperty("scenario").GetString()!;
            var botSettings = new DiscordBotSettings();
            if (scenario == "explicit-override")
            {
                botSettings.Channels[DiscordChannelCategory.Events] = 99UL;
                botSettings.StatusChannelId = 88UL;
                discovered.Remove("staff-alerts");
            }

            var routing = DiscordChannelRouting.Build(layout, discovered, botSettings);
            var expectedCats = item.GetProperty("categories");
            foreach (var cat in Enum.GetValues<DiscordChannelCategory>())
            {
                var prop = expectedCats.GetProperty(cat.ToString());
                var expected = prop.ValueKind == JsonValueKind.Null ? (ulong?)null : prop.GetUInt64();
                Assert.That(routing.GetChannelId(cat), Is.EqualTo(expected), $"{scenario}:{cat}");
            }

            Assert.That(routing.StatusChannelId, Is.EqualTo(item.GetProperty("statusChannelId").GetUInt64()), scenario);
            Assert.That(routing.WorldChatChannelId, Is.EqualTo(item.GetProperty("worldChatChannelId").GetUInt64()), scenario);
        }
    }

    /// <summary>Executes all 5 role hierarchy vectors.</summary>
    [Test]
    public void RoleHierarchyVectorsMatchSpec()
    {
        using var doc = TestSupport.LoadVector("routing-and-filtering.json");
        var vectors = doc.RootElement.GetProperty("roleHierarchy");
        Assert.That(vectors.GetArrayLength(), Is.EqualTo(5));

        foreach (var item in vectors.EnumerateArray())
        {
            var scenario = item.GetProperty("scenario").GetString()!;
            IReadOnlyList<DiscordRoleDescriptor> roles;
            IReadOnlySet<ulong> botIds;
            switch (scenario)
            {
                case "bot-above":
                    roles = [new(10, "Bot", 5), new(20, "Linked Player", 3)];
                    botIds = new HashSet<ulong> { 10 };
                    break;
                case "target-above":
                    roles = [new(10, "Bot", 3), new(20, "Linked Player", 5)];
                    botIds = new HashSet<ulong> { 10 };
                    break;
                case "same-pos-bot-older":
                    roles = [new(5, "Bot", 3), new(20, "Linked Player", 3)];
                    botIds = new HashSet<ulong> { 5 };
                    break;
                case "same-pos-target-older":
                    roles = [new(20, "Bot", 3), new(5, "Linked Player", 3)];
                    botIds = new HashSet<ulong> { 20 };
                    break;
                case "missing-role":
                    roles = [new(10, "Bot", 5)];
                    botIds = new HashSet<ulong> { 10 };
                    break;
                default:
                    throw new InvalidOperationException(scenario);
            }

            Assert.That(DiscordRoleHierarchy.Check(roles, botIds, "Linked Player").ToString(), Is.EqualTo(item.GetProperty("state").GetString()), scenario);
        }
    }

    /// <summary>Executes all 5 layout validation vectors with exact error text.</summary>
    [Test]
    public void LayoutValidationVectorsMatchSpec()
    {
        using var doc = TestSupport.LoadVector("routing-and-filtering.json");
        var vectors = doc.RootElement.GetProperty("layoutValidation");
        Assert.That(vectors.GetArrayLength(), Is.EqualTo(5));

        foreach (var item in vectors.EnumerateArray())
        {
            var id = item.GetProperty("Id").GetString()!;
            var json = id switch
            {
                "empty-roles-cats" => """{"roles":[],"categories":[]}""",
                "missing-key-name" => """{"roles":[{"key":"","name":""}],"categories":[]}""",
                "duplicate-key-ci" => """{"roles":[],"categories":[{"key":"c","name":"C","channels":[{"key":"x","name":"a"},{"key":"X","name":"b"}]}]}""",
                "duplicate-name-ci" => """{"roles":[],"categories":[{"key":"c","name":"C","channels":[{"key":"x","name":"chat"},{"key":"y","name":"Chat"}]}]}""",
                "unknown-visibleTo-role" => """{"roles":[],"categories":[{"key":"staff","name":"Staff","visibleTo":["gm"],"channels":[]}]}""",
                _ => throw new InvalidOperationException(id),
            };

            if (item.GetProperty("valid").GetBoolean())
            {
                Assert.DoesNotThrow(() => DiscordServerLayout.Parse(json), id);
            }
            else
            {
                var ex = Assert.Throws<InvalidOperationException>(() => DiscordServerLayout.Parse(json), id);
                Assert.That(ex!.Message, Is.EqualTo(item.GetProperty("error").GetString()), id);
            }
        }

        // Comments, trailing commas, case-insensitive keys, and secondary-realm override lookup work cleanly.
        var tempDir = Path.Combine(Path.GetTempPath(), "hnmo-layout-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(tempDir, "s9"));
        try
        {
            var basePath = Path.Combine(tempDir, "custom.json");
            var s9Path = Path.Combine(tempDir, "s9", "custom.json");
            File.WriteAllText(basePath, """{"roles":[{"key":"gm","name":"BaseGM"}],"categories":[]}""");
            File.WriteAllText(
                s9Path,
                """
                {
                  // comment allowed
                  "ROLES": [ { "KEY": "gm", "NAME": "S9GM", "isHoisted": true, }, ],
                  "categories": [ { "key": "info", "name": "Info", "channels": [ { "key": "ev", "name": "events", "notifications": [ "Events", ], }, ], }, ],
                }
                """);

            var s6Loaded = DiscordServerLayout.LoadFromFile(basePath, DiscordRealmProfile.ForSeason("s6"));
            var s9Loaded = DiscordServerLayout.LoadFromFile(basePath, DiscordRealmProfile.ForSeason("s9"));
            Assert.That(s6Loaded.GetRoleName("GM"), Is.EqualTo("BaseGM"));
            Assert.That(s9Loaded.GetRoleName("gm"), Is.EqualTo("S9GM"));
            Assert.That(s9Loaded.Categories.Single().Channels.Single().Notifications, Is.EqualTo(new[] { DiscordChannelCategory.Events }));
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    /// <summary>Executes the channel adoption discovery vector (private category fail-closed).</summary>
    [Test]
    public void FindChannelsAdoptionVectorMatchesSpec()
    {
        using var doc = TestSupport.LoadVector("routing-and-filtering.json");
        var expected = doc.RootElement.GetProperty("findChannelsAdoption");
        var layout = DiscordServerLayout.LoadDefault();
        DiscordExistingChannel[] categories = [new(100, "Info", null, false), new(200, "Community", null, false), new(300, "Staff", null, false)];
        DiscordExistingChannel[] channels =
        [
            new(1, "server-status", null, false),
            new(2, "server-status", 100, false),
            new(4, "world-news", null, false),
            new(6, "gm-commands", 300, false), // public imposter must be skipped!
            new(7, "gm-commands", 300, true),
        ];

        var found = DiscordServerProvisioner.FindChannels(layout, categories, channels);
        foreach (var prop in expected.EnumerateObject())
        {
            Assert.That(found[prop.Name], Is.EqualTo(prop.Value.GetUInt64()), prop.Name);
        }
    }

    /// <summary>Executes notifier filtering and 1-hour minute-bucket deduplication scenario (5 emitted embeds).</summary>
    [Test]
    public async Task NotifierFilteringAndDedupVectorMatchesSpecAsync()
    {
        using var doc = TestSupport.LoadVector("routing-and-filtering.json");
        var expected = doc.RootElement.GetProperty("notifierFilteringAndDedup");

        var settings = new DiscordSettings
        {
            Language = "en",
            EventAnnouncingServerIds = [0],
            MaximumQueuedMessages = 100,
        };

        var emitted = new List<DiscordEmbed>();
        using var webhookClient = new DiscordWebhookClient();
        var formatter = new DiscordMessageFormatter(DiscordLocalization.ResolveCulture("en"));
        await using var notifier = new DiscordNotifier(
            settings,
            formatter,
            bot: new StubManageableBot(ServerState.Started),
            resolveBotChannelId: _ => 55UL,
            sendBotBatchAsync: (_, batch, _) =>
            {
                emitted.AddRange(batch);
                return ValueTask.CompletedTask;
            },
            webhookClient,
            id => id == 0 ? "GS0" : "GS1");

        var t0 = TestSupport.FixedUtc;
        // 1. Boss kill on server 1 (not filtered by EventAnnouncingServerIds).
        Assert.That(await notifier.NotifyAsync(new BossKilledEvent(1, t0, "Hero", "Kundun", "Kalima")).ConfigureAwait(false), Is.True);
        // 2. Filtered Blood Castle on server 1 (dropped).
        Assert.That(await notifier.NotifyAsync(new MiniGameEntranceOpenedEvent(1, t0, "BloodCastle", "Blood Castle", 1, t0.AddMinutes(5))).ConfigureAwait(false), Is.False);
        // 3. Blood Castle level 1 on server 0 (emitted).
        Assert.That(await notifier.NotifyAsync(new MiniGameEntranceOpenedEvent(0, t0, "BloodCastle", "Blood Castle", 1, t0.AddMinutes(5))).ConfigureAwait(false), Is.True);
        // 4. Blood Castle level 2 same minute bucket (deduped).
        Assert.That(await notifier.NotifyAsync(new MiniGameEntranceOpenedEvent(0, t0, "BloodCastle", "Blood Castle", 2, t0.AddMinutes(5).AddSeconds(30))).ConfigureAwait(false), Is.False);
        // 5. Blood Castle next minute bucket (emitted).
        Assert.That(await notifier.NotifyAsync(new MiniGameEntranceOpenedEvent(0, t0, "BloodCastle", "Blood Castle", 1, t0.AddMinutes(6))).ConfigureAwait(false), Is.True);
        // 6. Devil Square same time (different type -> emitted).
        Assert.That(await notifier.NotifyAsync(new MiniGameEntranceOpenedEvent(0, t0, "DevilSquare", "Devil Square", 1, t0.AddMinutes(5))).ConfigureAwait(false), Is.True);
        // 7. Blood Castle after 1h+1m (entry purged -> emitted again).
        Assert.That(await notifier.NotifyAsync(new MiniGameEntranceOpenedEvent(0, t0.AddMinutes(61), "BloodCastle", "Blood Castle", 1, t0.AddMinutes(5))).ConfigureAwait(false), Is.True);

        await notifier.DisposeAsync().ConfigureAwait(false);
        Assert.That(emitted.Count, Is.EqualTo(expected.GetProperty("emittedCount").GetInt32()));
        var expectedTitles = expected.GetProperty("titles").EnumerateArray().Select(static x => x.GetString()).ToArray();
        var expectedFooters = expected.GetProperty("footers").EnumerateArray().Select(static x => x.GetString()).ToArray();
        Assert.That(emitted.Select(static e => e.Title).ToArray(), Is.EqualTo(expectedTitles));
        Assert.That(emitted.Select(static e => e.Footer).ToArray(), Is.EqualTo(expectedFooters));
    }

    /// <summary>Executes all 6 realm isolation vectors and 4 shared-store binding isolation vectors.</summary>
    [Test]
    public async Task RealmIsolationAndSharedStoreBindingVectorsMatchSpecAsync()
    {
        using var doc = TestSupport.LoadVector("routing-and-filtering.json");
        var realmVectors = doc.RootElement.GetProperty("realmIsolation");
        Assert.That(realmVectors.GetArrayLength(), Is.EqualTo(6));

        foreach (var item in realmVectors.EnumerateArray())
        {
            var raw = item.GetProperty("rawSeason").ValueKind == JsonValueKind.Null ? null : item.GetProperty("rawSeason").GetString();
            if (item.TryGetProperty("throws", out _))
            {
                var ex = Assert.Throws<ArgumentException>(() => DiscordRealmProfile.ForSeason(raw));
                Assert.That(ex!.Message, Is.EqualTo(item.GetProperty("error").GetString()));
                continue;
            }

            var profile = DiscordRealmProfile.ForSeason(raw);
            Assert.That(profile.SeasonKey, Is.EqualTo(item.GetProperty("parsedSeason").GetString()));
            Assert.That(profile.SeasonLabel, Is.EqualTo(item.GetProperty("seasonLabel").GetString()));
            Assert.That(profile.GuildChatProvider, Is.EqualTo(item.GetProperty("bindingProvider").GetString()));
            Assert.That(profile.BotDescription, Is.EqualTo(item.GetProperty("botDescription").GetString()));
            var savePath = profile.GetLayoutSavePath("save/discord-layout.json").Replace('\\', '/');
            Assert.That(savePath, Is.EqualTo(item.GetProperty("saveFileExample").GetString()));
        }

        // Shared store isolation across s6, s9, arena, classic.
        var ctx = new TestSupport.FakeDiscordPlayerContext();
        var shared = doc.RootElement.GetProperty("sharedStoreBindingCounts");
        foreach (var prop in shared.EnumerateObject())
        {
            var store = new GuildChatBindingStore(() => ctx, DiscordRealmProfile.ForSeason(prop.Name));
            foreach (var entry in prop.Value.EnumerateArray())
            {
                var guildId = Guid.Parse(entry.GetProperty("GuildId").GetString()!);
                var channelId = ulong.Parse(entry.GetProperty("ExternalChannelId").GetString()!);
                var (result, _) = await store.BindAsync(guildId, GuildChatScope.Guild, 1UL, channelId, true, "GM").ConfigureAwait(false);
                Assert.That(result, Is.EqualTo(DiscordChatBindResult.Success));
            }
        }

        foreach (var prop in shared.EnumerateObject())
        {
            var store = new GuildChatBindingStore(() => ctx, DiscordRealmProfile.ForSeason(prop.Name));
            var rows = await store.ReloadAsync().ConfigureAwait(false);
            Assert.That(rows.Count, Is.EqualTo(1), prop.Name);
            var expectedEntry = prop.Value[0];
            Assert.That(rows[0].Provider, Is.EqualTo(expectedEntry.GetProperty("Provider").GetString()));
            Assert.That(rows[0].GuildId, Is.EqualTo(Guid.Parse(expectedEntry.GetProperty("GuildId").GetString()!)));
            Assert.That(rows[0].ExternalChannelId, Is.EqualTo(expectedEntry.GetProperty("ExternalChannelId").GetString()));
        }
    }

    private sealed class StubManageableBot : IManageableServer
    {
        public StubManageableBot(ServerState state)
        {
            this.ServerState = state;
        }

        public event PropertyChangedEventHandler? PropertyChanged
        {
            add { }
            remove { }
        }

        public int Id => 0;

        public Guid ConfigurationId => Guid.Empty;

        public string Description => "Stub";

        public ServerType Type => ServerType.Discord;

        public ServerState ServerState { get; }

        public int MaximumConnections => int.MaxValue;

        public int CurrentConnections => 0;

        public ValueTask StartAsync() => ValueTask.CompletedTask;

        public ValueTask ShutdownAsync() => ValueTask.CompletedTask;

        public Task StartAsync(System.Threading.CancellationToken cancellationToken) => Task.CompletedTask;

        public Task StopAsync(System.Threading.CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
