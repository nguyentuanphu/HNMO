// <copyright file="LiveEventTicketHandlerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using System.Threading;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameServer.MessageHandler;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

/// <summary>
/// Unit tests for <see cref="HnmoLiveEventTicketRequestHandlerPlugIn"/> (<c>F5 8B</c> -&gt; <c>C2 F5 8C</c>).
/// </summary>
[TestFixture]
public sealed class LiveEventTicketHandlerTests
{
    private static GameContext CreateGameContext()
    {
        var gameConfig = PlayerTestHelper.CreateGameConfiguration();
        var mapInitializer = new MapInitializer(gameConfig, new NullLogger<MapInitializer>(), NullDropGenerator.Instance, null);
        var gameContext = new GameContext(
            gameConfig,
            new InMemoryPersistenceContextProvider(),
            mapInitializer,
            new NullLoggerFactory(),
            new PlugInManager(null, new NullLoggerFactory(), null, null),
            NullDropGenerator.Instance,
            new ConfigurationChangeMediator());
        mapInitializer.PlugInManager = gameContext.PlugInManager;
        mapInitializer.PathFinderPool = gameContext.PathFinderPool;
        return gameContext;
    }

    private static byte[] BuildRequestPacket() => [0xC1, 0x04, 0xF5, HnmoLiveEventTicketRequestHandlerPlugIn.RequestSubCode];

    [Test]
    public async Task Disabled_ReturnsOkFalseWithNoTicketAsync()
    {
        await using var gameContext = CreateGameContext();
        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        player.Account!.LoginName = "viewer1";

        var sharedCalls = 0;
        var sharedStore = new RecordingSharedStore(() => sharedCalls++);
        var ticketStore = new WebLoginTicketStore();
        string? capturedJson = null;

        var handler = new HnmoLiveEventTicketRequestHandlerPlugIn
        {
            IsEnabledOverride = static () => false,
            SeasonProviderOverride = static () => "s6",
            ServerIdProviderOverride = static _ => "3",
            TicketStoreOverride = ticketStore,
            SharedTicketStoreProviderOverride = () => sharedStore,
            SendJsonOverride = (_, json) =>
            {
                capturedJson = json;
                return ValueTask.CompletedTask;
            },
        };

        await handler.HandlePacketAsync(player, BuildRequestPacket()).ConfigureAwait(false);

        Assert.That(capturedJson, Is.Not.Null);
        using var doc = JsonDocument.Parse(capturedJson!);
        var root = doc.RootElement;
        Assert.Multiple(() =>
        {
            Assert.That(root.GetProperty("ok").GetBoolean(), Is.False);
            Assert.That(root.GetProperty("error").GetString(), Is.EqualTo("disabled"));
            Assert.That(root.TryGetProperty("ticket", out _), Is.False);
            Assert.That(sharedCalls, Is.Zero);
        });
    }

