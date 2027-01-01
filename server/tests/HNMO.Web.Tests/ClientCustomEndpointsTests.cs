// <copyright file="ClientCustomEndpointsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Web.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using HNMO.GameLogic.CustomModules;
using HNMO.Web.AdminPanel.API;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;

[TestFixture]
public sealed class ClientCustomEndpointsTests
{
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

    [Test]
    public async Task WebsiteController_GetCustomVisuals_Returns204_200_304_AndBridgeRouteExists()
    {
        var now = DateTimeOffset.UtcNow;
        var store = new CustomModulesPackStore();
        var services = new ServiceCollection()
            .AddSingleton(store)
            .AddLogging()
            .BuildServiceProvider();

        var controller = new WebsiteController(null!, null!)
        {
            ControllerContext = new Microsoft.AspNetCore.Mvc.ControllerContext
            {
                HttpContext = new DefaultHttpContext { RequestServices = services },
            },
        };

        // Off -> 204
        var offCtx = new DefaultHttpContext { RequestServices = services };
        controller.ControllerContext.HttpContext = offCtx;
        await controller.GetCustomVisuals("s6").ExecuteAsync(offCtx);
        Assert.That(offCtx.Response.StatusCode, Is.EqualTo(StatusCodes.Status204NoContent));

        // Active -> 200 with ETag & X-HNMO-SHA256
        var field = typeof(CustomModulesPackStore).GetField("_packsByRealm", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var dict = (Dictionary<string, SignedCustomPackPayload>)field.GetValue(store)!;
        dict["s6"] = new SignedCustomPackPayload
        {
            RealmKey = "s6",
            Revision = 1,
            ExpiresAtUtc = now.AddDays(1),
            Switches = new Dictionary<string, bool> { ["titles"] = true },
            TitlesConfig = [new SignedTitleDefinition { Id = "t1", TitleText = new LocalizedLabel { En = "Champion", Vi = "Quán quân" } }],
        };

        var okCtx = new DefaultHttpContext { RequestServices = services };
        okCtx.Response.Body = new MemoryStream();
        controller.ControllerContext.HttpContext = okCtx;
        await controller.GetCustomVisuals("s6").ExecuteAsync(okCtx);
        var etag = okCtx.Response.Headers.ETag.ToString();
        Assert.Multiple(() =>
        {
            Assert.That(okCtx.Response.StatusCode, Is.EqualTo(StatusCodes.Status200OK));
            Assert.That(etag, Is.Not.Empty);
            Assert.That(okCtx.Response.Headers["X-HNMO-SHA256"].ToString(), Is.Not.Empty);
        });

        // Matching If-None-Match -> 304
        var nmCtx = new DefaultHttpContext { RequestServices = services };
        nmCtx.Request.Headers.IfNoneMatch = etag;
        controller.ControllerContext.HttpContext = nmCtx;
        await controller.GetCustomVisuals("s6").ExecuteAsync(nmCtx);
        Assert.That(nmCtx.Response.StatusCode, Is.EqualTo(StatusCodes.Status304NotModified));

        // Verify bridge Portal.cs forwards /portal/custom-visuals -> api/website/client/custom-visuals
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "client", "web", "bridge", "Portal.cs")))
        {
            dir = dir.Parent;
        }

        Assert.That(dir, Is.Not.Null);
        var portalCs = File.ReadAllText(Path.Combine(dir!.FullName, "client", "web", "bridge", "Portal.cs"));
        Assert.That(portalCs, Does.Contain("/portal/custom-visuals"));
        Assert.That(portalCs, Does.Contain("api/website/client/custom-visuals"));
    }
}
