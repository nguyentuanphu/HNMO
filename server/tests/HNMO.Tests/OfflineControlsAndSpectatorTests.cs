// <copyright file="OfflineControlsAndSpectatorTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.GameLogic;
using HNMO.GameLogic.Offline;
using HNMO.GameServer;
using HNMO.Interfaces;
using HNMO.Persistence;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>
/// Unit tests verifying safe offline controls (<c>not_offlevel</c>, <c>confirm_required</c>, session-only
/// <c>toggle_pickup</c>, <c>return_to_town</c>) and <see cref="SpectatorPacketAllowlist"/>.
/// </summary>
[TestFixture]
public sealed class OfflineControlsAndSpectatorTests
{
    /// <summary>Verifies online non-offline players are rejected with <c>409 not_offlevel</c> and null target returns <c>404</c>.</summary>
    [Test]
    public async Task ExecuteSafeControl_RefusesOnlinePlayerAndMissingTargetAsync()
    {
        var missing = await OfflinePlayer.ExecuteSafeControlAsync(null, new LiveControlRequest("toggle_pickup"));
        Assert.Multiple(() =>
        {
            Assert.That(missing.Accepted, Is.False);
            Assert.That(missing.StatusCode, Is.EqualTo(404));
            Assert.That(missing.ErrorCode, Is.EqualTo(LiveErrorCodes.CharacterNotFound));
        });

        var onlinePlayer = new Player(CreateGameContext());
        var refused = await OfflinePlayer.ExecuteSafeControlAsync(onlinePlayer, new LiveControlRequest("stop_offlevel", Confirm: true));
        Assert.Multiple(() =>
        {
            Assert.That(refused.Accepted, Is.False);
            Assert.That(refused.StatusCode, Is.EqualTo(409));
            Assert.That(refused.ErrorCode, Is.EqualTo(LiveErrorCodes.NotOfflevel));
        });
    }

    /// <summary>Verifies <c>toggle_pickup</c> updates only the session flag, destructive controls require confirm, and <c>return_to_town</c> warps then stops.</summary>
    [Test]
    public async Task ExecuteSafeControl_EnforcesConfirmWarpsThenStopsAndTogglesSessionPickupAsync()
    {
        var account = new HNMO.Persistence.BasicModel.Account { LoginName = "hero_acct" };
        var offline = new OfflinePlayer(CreateGameContext());
        var acctProp = typeof(Player).GetProperty(nameof(Player.Account));
        acctProp!.SetValue(offline, account);

        // Toggle pickup off/on without touching MuHelperConfiguration.
        Assert.That(offline.PickupEnabled, Is.True);
        var pause = await OfflinePlayer.ExecuteSafeControlAsync(offline, new LiveControlRequest("toggle_pickup"));
        Assert.Multiple(() =>
        {
            Assert.That(pause.Accepted, Is.True);
            Assert.That(pause.PickupEnabled, Is.False);
            Assert.That(offline.PickupEnabled, Is.False);
        });

        var unconfirmedStop = await OfflinePlayer.ExecuteSafeControlAsync(offline, new LiveControlRequest("stop_offlevel", Confirm: false));
        Assert.That(unconfirmedStop.Accepted, Is.False);
        Assert.That(unconfirmedStop.ErrorCode, Is.EqualTo(LiveErrorCodes.ConfirmRequired));

        var unconfirmedTown = await OfflinePlayer.ExecuteSafeControlAsync(offline, new LiveControlRequest("return_to_town", Confirm: false));
        Assert.That(unconfirmedTown.Accepted, Is.False);
        Assert.That(unconfirmedTown.ErrorCode, Is.EqualTo(LiveErrorCodes.ConfirmRequired));

        var events = new List<string>();
        var townResult = await OfflinePlayer.ExecuteSafeControlAsync(
            offline,
            new LiveControlRequest("return_to_town", Confirm: true),
            warpToSafezoneAsync: _ => { events.Add("warp"); return Task.CompletedTask; },
            stopOfflineAsync: login => { events.Add($"stop:{login}"); return Task.CompletedTask; });

        Assert.Multiple(() =>
        {
            Assert.That(townResult.Accepted, Is.True);
            Assert.That(townResult.Stopped, Is.True);
            Assert.That(events, Is.EqualTo(new[] { "warp", "stop:hero_acct" }));
        });
    }