    [Test]
    public async Task Enabled_ReturnsOkTrueWithScopedTicketAndExpectedMetadataAsync()
    {
        await using var gameContext = CreateGameContext();
        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        player.Account!.LoginName = "viewer2";

        var sharedCalls = 0;
        var sharedStore = new RecordingSharedStore(() => sharedCalls++);
        var ticketStore = new WebLoginTicketStore();
        string? capturedJson = null;

        var handler = new HnmoLiveEventTicketRequestHandlerPlugIn
        {
            IsEnabledOverride = static () => true,
            SeasonProviderOverride = static () => "s6",
            ServerIdProviderOverride = static _ => "7",
            TicketStoreOverride = ticketStore,
            SharedTicketStoreProviderOverride = () => sharedStore,
            SendJsonOverride = (_, json) =>
            {
                capturedJson = json;
                return ValueTask.CompletedTask;
            },
        };

        await handler.HandlePacketAsync(player, BuildRequestPacket()).ConfigureAwait(false);

        Assert.That(capturedJson, Is.Not.Null);
        using var doc = JsonDocument.Parse(capturedJson!);
        var root = doc.RootElement;
        var ticket = root.GetProperty("ticket").GetString();
        Assert.Multiple(() =>
        {
            Assert.That(root.GetProperty("ok").GetBoolean(), Is.True);
            Assert.That(ticket, Is.Not.Null.And.Not.Empty);
            Assert.That(root.GetProperty("expiresInSeconds").GetInt32(), Is.EqualTo(60));
            Assert.That(root.GetProperty("loginName").GetString(), Is.EqualTo("viewer2"));
            Assert.That(root.GetProperty("serverId").GetString(), Is.EqualTo("7"));
            Assert.That(root.GetProperty("season").GetString(), Is.EqualTo("s6"));
            Assert.That(root.GetProperty("purpose").GetString(), Is.EqualTo("watch"));
            Assert.That(sharedCalls, Is.Zero);
        });

        // Watch ticket MUST be refused by game sign-in stores before watch redeem.
        Assert.Multiple(() =>
        {
            Assert.That(ticketStore.TryRedeemScoped("viewer2", ticket, "7", "s6").Ok, Is.False);
            Assert.That(ticketStore.TryRedeem("viewer2", ticket!), Is.False);
        });
        Assert.That(await ticketStore.TryRedeemAsync("viewer2", ticket!, sharedStore).ConfigureAwait(false), Is.False);

        // Watch redeem succeeds once.
        Assert.That(ticketStore.TryRedeemWatchTicket("viewer2", ticket, "7", "s6").Ok, Is.True);
        Assert.That(ticketStore.TryRedeemWatchTicket("viewer2", ticket, "7", "s6").Ok, Is.False);

        // Watch ticket MUST still be refused by game sign-in stores after watch redeem.
        Assert.Multiple(() =>
        {
            Assert.That(ticketStore.TryRedeemScoped("viewer2", ticket, "7", "s6").Ok, Is.False);
            Assert.That(ticketStore.TryRedeem("viewer2", ticket!), Is.False);
        });
        Assert.That(await ticketStore.TryRedeemAsync("viewer2", ticket!, sharedStore).ConfigureAwait(false), Is.False);

        // Game sign-in scoped ticket MUST be refused by watch redeem.
        var (gameScopedTicket, _) = ticketStore.IssueScoped("viewer2", "7", "s6", TimeSpan.FromSeconds(60));
        Assert.That(ticketStore.TryRedeemWatchTicket("viewer2", gameScopedTicket, "7", "s6").Ok, Is.False);

        var frame = HnmoLiveEventTicketRequestHandlerPlugIn.BuildResponseFrame(capturedJson!);
        Assert.Multiple(() =>
        {
            Assert.That(frame[0], Is.EqualTo(0xC2));
            Assert.That(BinaryPrimitives.ReadUInt16BigEndian(frame.AsSpan(1, 2)), Is.EqualTo(frame.Length));
            Assert.That(frame[3], Is.EqualTo(0xF5));
            Assert.That(frame[4], Is.EqualTo(0x8C));
            Assert.That(Encoding.UTF8.GetString(frame, 5, frame.Length - 5), Is.EqualTo(capturedJson));
        });
    }

    [Test]
    public async Task ShortPacket_IsIgnoredWithoutSendingReplyAsync()
    {
        await using var gameContext = CreateGameContext();
        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        player.Account!.LoginName = "viewer3";

        var sent = false;
        var handler = new HnmoLiveEventTicketRequestHandlerPlugIn
        {
            IsEnabledOverride = static () => true,
            SendJsonOverride = (_, _) =>
            {
                sent = true;
                return ValueTask.CompletedTask;
            },
        };

        await handler.HandlePacketAsync(player, new byte[] { 0xC1, 0x03, 0xF5 }).ConfigureAwait(false);
        Assert.That(sent, Is.False);
    }

    private sealed class RecordingSharedStore(Action onAdd) : ISharedLoginTicketStore
    {
        public ValueTask AddAsync(string ticketHash, string loginName, DateTimeOffset expiresAtUtc, CancellationToken cancellationToken = default)
        {
            onAdd();
            return ValueTask.CompletedTask;
        }

        public ValueTask<(string LoginName, DateTimeOffset ExpiresAtUtc)?> TakeAsync(string ticketHash, CancellationToken cancellationToken = default)
            => ValueTask.FromResult<(string LoginName, DateTimeOffset ExpiresAtUtc)?>(null);
    }
}
