// <copyright file="S6EventsPlugInTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.PlugIns;

using System.Text.Json.Nodes;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.PlugIns.S6Events;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Tests.World;
using HNMO.GameLogic.Views;
using IViewPlugIn = HNMO.Core.PlugIns.IViewPlugIn;

/// <summary>Tests for <see cref="S6EventsPlugIn"/> and <see cref="MuRummySession"/>.</summary>
[TestFixture]
internal sealed class S6EventsPlugInTests : GameContextTestBase
{
    [Test]
    public void MuRummy_ScoresThreeOfAKindSameColorAndMixedRunsAndIncrementsRev()
    {
        Assert.That(MuRummySession.ScoreMeld(new(1, 5), new(2, 5), new(3, 5)), Is.EqualTo(60));
        Assert.That(MuRummySession.ScoreMeld(new(2, 3), new(2, 4), new(2, 5)), Is.EqualTo(60));
        Assert.That(MuRummySession.ScoreMeld(new(1, 2), new(2, 3), new(3, 4)), Is.EqualTo(20));
        Assert.That(MuRummySession.ScoreMeld(new(1, 2), new(1, 2), new(2, 2)), Is.EqualTo(0));

        var session = new MuRummySession();
        session.Start(Rand.GetRandomizer());
        Assert.That(session.Active, Is.True);
        Assert.That(session.Rev, Is.EqualTo(1));
        Assert.That(session.Deck, Has.Count.EqualTo(19));
        Assert.That(session.Hand.Count(c => c is not null), Is.EqualTo(5));

        Assert.That(session.TryThrow(0, out _), Is.True);
        Assert.That(session.Rev, Is.EqualTo(2));
        Assert.That(session.Deck, Has.Count.EqualTo(18));
    }

    [Test]
    public async Task S6Events_HandlesMuRummyCommandsAndXMasYearWrapWindowAsync()
    {
        var plugIn = new S6EventsPlugIn
        {
            Configuration = new S6EventsConfiguration
            {
                Enabled = true,
                TimeZone = "UTC",
                XMasFirstDay = "12-01",
                XMasLastDay = "01-06",
            },
        };

        Assert.That(typeof(S6EventsPlugIn).GUID, Is.EqualTo(Guid.Parse("8D5A31E9-72C4-4A18-9F6B-3E2D4C5A6B71")));
        Assert.That(plugIn, Is.InstanceOf<IDisabledByDefault>());

        Assert.That(plugIn.IsXMasWindowActive(new DateTime(2026, 12, 25, 12, 0, 0, DateTimeKind.Utc)), Is.True);
        Assert.That(plugIn.IsXMasWindowActive(new DateTime(2027, 1, 5, 12, 0, 0, DateTimeKind.Utc)), Is.True);
        Assert.That(plugIn.IsXMasWindowActive(new DateTime(2026, 6, 15, 12, 0, 0, DateTimeKind.Utc)), Is.False);

        var views = new S6Views(new PlayerViews());
        var player = new Player(this.Game, views);
        await this.EnterAsync(player, "S6Hero").ConfigureAwait(false);

        await plugIn.HandleMuRummyAsync(player, """{"action":"start"}""").ConfigureAwait(false);
        var state = JsonNode.Parse(views.RummyStates.Last())!.AsObject();
        Assert.That(state["ok"]?.GetValue<bool>(), Is.True);
        Assert.That(state["active"]?.GetValue<bool>(), Is.True);
        Assert.That(state["deckLeft"]?.GetValue<int>(), Is.EqualTo(19));

        await plugIn.HandleMuRummyAsync(player, """{"action":"finish"}""").ConfigureAwait(false);
        var finished = JsonNode.Parse(views.RummyStates.Last())!.AsObject();
        Assert.That(finished["active"]?.GetValue<bool>(), Is.False);
        Assert.That(finished["reward"]?.GetValue<string>(), Is.EqualTo("none"));
    }

    [Test]
    public async Task PandoraPickRepairDecrementsStackedJewelAndCapsAt255Async()
    {
        var plugIn = new S6EventsPlugIn
        {
            Configuration = new S6EventsConfiguration
            {
                Enabled = true,
                MiningEnabled = true,
                MiningRepairMaxDurability = 255,
            },
        };

        var views = new PlayerViews();
        var player = new Player(this.Game, views);
        await this.EnterAsync(player, "MinerHero").ConfigureAwait(false);

        var pickDef = new HNMO.Persistence.BasicModel.ItemDefinition { Id = Guid.NewGuid(), Group = 0, Number = 41, Width = 1, Height = 1, Durability = 255, IsActive = true };
        var blessDef = new HNMO.Persistence.BasicModel.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 13, Width = 1, Height = 1, Durability = 10, IsActive = true };
        var bundleDef = new HNMO.Persistence.BasicModel.ItemDefinition { Id = Guid.NewGuid(), Group = 12, Number = 30, Width = 1, Height = 1, Durability = 1, IsActive = true };

        var pick = player.PersistenceContext.CreateNew<HNMO.DataModel.Entities.Item>();
        (pick.Definition, pick.Durability) = (pickDef, 230);
        await player.Inventory!.AddItemAsync(12, pick).ConfigureAwait(false);

        var blessStack = player.PersistenceContext.CreateNew<HNMO.DataModel.Entities.Item>();
        (blessStack.Definition, blessStack.Durability) = (blessDef, 3);
        await player.Inventory.AddItemAsync(13, blessStack).ConfigureAwait(false);

        var (ok1, _) = await plugIn.TryRepairPandoraPickAsync(player).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(ok1, Is.True);
            Assert.That(pick.Durability, Is.EqualTo(234));
            Assert.That(player.Inventory.GetItem(13), Is.SameAs(blessStack));
            Assert.That(blessStack.Durability, Is.EqualTo(2));
        });

        var bundle = player.PersistenceContext.CreateNew<HNMO.DataModel.Entities.Item>();
        (bundle.Definition, bundle.Level, bundle.Durability) = (bundleDef, 0, 1);
        await player.Inventory.AddItemAsync(14, bundle).ConfigureAwait(false);

        var (ok2, _) = await plugIn.TryRepairPandoraPickAsync(player).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(ok2, Is.True);
            Assert.That(pick.Durability, Is.EqualTo(255));
            Assert.That(player.Inventory.GetItem(14), Is.Null);
            Assert.That(blessStack.Durability, Is.EqualTo(2));
        });
    }

    private sealed class S6Views(PlayerViews inner) : ICustomPlugInContainer<IViewPlugIn>, IHnmoS9ServerFeaturesViewPlugIn
    {
        public List<string> RummyStates { get; } = [];

        public T? GetPlugIn<T>()
            where T : class, IViewPlugIn
            => this as T ?? inner.GetPlugIn<T>();

        public ValueTask ShowGremoryCaseListAsync(string json) => default;

        public ValueTask ShowGremoryCaseClaimResultAsync(string json) => default;

        public ValueTask ShowGremoryCaseNoticeAsync(string json) => default;

        public ValueTask ShowMatchingStateAsync(string json) => default;

        public ValueTask ShowMatchingNoticeAsync(string json) => default;

        public ValueTask ShowStoreSearchResultAsync(string json) => default;

        public ValueTask ShowMuRummyStateAsync(string json)
        {
            this.RummyStates.Add(json);
            return default;
        }
    }
}