    /// <summary>Verifies <see cref="SpectatorPacketAllowlist"/> allows observer world/combat/effect frames and blocks chat, inventory, trade, auth, and ClientToServer packets.</summary>
    [Test]
    public void SpectatorPacketAllowlist_AllowsWorldFramesAndBlocksSensitiveOrClientFrames()
    {
        Assert.Multiple(() =>
        {
            // Allowed ServerToClient world/animation/movement/drop frames.
            Assert.That(SpectatorPacketAllowlist.IsAllowed(SpectatorPacketDirection.ServerToClient, 0x10), Is.True); // Classic walk (0.75/0.97d)
            Assert.That(SpectatorPacketAllowlist.IsAllowed(SpectatorPacketDirection.ServerToClient, 0x12), Is.True); // Players in scope
            Assert.That(SpectatorPacketAllowlist.IsAllowed(SpectatorPacketDirection.ServerToClient, 0x13), Is.True); // Monsters in scope
            Assert.That(SpectatorPacketAllowlist.IsAllowed(SpectatorPacketDirection.ServerToClient, 0x15), Is.True); // Object moved
            Assert.That(SpectatorPacketAllowlist.IsAllowed(SpectatorPacketDirection.ServerToClient, 0x17), Is.True); // ObjectGotKilled
            Assert.That(SpectatorPacketAllowlist.IsAllowed(SpectatorPacketDirection.ServerToClient, 0x18), Is.True); // Animation
            Assert.That(SpectatorPacketAllowlist.IsAllowed(SpectatorPacketDirection.ServerToClient, 0x19), Is.True); // Skill effect
            Assert.That(SpectatorPacketAllowlist.IsAllowed(SpectatorPacketDirection.ServerToClient, 0x20), Is.True); // Ground drops
            Assert.That(SpectatorPacketAllowlist.IsAllowed(SpectatorPacketDirection.ServerToClient, 0x26), Is.True); // HP update
            Assert.That(SpectatorPacketAllowlist.IsAllowed(SpectatorPacketDirection.ServerToClient, 0x26, 0xFE), Is.True);
            Assert.That(SpectatorPacketAllowlist.IsAllowed(SpectatorPacketDirection.ServerToClient, 0x26, 0xFF), Is.True);
            Assert.That(SpectatorPacketAllowlist.IsAllowed(SpectatorPacketDirection.ServerToClient, 0xD4), Is.True); // Object walked

            // Explicitly blocked or removed opcodes/subcodes.
            Assert.That(SpectatorPacketAllowlist.IsAllowed(SpectatorPacketDirection.ServerToClient, 0x16), Is.False); // ExperienceGained
            Assert.That(SpectatorPacketAllowlist.IsAllowed(SpectatorPacketDirection.ServerToClient, 0xD8), Is.False); // Nonexistent
            Assert.That(SpectatorPacketAllowlist.IsAllowed(SpectatorPacketDirection.ServerToClient, 0x26, 0xFD), Is.False); // ItemConsumptionFailed
            Assert.That(SpectatorPacketAllowlist.IsAllowed(SpectatorPacketDirection.ServerToClient, 0x26, null), Is.False);

            // Explicitly blocked sensitive ServerToClient frames.
            Assert.That(SpectatorPacketAllowlist.IsAllowed(SpectatorPacketDirection.ServerToClient, 0x00), Is.False); // Public chat
            Assert.That(SpectatorPacketAllowlist.IsAllowed(SpectatorPacketDirection.ServerToClient, 0x02), Is.False); // Whisper
            Assert.That(SpectatorPacketAllowlist.IsAllowed(SpectatorPacketDirection.ServerToClient, 0x31), Is.False); // Shop/Vault
            Assert.That(SpectatorPacketAllowlist.IsAllowed(SpectatorPacketDirection.ServerToClient, 0x37), Is.False); // Trade items
            Assert.That(SpectatorPacketAllowlist.IsAllowed(SpectatorPacketDirection.ServerToClient, 0x41), Is.False); // Party chat
            Assert.That(SpectatorPacketAllowlist.IsAllowed(SpectatorPacketDirection.ServerToClient, 0x51), Is.False); // Guild chat
            Assert.That(SpectatorPacketAllowlist.IsAllowed(SpectatorPacketDirection.ServerToClient, 0xF1), Is.False); // Login/Auth
            Assert.That(SpectatorPacketAllowlist.IsAllowed(SpectatorPacketDirection.ServerToClient, 0xF3), Is.False); // Private inventory/state

            // Unknown opcode fails closed.
            Assert.That(SpectatorPacketAllowlist.IsAllowed(SpectatorPacketDirection.ServerToClient, 0xEE), Is.False);

            // All ClientToServer packets refused even if opcode is allowlisted for ServerToClient.
            Assert.That(SpectatorPacketAllowlist.IsAllowed(SpectatorPacketDirection.ClientToServer, 0x12), Is.False);
            Assert.That(SpectatorPacketAllowlist.IsAllowed(SpectatorPacketDirection.ClientToServer, 0x15), Is.False);
        });
    }

