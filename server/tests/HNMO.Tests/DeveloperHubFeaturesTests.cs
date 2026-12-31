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

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri?.PathAndQuery ?? string.Empty;
            this.Requests.Add($"{request.Method} {path}");
            var json = path.StartsWith("/api/studio-signed-pack", StringComparison.Ordinal)
                ? "{\"domain\":\"HNMO-MAP-OVERRIDE-V1\",\"signatureBase64Url\":\"sig123456\"}"
                : "{\"ok\":true}";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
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
}
