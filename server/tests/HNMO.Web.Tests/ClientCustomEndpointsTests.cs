// <copyright file="ClientCustomEndpointsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Web.Tests;

using System;
using System.Text;
using System.Threading.Tasks;
using HNMO.Interfaces.SignedStudio;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Http;
using NUnit.Framework;

[TestFixture]
public sealed class ClientCustomEndpointsTests
{
    [Test]
    public async Task ServeMapOverride_And_CustomModule_EnforceETag304_204WhenOffOrExpired_AndByteCaps()
    {
        var sync = new HubSignedPackSyncClient();
        var now = DateTimeOffset.Parse("2026-12-30T09:00:00Z");

        // Disabled -> 204
        var offResp = ClientCustomContentEndpoints.ServeMapOverride(sync, 0, null, now);
        Assert.That(offResp.StatusCode, Is.EqualTo(StatusCodes.Status204NoContent));

        // Oversized (> 32 KB) map override rejected fail-closed
        byte[] tooBig = new byte[HubSignedPackSyncClient.MaxMapOverrideBytes + 1];
        var oversizedStatus = await sync.SyncNowAsync(
            "map-0",
            featureEnabled: true,
            HubSignedPackSyncClient.MaxMapOverrideBytes,
            _ => Task.FromResult<(byte[]?, int, DateTimeOffset, bool)>((tooBig, 1, now.AddDays(1), true)),
            now);
        Assert.That(oversizedStatus.Enabled, Is.False);

        // Valid map override -> 200 with ETag & SHA256, then 304 on If-None-Match
        byte[] validMap = Encoding.UTF8.GetBytes("{\"mapId\":0,\"rev\":2}");
        var okStatus = await sync.SyncNowAsync(
            "map-0",
            featureEnabled: true,
            HubSignedPackSyncClient.MaxMapOverrideBytes,
            _ => Task.FromResult<(byte[]?, int, DateTimeOffset, bool)>((validMap, 2, now.AddDays(7), true)),
            now);
        Assert.That(okStatus.Enabled, Is.True);

        var ok200 = ClientCustomContentEndpoints.ServeMapOverride(sync, 0, null, now);
        Assert.That(ok200.StatusCode, Is.EqualTo(StatusCodes.Status200OK));
        Assert.That(ok200.ETag, Is.Not.Null);

        var notMod304 = ClientCustomContentEndpoints.ServeMapOverride(sync, 0, ok200.ETag, now);
        Assert.That(notMod304.StatusCode, Is.EqualTo(StatusCodes.Status304NotModified));

        // Expired lease -> 204
        var expired204 = ClientCustomContentEndpoints.ServeMapOverride(sync, 0, null, now.AddDays(8));
        Assert.That(expired204.StatusCode, Is.EqualTo(StatusCodes.Status204NoContent));

        // Instant revoke -> 204
        sync.Revoke("map-0");
        Assert.That(ClientCustomContentEndpoints.ServeMapOverride(sync, 0, null, now).StatusCode, Is.EqualTo(StatusCodes.Status204NoContent));
    }

    [Test]
    public void SyncVerifiedCustomPack_FailsClosedOnInvalidOrDisabledEnvelope()
    {
        var sync = new HubSignedPackSyncClient();
        var now = DateTimeOffset.Parse("2026-12-30T09:00:00Z");
        var context = new SignedPackVerificationContext
        {
            HostId = "0123456789abcdef",
            RealmKey = "s6-main",
            SeasonCode = "s6.3",
            TrustedKeysByKid = new System.Collections.Generic.Dictionary<string, byte[]>(StringComparer.Ordinal)
            {
                ["hub-ed25519-2026-q4"] = new byte[32],
            },
            NowUtc = now,
        };

        var invalidStatus = sync.SyncVerifiedCustomPack(
            Encoding.UTF8.GetBytes("{\"invalid\":true}"),
            context,
            "s6",
            featureEnabled: true,
            now);

        Assert.Multiple(() =>
        {
            Assert.That(invalidStatus.Enabled, Is.False);
            Assert.That(sync.ActiveCustomBundle.CustomTitles.IsEffectiveEnabled(), Is.False);
            Assert.That(ClientCustomContentEndpoints.ServeCustomModule(sync, "titles", null, now).StatusCode, Is.EqualTo(StatusCodes.Status204NoContent));
        });

        var disabledStatus = sync.SyncVerifiedCustomPack(
            ReadOnlySpan<byte>.Empty,
            context,
            "s6",
            featureEnabled: false,
            now);
        Assert.That(disabledStatus.Enabled, Is.False);
    }
}
