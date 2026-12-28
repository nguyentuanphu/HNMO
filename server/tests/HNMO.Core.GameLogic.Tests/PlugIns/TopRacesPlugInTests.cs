// <copyright file="TopRacesPlugInTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.PlugIns;

using System.Text.Json.Nodes;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.TopRaces;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Tests.World;
using HNMO.GameLogic.Views;
using IViewPlugIn = HNMO.Core.PlugIns.IViewPlugIn;

/// <summary>Tests for <see cref="TopRacesPlugIn"/>.</summary>
[TestFixture]
internal sealed class TopRacesPlugInTests : GameContextTestBase
{
    [Test]
    public async Task TopRaces_TracksMonsterKillsSettlesEndedPeriodAndRendersStateJsonAsync()
    {
        var store = new InMemoryStore();
        var plugIn = new TopRacesPlugIn
        {
            Configuration = new TopRacesConfiguration
            {
                FileName = "mem",
                TimeZone = "UTC",
                Races =
                [
                    new TopRaceDefinition
                    {
                        Id = "daily-slayer",
                        TitleEn = "Daily Slayer",
                        TitleVi = "Diệt Quái Ngày",
                        Kind = TopRaceKind.MonsterKills,
                        Period = TopRacePeriod.Daily,
                        Minimum = 1,
                        Prizes = [new TopRacePrize { RankFrom = 1, RankTo = 1, Coins = 50, Zen = 2500 }],
                    },
                ],
            },
            StateStore = store,
        };

        Assert.That(typeof(TopRacesPlugIn).GUID, Is.EqualTo(Guid.Parse("3E7A1C52-9B84-4D06-A2F3-58C1E9D04B7A")));
        var defaults = (TopRacesConfiguration)plugIn.CreateDefaultConfig();
        Assert.That(defaults.Races, Has.Count.EqualTo(6));

        var views = new TopRacesViews(new PlayerViews());
        this.World.Configuration.MaximumInventoryMoney = int.MaxValue;
        var player = new Player(this.Game, views);
        await this.EnterAsync(player, "RaceHero").ConfigureAwait(false);
        player.Account!.LoginName = "race1";

        var monsterDef = Npc(1);
        var area = new HNMO.Persistence.BasicModel.MonsterSpawnArea { GameMap = (HNMO.Persistence.BasicModel.GameMapDefinition)this.World.FirstMap.Definition, MonsterDefinition = monsterDef, Quantity = 1 };
        var monster = new HNMO.GameLogic.NPC.Monster(area, monsterDef, this.World.FirstMap, HNMO.GameLogic.RealmKind.SeasonSix, m => new HNMO.GameLogic.NPC.BasicMonsterIntelligence(m), this.World.Clock);
        await plugIn.AttackableGotKilledAsync(monster, player).ConfigureAwait(false);
        await plugIn.AttackableGotKilledAsync(monster, player).ConfigureAwait(false);

        await plugIn.SendStateAsync(player, requested: true).ConfigureAwait(false);
        var json = JsonNode.Parse(views.Payloads.Last().Json)!.AsObject();
        Assert.That(json["races"]?[0]?["myValue"]?.GetValue<long>(), Is.EqualTo(2));
        Assert.That(json["races"]?[0]?["myRank"]?.GetValue<int>(), Is.EqualTo(1));

        // Advance past midnight UTC -> settles daily race into history and queues Zen.
        this.World.Clock.Advance(TimeSpan.FromDays(1).TotalMilliseconds);
        await plugIn.ExecuteTaskAsync(this.Game).ConfigureAwait(false);

        var state = store.Read<TopRacesState>("mem", "topRaces")!;
        Assert.That(state.History, Has.Count.EqualTo(1));
        Assert.That(state.History[0].Paid, Is.True);
        Assert.That(await plugIn.ClaimAsync(player).ConfigureAwait(false), Is.EqualTo(1));
        Assert.That(player.Money, Is.EqualTo(2500));
    }

    private sealed class TopRacesViews(PlayerViews inner) : ICustomPlugInContainer<IViewPlugIn>, IHnmoTopRacesViewPlugIn
    {
        public List<(string Json, bool Requested)> Payloads { get; } = [];

        public T? GetPlugIn<T>()
            where T : class, IViewPlugIn
            => this as T ?? inner.GetPlugIn<T>();

        public ValueTask ShowTopRacesAsync(string json, bool requested)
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