    /// <summary>Verifies Layer-2 gate refusal, missing login/manager failures, warp error handling, and concurrency lock.</summary>
    [Test]
    public async Task ExecuteSafeControl_EnforcesFeatureGateMissingStateWarpErrorsAndConcurrencyLockAsync()
    {
        var gated = await OfflinePlayer.ExecuteSafeControlAsync(null, new LiveControlRequest("toggle_pickup"), isFeatureAllowed: () => false);
        Assert.Multiple(() =>
        {
            Assert.That(gated.Accepted, Is.False);
            Assert.That(gated.StatusCode, Is.EqualTo(403));
            Assert.That(gated.ErrorCode, Is.EqualTo(LiveErrorCodes.FeatureNotLicensed));
        });

        var noLoginOffline = new OfflinePlayer(CreateGameContext());
        var missingLogin = await OfflinePlayer.ExecuteSafeControlAsync(noLoginOffline, new LiveControlRequest("stop_offlevel", Confirm: true));
        Assert.That(missingLogin.Accepted, Is.False);

        var account = new HNMO.Persistence.BasicModel.Account { LoginName = "hero_acct" };
        var offline = new OfflinePlayer(CreateGameContext());
        typeof(Player).GetProperty(nameof(Player.Account))!.SetValue(offline, account);

        var missingMgr = await OfflinePlayer.ExecuteSafeControlAsync(offline, new LiveControlRequest("stop_offlevel", Confirm: true));
        Assert.That(missingMgr.Accepted, Is.False);
        Assert.That(missingMgr.StatusCode, Is.EqualTo(503));

        var stopCalled = false;
        var warpFail = await OfflinePlayer.ExecuteSafeControlAsync(
            offline,
            new LiveControlRequest("return_to_town", Confirm: true),
            warpToSafezoneAsync: _ => throw new InvalidOperationException("no exit gate"),
            stopOfflineAsync: _ => { stopCalled = true; return Task.CompletedTask; });
        Assert.Multiple(() =>
        {
            Assert.That(warpFail.Accepted, Is.False);
            Assert.That(warpFail.StatusCode, Is.EqualTo(500));
            Assert.That(warpFail.ErrorCode, Is.EqualTo("warp_failed"));
            Assert.That(stopCalled, Is.False);
        });

        var started = new TaskCompletionSource();
        var release = new TaskCompletionSource();
        var firstTask = OfflinePlayer.ExecuteSafeControlAsync(
            offline,
            new LiveControlRequest("stop_offlevel", Confirm: true),
            stopOfflineAsync: async _ => { started.SetResult(); await release.Task; });
        await started.Task;
        var concurrent = await OfflinePlayer.ExecuteSafeControlAsync(offline, new LiveControlRequest("toggle_pickup"));
        release.SetResult();
        var firstResult = await firstTask;

        Assert.Multiple(() =>
        {
            Assert.That(firstResult.Accepted, Is.True);
            Assert.That(concurrent.Accepted, Is.False);
            Assert.That(concurrent.StatusCode, Is.EqualTo(409));
            Assert.That(concurrent.ErrorCode, Is.EqualTo(LiveErrorCodes.ControlBusy));
        });
    }

    private static IGameContext CreateGameContext()
    {
        var provider = new Mock<IPersistenceContextProvider>();
        provider.Setup(p => p.CreateNewPlayerContext(It.IsAny<HNMO.DataModel.Configuration.GameConfiguration>()))
            .Returns(Mock.Of<IPlayerContext>());
        var ctx = new Mock<IGameContext>();
        ctx.SetupGet(c => c.LoggerFactory).Returns(new NullLoggerFactory());
        ctx.SetupGet(c => c.PersistenceContextProvider).Returns(provider.Object);
        ctx.SetupGet(c => c.Configuration).Returns(new HNMO.Persistence.BasicModel.GameConfiguration());
        return ctx.Object;
    }
}
