// <copyright file="S9MatchingTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.PlugIns;

using System.Text.Json.Nodes;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.PlugIns.S9Matching;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Tests.World;
using HNMO.GameLogic.Views;
using IViewPlugIn = HNMO.Core.PlugIns.IViewPlugIn;

/// <summary>Tests for <see cref="S9MatchingSessionPlugIn"/> and <see cref="S9MatchingService"/>.</summary>
[TestFixture]
internal sealed class S9MatchingTests : GameContextTestBase
{
    [Test]
    public async Task S9Matching_PostJoinAcceptAndLeaveSessionCleanupAsync()
    {
        var sessionPlugIn = new S9MatchingSessionPlugIn();
        Assert.That(typeof(S9MatchingSessionPlugIn).GUID, Is.EqualTo(Guid.Parse("6F1C2B84-0D3A-4E57-9B26-8A4E1C7D3F95")));

        var leaderViews = new MatchingViews(new PlayerViews());
        var applicantViews = new MatchingViews(new PlayerViews());
        var leader = new Player(this.Game, leaderViews);
        var applicant = new Player(this.Game, applicantViews);
        await this.EnterAsync(leader, "LeadS9").ConfigureAwait(false);
        await this.EnterAsync(applicant, "AppS9").ConfigureAwait(false);

        await S9MatchingService.HandleAsync(leader, """{"kind":"party","action":"post","title":"BC Run","minLevel":50,"maxLevel":400}""").ConfigureAwait(false);
        var postState = JsonNode.Parse(leaderViews.States.Last())!.AsObject();
        Assert.That(postState["ok"]?.GetValue<bool>(), Is.True);
        var listingId = postState["myListingId"]!.GetValue<string>();
        Assert.That(listingId, Is.Not.Empty);

        await S9MatchingService.HandleAsync(applicant, $$"""{"kind":"party","action":"join","id":"{{listingId}}"}""").ConfigureAwait(false);
        Assert.That(leaderViews.Notices, Has.Count.EqualTo(1));
        Assert.That(JsonNode.Parse(leaderViews.Notices[0])!["event"]?.GetValue<string>(), Is.EqualTo("applied"));

        await S9MatchingService.HandleAsync(leader, """{"kind":"party","action":"accept","name":"AppS9"}""").ConfigureAwait(false);
        Assert.That(applicantViews.Notices, Has.Count.EqualTo(1));
        Assert.That(JsonNode.Parse(applicantViews.Notices[0])!["event"]?.GetValue<string>(), Is.EqualTo("accepted"));

        // Re-apply then leader leaves world -> applicant gets "removed" notice and listing is cleared.
        await S9MatchingService.HandleAsync(applicant, $$"""{"kind":"party","action":"join","id":"{{listingId}}"}""").ConfigureAwait(false);
        await sessionPlugIn.PlayerStateChangedAsync(leader, PlayerState.EnteredWorld, PlayerState.Disconnected).ConfigureAwait(false);
        Assert.That(applicantViews.Notices.Last(), Does.Contain("\"removed\""));
        Assert.That(S9MatchingBoard.Of(this.Game).ListingCount, Is.EqualTo(0));
    }

    private sealed class MatchingViews(PlayerViews inner) : ICustomPlugInContainer<IViewPlugIn>, IHnmoS9ServerFeaturesViewPlugIn
    {
        public List<string> States { get; } = [];

        public List<string> Notices { get; } = [];

        public T? GetPlugIn<T>()
            where T : class, IViewPlugIn
            => this as T ?? inner.GetPlugIn<T>();

        public ValueTask ShowGremoryCaseListAsync(string json) => default;

        public ValueTask ShowGremoryCaseClaimResultAsync(string json) => default;

        public ValueTask ShowGremoryCaseNoticeAsync(string json) => default;

        public ValueTask ShowMatchingStateAsync(string json)
        {
            this.States.Add(json);
            return default;
        }

        public ValueTask ShowMatchingNoticeAsync(string json)
        {
            this.Notices.Add(json);
            return default;
        }

        public ValueTask ShowStoreSearchResultAsync(string json) => default;

        public ValueTask ShowMuRummyStateAsync(string json) => default;
    }
}
