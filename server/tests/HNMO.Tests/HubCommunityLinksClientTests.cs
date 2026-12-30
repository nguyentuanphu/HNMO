// <copyright file="HubCommunityLinksClientTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using HNMO.Interfaces;
using NUnit.Framework;

/// <summary>
/// Unit tests for <see cref="HubCommunityLinksClient"/> (<c>HVR-110-COMMUNITY-LINKS</c>).
/// </summary>
[TestFixture]
public sealed class HubCommunityLinksClientTests
{
    /// <summary>Verifies Hub parsing, strict URL allowlist, disabled hiding, EN/VI labels, offline cache, and safe launch.</summary>
    [Test]
    public void UpdateAndLaunch_ValidatesUrlsHidesDisabledCachesOfflineAndLaunchesSafely()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "hnmo_comm_" + Guid.NewGuid().ToString("N"));
        string cacheFile = Path.Combine(tempDir, "community-links.json");
        var launched = new List<string>();

        try
        {
            var client = new HubCommunityLinksClient(cacheFile, url => launched.Add(url));

            // 1. Valid Hub payload enables Discord + Zalo with EN/VI labels
            var valid = client.UpdateFromHubJson("""
                {
                  "communityLinks": {
                    "discordEnabled": true,
                    "discordUrl": "https://discord.gg/hnmo123",
                    "zaloEnabled": true,
                    "zaloUrl": "https://zalo.me/g/hnmo999"
                  }
                }
                """);
            Assert.That(valid.Discord.IsVisible, Is.True);
            Assert.That(valid.Zalo.IsVisible, Is.True);
            Assert.That(valid.Discord.LabelEn, Is.EqualTo("Join Discord"));
            Assert.That(valid.Discord.LabelVi, Is.EqualTo("Tham gia nhóm Discord"));
            Assert.That(valid.Zalo.LabelEn, Is.EqualTo("Join Zalo"));
            Assert.That(valid.Zalo.LabelVi, Is.EqualTo("Tham gia nhóm Zalo"));
            Assert.That(client.TryOpenDiscord(valid), Is.True);
            Assert.That(client.TryOpenZalo(valid), Is.True);
            Assert.That(launched.Count, Is.EqualTo(2));

            // 2. Offline reload from disk cache preserves last valid state
            var offlineClient = new HubCommunityLinksClient(cacheFile, url => launched.Add(url));
            var cached = offlineClient.GetCachedOrHidden();
            Assert.That(cached.FromOfflineCache, Is.True);
            Assert.That(cached.Discord.IsVisible, Is.True);
            Assert.That(cached.Zalo.IsVisible, Is.True);

            // 3. Disabled on Hub hides buttons completely and refuses launch
            var disabled = client.UpdateFromHubJson("""
                {
                  "communityLinks": {
                    "discordEnabled": false,
                    "discordUrl": "https://discord.gg/hnmo123",
                    "zaloEnabled": false,
                    "zaloUrl": "https://zalo.me/g/hnmo999"
                  }
                }
                """);
            Assert.That(disabled.Discord.IsVisible, Is.False);
            Assert.That(disabled.Zalo.IsVisible, Is.False);
            Assert.That(client.TryOpenDiscord(disabled), Is.False);
            Assert.That(client.TryOpenZalo(disabled), Is.False);

            // 4. Rejects non-HTTPS or non-allowlisted URLs
            Assert.That(HubCommunityLinksClient.ValidateDiscordUrl("http://discord.gg/hnmo"), Is.Null);
            Assert.That(HubCommunityLinksClient.ValidateDiscordUrl("https://evil.example/discord.gg/hnmo"), Is.Null);
            Assert.That(HubCommunityLinksClient.ValidateDiscordUrl("https://discord.com/invite/hnmo"), Is.EqualTo("https://discord.com/invite/hnmo"));
            Assert.That(HubCommunityLinksClient.ValidateZaloUrl("https://evil.zalo.me/g/123"), Is.Null);
            Assert.That(HubCommunityLinksClient.ValidateZaloUrl("javascript:alert(1)"), Is.Null);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, true);
            }
        }
    }
}
