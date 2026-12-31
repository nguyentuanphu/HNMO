// <copyright file="DeveloperHubFeaturesTests.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using HNMO.GameLogic;
using NUnit.Framework;

/// <summary>Tests for server-side Hub synchronization (<see cref="DeveloperHub"/>).</summary>
[TestFixture]
public sealed class DeveloperHubFeaturesTests
{
    private sealed class StubHandler : HttpMessageHandler
    {
        public List<string> Requests { get; } = [];

        public HttpStatusCode StatusCode { get; set; } = HttpStatusCode.OK;

        public string? OverrideJson { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri?.PathAndQuery ?? string.Empty;
            this.Requests.Add($"{request.Method} {path}");
            var json = this.OverrideJson ?? (path.StartsWith("/api/studio-signed-pack", StringComparison.Ordinal)
                ? "{\"domain\":\"HNMO-MAP-OVERRIDE-V1\",\"signatureBase64Url\":\"sig123456\"}"
                : "{\"ok\":true}");
            return Task.FromResult(new HttpResponseMessage(this.StatusCode)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            });
        }
    }

    /// <summary>Verifies community links, ratings, contests, presets, studio packs, and encyclopedia sync.</summary>
    [Test]
    public async Task HubFeaturesSyncRoundTripWorks()
    {
        var handler = new StubHandler();
        using var client = new HttpClient(handler);
        var tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-hub-sync-{Guid.NewGuid():N}");
        try
        {
            await DeveloperHub.SyncHubFeaturesOnceAsync("0123456789abcdef", tempDir, "https://hub.example", client);
            await DeveloperHub.SubmitServerVoteAsync("valiant", 5, "Great realm", "tok", "sess-1", "https://hub.example", client);
            await DeveloperHub.SubmitContestStandingAsync("c-1", "valiant", "Valiant S6", "s6", 1200, "Guild Score", "https://hub.example", client);
            await DeveloperHub.PublishPresetAsync("p-1", "Balanced S6", "s6", new JsonObject { ["expRate"] = 10 }, "https://hub.example", client);
            await DeveloperHub.SyncEncyclopediaAsync("valiant", new JsonObject { ["season"] = "s6" }, "https://hub.example", client);

            Assert.That(handler.Requests, Does.Contain("GET /api/community-links"));
            Assert.That(handler.Requests, Does.Contain("GET /api/presets"));
            Assert.That(handler.Requests, Does.Contain("GET /api/contests"));
            Assert.That(handler.Requests, Does.Contain("GET /api/studio-signed-pack?hostId=0123456789abcdef&kind=map"));
            Assert.That(handler.Requests, Does.Contain("GET /api/studio-signed-pack?hostId=0123456789abcdef&kind=custom"));
            Assert.That(handler.Requests, Does.Contain("POST /api/votes"));
            Assert.That(handler.Requests, Does.Contain("POST /api/contests"));
            Assert.That(handler.Requests, Does.Contain("POST /api/presets"));
            Assert.That(handler.Requests, Does.Contain("POST /api/encyclopedia/valiant"));
            Assert.That(File.Exists(Path.Combine(tempDir, "studio-pack-map.json")), Is.True);
            Assert.That(File.Exists(Path.Combine(tempDir, "studio-pack-custom.json")), Is.True);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    /// <summary>Verifies invalid server codes, missing pack signatures, and non-2xx Hub responses fail closed.</summary>
    [Test]
    public async Task HubFeaturesValidationAndErrorPathsFailClosed()
    {
        var handler = new StubHandler { OverrideJson = "{\"domain\":\"HNMO-MAP-OVERRIDE-V1\"}" };
        using var client = new HttpClient(handler);

        var badRating = await DeveloperHub.FetchServerRatingsAsync("   ", "https://hub.example", client);
        Assert.That(badRating.Ok, Is.False);
        Assert.That(badRating.Error, Is.EqualTo("invalid_server_code"));

        var badWiki = await DeveloperHub.SyncEncyclopediaAsync(string.Empty, new JsonObject(), "https://hub.example", client);
        Assert.That(badWiki.Ok, Is.False);
        Assert.That(badWiki.Error, Is.EqualTo("invalid_server_code"));

        var missingSig = await DeveloperHub.DownloadStudioSignedPackAsync("host-1", "map", null, "https://hub.example", client);
        Assert.That(missingSig.Ok, Is.False);
        Assert.That(missingSig.Error, Is.EqualTo("missing_signature"));

        handler.StatusCode = HttpStatusCode.ServiceUnavailable;
        handler.OverrideJson = "{\"error\":\"busy\"}";
        var failed = await DeveloperHub.FetchCommunityLinksAsync("https://hub.example", client);
        Assert.That(failed.Ok, Is.False);
        Assert.That(failed.StatusCode, Is.EqualTo(503));
    }
}
