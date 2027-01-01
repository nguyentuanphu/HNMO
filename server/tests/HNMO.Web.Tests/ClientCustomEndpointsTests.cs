// <copyright file="ClientCustomEndpointsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Web.Tests;

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using HNMO.GameLogic.CustomModules;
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
    public void ServeCustomVisualsSlice_EnforcesETag304_And204WhenOffOrExpired()
    {
        var now = DateTimeOffset.Parse("2027-01-01T12:00:00Z");
        var emptyStore = new CustomModulesPackStore();

        // Off/missing -> 204
        Assert.That(
            ClientCustomContentEndpoints.ServeCustomVisualsSlice("s6", null, now, emptyStore).StatusCode,
            Is.EqualTo(StatusCodes.Status204NoContent));

        var store = new CustomModulesPackStore();
        var field = typeof(CustomModulesPackStore).GetField("_packsByRealm", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var dict = (Dictionary<string, SignedCustomPackPayload>)field.GetValue(store)!;
        dict["s6"] = new SignedCustomPackPayload
        {
            RealmKey = "s6",
            Revision = 3,
            ExpiresAtUtc = now.AddDays(5),
            Switches = new Dictionary<string, bool> { ["titles"] = true },
            TitlesConfig = [new SignedTitleDefinition { Id = "t1", TitleText = new LocalizedLabel { En = "Champion", Vi = "Quán quân" } }],
        };

        // Active -> 200 with ETag & SHA-256
        var ok200 = ClientCustomContentEndpoints.ServeCustomVisualsSlice("s6", null, now, store);
        Assert.Multiple(() =>
        {
            Assert.That(ok200.StatusCode, Is.EqualTo(StatusCodes.Status200OK));
            Assert.That(ok200.ETag, Is.Not.Null.And.Not.Empty);
            Assert.That(ok200.Sha256Hex, Is.Not.Null.And.Not.Empty);
            Assert.That(Encoding.UTF8.GetString(ok200.BodyBytes), Does.Contain("Champion"));
        });

        // Matching If-None-Match -> 304
        var notMod304 = ClientCustomContentEndpoints.ServeCustomVisualsSlice("s6", ok200.ETag, now, store);
        Assert.That(notMod304.StatusCode, Is.EqualTo(StatusCodes.Status304NotModified));

        // Expired -> 204
        Assert.That(
            ClientCustomContentEndpoints.ServeCustomVisualsSlice("s6", null, now.AddDays(6), store).StatusCode,
            Is.EqualTo(StatusCodes.Status204NoContent));
    }
}
