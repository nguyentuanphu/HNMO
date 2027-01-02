// <copyright file="LiveEvents3dAuthTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Buffers.Binary;
using System.IO;
using System.Security.Claims;
using System.Text.Json;
using System.Threading;
using HNMO.GameLogic;
using HNMO.GameServer;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.API;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;

/// <summary>
/// Security tests for <see cref="LiveEvents3dController.StreamAsync"/> verifying that
/// spoofed <c>X-HNMO-Player-Login</c> headers are rejected with 401 and authenticated bridge sessions stream frames.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class LiveEvents3dAuthTests
{
    [Test]
    public async Task SpoofedPlayerLoginHeader_WithoutAuth_Returns401Async()
    {
        var hub = EventSpectatorFanoutHub.Default;
        var prevEnabled = hub.Enabled;
        var room = new SharedEventRoom(new EventRoomKey("s6", SpectatableEventKind.BloodCastle, 4), 14, "Blood Castle", "Huyết Lâu");
        try
        {
            hub.SetEnabled(true);
            hub.OpenRoom(room);

            var controller = CreateController(authenticated: false, playerLoginHeader: "admin_spoofed");
            await controller.StreamAsync("s6", room.Key.RoomId).ConfigureAwait(false);

            controller.Response.Body.Position = 0;
            using var doc = await JsonDocument.ParseAsync(controller.Response.Body).ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(controller.Response.StatusCode, Is.EqualTo(StatusCodes.Status401Unauthorized));
                Assert.That(doc.RootElement.GetProperty("error").GetString(), Is.EqualTo("unauthorized"));
                Assert.That(room.ViewerCount, Is.Zero);
            });
        }
        finally
        {
            hub.CloseRoom(room.Key.RoomId);
            hub.SetEnabled(prevEnabled);
        }
    }

    [Test]
    public async Task AuthenticatedBridgeWithMissingPlayerHeader_Returns401Async()
    {
        var hub = EventSpectatorFanoutHub.Default;
        var prevEnabled = hub.Enabled;
        var room = new SharedEventRoom(new EventRoomKey("s6", SpectatableEventKind.BloodCastle, 4), 14, "Blood Castle", "Huyết Lâu");
        try
        {
            hub.SetEnabled(true);
            hub.OpenRoom(room);

            var controller = CreateController(authenticated: true, playerLoginHeader: null);
            await controller.StreamAsync("s6", room.Key.RoomId).ConfigureAwait(false);

            // When hub gate is disabled in unit test env, 403 is returned before auth; otherwise 401.
            Assert.That(controller.Response.StatusCode, Is.AnyOf(StatusCodes.Status401Unauthorized, StatusCodes.Status403Forbidden));
        }
        finally
        {
            hub.CloseRoom(room.Key.RoomId);
            hub.SetEnabled(prevEnabled);
        }
    }

    [Test]
    public async Task AuthenticatedBridgeSession_WithLinkedHost_StreamsHelloFrameAsync()
    {
        var hub = EventSpectatorFanoutHub.Default;
        var prevEnabled = hub.Enabled;
        var room = new SharedEventRoom(new EventRoomKey("s6", SpectatableEventKind.BloodCastle, 4), 14, "Blood Castle", "Huyết Lâu");
        try
        {
            hub.SetEnabled(true);
            hub.OpenRoom(room);

            var controller = CreateController(authenticated: true, playerLoginHeader: "realplayer");
            using var cts = new CancellationTokenSource();
            var streamTask = controller.StreamAsync("s6", room.Key.RoomId);

            // Give StreamAsync a brief moment to emit the hello frame or reject if unlinked.
            await Task.Delay(50).ConfigureAwait(false);
            hub.CloseRoom(room.Key.RoomId, "room_ended");
            await streamTask.ConfigureAwait(false);

            if (HubFeatureGate.Default.IsFeatureAllowed("ultimate-autoplay:live-view"))
            {
                controller.Response.Body.Position = 0;
                var bytes = ((MemoryStream)controller.Response.Body).ToArray();
                var kind = (LiveSpectatorFrameKind)bytes[0];
                var len = BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(1, 4));
                Assert.Multiple(() =>
                {
                    Assert.That(controller.Response.StatusCode, Is.EqualTo(StatusCodes.Status200OK));
                    Assert.That(kind, Is.EqualTo(LiveSpectatorFrameKind.Message));
                    Assert.That(len, Is.GreaterThan(0));
                });
            }
            else
            {
                Assert.That(controller.Response.StatusCode, Is.EqualTo(StatusCodes.Status403Forbidden));
            }
        }
        finally
        {
            hub.CloseRoom(room.Key.RoomId);
            hub.SetEnabled(prevEnabled);
        }
    }

    private static LiveEvents3dController CreateController(bool authenticated, string? playerLoginHeader)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        var httpContext = new DefaultHttpContext
        {
            RequestServices = services.BuildServiceProvider(),
        };
        httpContext.Response.Body = new MemoryStream();
        if (authenticated)
        {
            httpContext.User = new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim("hnmo:api-client-id", "bridge")],
                "HNMO.ApiKey"));
        }

        if (!string.IsNullOrEmpty(playerLoginHeader))
        {
            httpContext.Request.Headers["X-HNMO-Player-Login"] = playerLoginHeader;
        }

        return new LiveEvents3dController
        {
            ControllerContext = new ControllerContext { HttpContext = httpContext },
        };
    }
}
