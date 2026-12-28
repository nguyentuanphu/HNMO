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
