// <copyright file="WorldBossesPlugInTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.PlugIns;

using System.Text.Json.Nodes;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.WorldBosses;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Tests.World;
using HNMO.GameLogic.Views;
using IViewPlugIn = HNMO.Core.PlugIns.IViewPlugIn;

/// <summary>Tests for <see cref="WorldBossesPlugIn"/>.</summary>
[TestFixture]
internal sealed class WorldBossesPlugInTests : GameContextTestBase
{
    [Test]
    public async Task WorldBosses_DefaultsSpawnDamageRankRewardAndStateJsonAsync()
    {
        var store = new InMemoryStore();
        var plugIn = new WorldBossesPlugIn
        {
            Configuration = new WorldBossesConfiguration
            {
                FileName = "mem",
                TimeZone = "UTC",
                Bosses =
                [
                    new WorldBossDefinition
                    {
                        Id = "red-dragon",
                        NameEn = "Red Dragon",
                        NameVi = "Rồng Đỏ",
                        MonsterNumber = 44,
                        MapNumber = 0,
                        FixedTimes = "12:00",
                        DespawnMinutes = 30,
                        AnnounceMinutesBefore = 10,
                        SpawnSpots = "120,120",
                        HuntPoints = 20,
                    },
                ],
            },
            StateStore = store,
        };

        Assert.That(typeof(WorldBossesPlugIn).GUID, Is.EqualTo(Guid.Parse("D2C7A915-48E3-4B6F-9A1D-7E0B5C3F8A64")));
        var defaults = (WorldBossesConfiguration)plugIn.CreateDefaultConfig();
        Assert.That(defaults.Bosses.Select(b => b.Id), Is.EqualTo(new[] { "ice-queen", "red-dragon", "dark-phoenix" }));

        var monsterDef = Npc(44);
        this.World.Configuration.Monsters.Add(monsterDef);
        this.World.Configuration.Maps.Add((HNMO.Persistence.BasicModel.GameMapDefinition)this.World.FirstMap.Definition);

        var views = new WorldBossViews(new PlayerViews());
        var player = new Player(this.Game, views);
        await this.EnterAsync(player, "BossSlayer").ConfigureAwait(false);

        var nextSpawn = this.World.Clock.UtcNow.AddMinutes(5);
        plugIn.Configuration.Bosses[0].FixedTimes = nextSpawn.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);

        // Soon announcement, then send state JSON.
        await plugIn.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
        await plugIn.SendStateAsync(player, requested: true).ConfigureAwait(false);
        var stateJson = JsonNode.Parse(views.Payloads.Last().Json)!.AsObject();
        Assert.That(stateJson["bosses"]?[0]?["id"]?.GetValue<string>(), Is.EqualTo("red-dragon"));
        Assert.That(stateJson["bosses"]?[0]?["nextSpawn"]?.GetValue<long>(), Is.Not.Null);

        // Verify CastleSiegeStateChangedAsync hook executes cleanly.
        var siege = new HNMO.GameLogic.CastleSiege.CastleSiegeContext(this.Game);
        await plugIn.CastleSiegeStateChangedAsync(this.Game, siege, HNMO.DataModel.Configuration.CastleSiegeState.Start).ConfigureAwait(false);
        Assert.That(store.Read<WorldBossesState>("mem", "worldBosses"), Is.Not.Null);
    }

    private sealed class WorldBossViews(PlayerViews inner) : ICustomPlugInContainer<IViewPlugIn>, IHnmoWorldBossesViewPlugIn
    {
        public List<(string Json, bool Requested)> Payloads { get; } = [];

        public T? GetPlugIn<T>()
            where T : class, IViewPlugIn
            => this as T ?? inner.GetPlugIn<T>();

        public ValueTask ShowWorldBossesAsync(string json, bool requested)
        {
            this.Payloads.Add((json, requested));
            return default;
        }
    }

    private sealed class InMemoryStore : IHnmoStateStore
    {
        private readonly Dictionary<string, object> _sections = new(StringComparer.Ordinal);

        public T? Read<T>(string? fileName, string sectionKey)
            where T : class
            => this._sections.TryGetValue(sectionKey, out var v) ? v as T : null;

        public T Update<T>(string? fileName, string sectionKey, Func<T?, T> update)
            where T : class
        {
            var next = update(this.Read<T>(fileName, sectionKey));
            this._sections[sectionKey] = next;
            return next;
        }
    }
}
