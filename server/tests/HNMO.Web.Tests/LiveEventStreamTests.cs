// <copyright file="LiveEventStreamTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using NUnit.Framework;

/// <summary>
/// Unit tests for <see cref="LiveEventStream"/>.
/// </summary>
[TestFixture]
public sealed class LiveEventStreamTests
{
    /// <summary>Deduplicates unchanged state/minimap (ignoring updatedUtc), re-emits on bag change, and tracks loot/alert sequences.</summary>
    [Test]
    public async Task WriteAsyncDeduplicatesUnchangedStateAndTracksSequencesAsync()
    {
        var context = new DefaultHttpContext();
        var buffer = new MemoryStream();
        context.Response.Body = buffer;
        var stream = new LiveEventStream(context.Response);

        var initialReq = JsonSerializer.Serialize(stream.CreateRequest("acc1", "Char1", "pw"));
        Assert.That(initialReq, Does.Contain("\"loginName\":\"acc1\"").And.Contain("\"lootAfter\":0").And.Contain("\"alertsAfter\":0"));

        using var doc1 = JsonDocument.Parse("""
            {
              "state": { "hp": 100, "updatedUtc": "2026-12-28T00:00:01Z", "bag": { "zen": 500 } },
              "minimap": { "x": 10, "y": 20, "updatedUtc": "2026-12-28T00:00:01Z" },
              "news": { "sessionId": "sess-1", "lootSequence": 5, "alertSequence": 2, "loot": [{ "item": "Bless" }], "alerts": [{ "kind": "boss" }] }
            }
            """);
        await stream.WriteAsync(doc1.RootElement, CancellationToken.None);

        var firstText = Encoding.UTF8.GetString(buffer.ToArray());
        Assert.That(firstText, Does.Contain("event: state\n"));
        Assert.That(firstText, Does.Contain("event: minimap\n"));
        Assert.That(firstText, Does.Contain("event: loot\n"));
        Assert.That(firstText, Does.Contain("event: alert\n"));

        var nextReq = JsonSerializer.Serialize(stream.CreateRequest("acc1", "Char1"));
        Assert.That(nextReq, Does.Contain("\"sessionId\":\"sess-1\"").And.Contain("\"lootAfter\":5").And.Contain("\"alertsAfter\":2"));

        // Second update with only updatedUtc changed must emit nothing
        buffer.SetLength(0);
        using var doc2 = JsonDocument.Parse("""
            {
              "state": { "hp": 100, "updatedUtc": "2026-12-28T00:00:05Z", "bag": { "zen": 500 } },
              "minimap": { "x": 10, "y": 20, "updatedUtc": "2026-12-28T00:00:05Z" }
            }
            """);
        await stream.WriteAsync(doc2.RootElement, CancellationToken.None);
        Assert.That(buffer.Length, Is.EqualTo(0));

        // Third update with bag changed must emit state
        using var doc3 = JsonDocument.Parse("""
            {
              "state": { "hp": 100, "updatedUtc": "2026-12-28T00:00:06Z", "bag": { "zen": 750 } }
            }
            """);
        await stream.WriteAsync(doc3.RootElement, CancellationToken.None);
        var thirdText = Encoding.UTF8.GetString(buffer.ToArray());
        Assert.That(thirdText, Does.Contain("event: state\n").And.Contain("750"));
    }

    /// <summary>WriteErrorAsync emits an error SSE event on a single data line.</summary>
    [Test]
    public async Task WriteErrorAsyncEmitsSingleLineErrorEventAsync()
    {
        var context = new DefaultHttpContext();
        var buffer = new MemoryStream();
        context.Response.Body = buffer;
        var stream = new LiveEventStream(context.Response);

        await stream.WriteErrorAsync("offline", CancellationToken.None);

        var text = Encoding.UTF8.GetString(buffer.ToArray());
        Assert.That(text, Is.EqualTo("event: error\ndata: {\"error\":\"offline\"}\n\n"));
    }
}
