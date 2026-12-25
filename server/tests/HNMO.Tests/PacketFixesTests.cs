// <copyright file="PacketFixesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Reflection;
using System.Text;
using System.Threading;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameServer;
using HNMO.GameServer.MessageHandler;
using HNMO.GameServer.MessageHandler.Duel;
using HNMO.GameServer.MessageHandler.Items;
using HNMO.GameServer.MessageHandler.Login;
using HNMO.Interfaces;
using HNMO.Network.Packets.ClientToServer;
using HNMO.Network.PlugIns;
using HNMO.Network.Xor;
using HNMO.Persistence;
using HNMO.Persistence.EntityFramework;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>
/// Regression tests for 1.0.8 packet and persistence defects:
/// F1:01 login length dispatch, <see cref="ClientVersionResolver"/> bounds check,
/// C3 handler <see cref="IPacketHandlerPlugInBase.IsEncryptionExpected"/> alignment,
/// and <see cref="PlayerContext"/> feature-state version increment.
/// </summary>
[TestFixture]
public class PacketFixesTests
{
    /// <summary>
    /// Verifies that <see cref="ClientVersionResolver.Resolve(Span{byte})"/> returns
    /// <see cref="ClientVersionResolver.DefaultVersion"/> instead of throwing on short spans.
    /// </summary>
    [Test]
    public void ClientVersionResolver_ShortSpan_ReturnsDefaultVersion()
    {
        var previousDefault = ClientVersionResolver.DefaultVersion;
        try
        {
            var expected = new ClientVersion(0, 97, ClientLanguage.English);
            ClientVersionResolver.DefaultVersion = expected;

            Assert.That(ClientVersionResolver.Resolve(new byte[] { 0x30, 0x39, 0x37 }), Is.EqualTo(expected));
            Assert.That(ClientVersionResolver.Resolve(Span<byte>.Empty), Is.EqualTo(expected));
        }
        finally
        {
            ClientVersionResolver.DefaultVersion = previousDefault;
        }
    }

    /// <summary>
    /// Verifies that <see cref="LogInHandlerPlugIn"/> decodes 50-byte <see cref="LoginShortPassword"/>
    /// instead of misrouting it to <see cref="LoginLongPassword"/>.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task LogInHandler_ShortPassword50Bytes_DecodesUsernameAndPasswordProperlyAsync()
    {
        var playerContext = new Mock<IPlayerContext> { DefaultValue = DefaultValue.Mock };
        string? capturedUser = null;
        string? capturedPass = null;
        playerContext.Setup(c => c.AuthenticateAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Callback<string, string, CancellationToken>((u, p, _) =>
            {
                capturedUser = u;
                capturedPass = p;
            })
            .Returns(ValueTask.FromResult<AccountState?>(null));

        await using var gameContext = LoginTestSetup.CreateGameServerContext(
            LoginTestSetup.CreatePersistence(playerContext.Object),
            new Mock<ILoginServer>().Object);
        var player = new LoginTestPlayer(gameContext);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);

        var encryptor = new Xor3Encryptor(0);
        var packet = new byte[LoginShortPassword.Length];
        packet[0] = 0xC3;
        packet[1] = (byte)packet.Length;
        packet[2] = LoginShortPassword.Code;
        packet[3] = LoginShortPassword.SubCode;
        var msg = new LoginShortPassword(packet);
        Encoding.UTF8.GetBytes("shortuser", msg.Username);
        Encoding.UTF8.GetBytes("pass123456", msg.Password);
        msg.TickCount = 0x11223344;
        Encoding.ASCII.GetBytes("10404", msg.ClientVersion);
        encryptor.Encrypt(msg.Username);
        encryptor.Encrypt(msg.Password);

        await new LogInHandlerPlugIn().HandlePacketAsync(player, packet).ConfigureAwait(false);

        Assert.That(capturedUser, Is.EqualTo("shortuser"));
        Assert.That(capturedPass, Is.EqualTo("pass123456"));
    }

    /// <summary>
    /// Verifies that <see cref="LogInHandlerPlugIn"/> decodes 48-byte <see cref="Login075"/> cleanly
    /// without misrouting to <see cref="LoginLongPassword"/> or throwing on 3-byte version span.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task LogInHandler_Login075_48Bytes_DecodesWithoutCrashAsync()
    {
        var playerContext = new Mock<IPlayerContext> { DefaultValue = DefaultValue.Mock };
        string? capturedUser = null;
        string? capturedPass = null;
        playerContext.Setup(c => c.AuthenticateAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Callback<string, string, CancellationToken>((u, p, _) =>
            {
                capturedUser = u;
                capturedPass = p;
            })
            .Returns(ValueTask.FromResult<AccountState?>(null));

        await using var gameContext = LoginTestSetup.CreateGameServerContext(
            LoginTestSetup.CreatePersistence(playerContext.Object),
            new Mock<ILoginServer>().Object);
        var player = new LoginTestPlayer(gameContext);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);

        var encryptor = new Xor3Encryptor(0);
        var packet = new byte[Login075.Length];
        packet[0] = 0xC3;
        packet[1] = (byte)packet.Length;
        packet[2] = Login075.Code;
        packet[3] = Login075.SubCode;
        var msg = new Login075(packet);
        Encoding.UTF8.GetBytes("olduser", msg.Username);
        Encoding.UTF8.GetBytes("oldpass123", msg.Password);
        msg.TickCount = 0x55667788;
        Encoding.ASCII.GetBytes("075", msg.ClientVersion);
        encryptor.Encrypt(msg.Username);
        encryptor.Encrypt(msg.Password);

        Assert.DoesNotThrowAsync(async () => await new LogInHandlerPlugIn().HandlePacketAsync(player, packet).ConfigureAwait(false));
        Assert.That(capturedUser, Is.EqualTo("olduser"));
        Assert.That(capturedPass, Is.EqualTo("oldpass123"));
    }

    /// <summary>
    /// Verifies that truncated <c>F1:01</c> packets shorter than <see cref="Login075.Length"/>
    /// are ignored safely without throwing or invoking authentication.
    /// </summary>
    /// <param name="length">Truncated packet length.</param>
    /// <returns>A task.</returns>
    [TestCase(4)]
    [TestCase(31)]
    [TestCase(41)]
    [TestCase(47)]
    public async Task LogInHandler_TruncatedPacket_IgnoredWithoutThrowingAsync(int length)
    {
        var playerContext = new Mock<IPlayerContext> { DefaultValue = DefaultValue.Mock };
        await using var gameContext = LoginTestSetup.CreateGameServerContext(
            LoginTestSetup.CreatePersistence(playerContext.Object),
            new Mock<ILoginServer>().Object);
        var player = new LoginTestPlayer(gameContext);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);

        var packet = new byte[length];
        packet[0] = 0xC3;
        packet[1] = (byte)length;
        packet[2] = LoginLongPassword.Code;
        packet[3] = LoginLongPassword.SubCode;

        Assert.DoesNotThrowAsync(async () => await new LogInHandlerPlugIn().HandlePacketAsync(player, packet).ConfigureAwait(false));
        playerContext.Verify(c => c.AuthenticateAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>
    /// Verifies that all 16 handlers whose packet definitions declare a <c>C3</c> header expect encryption.
    /// </summary>
    [Test]
    public void SixteenC3Handlers_ExpectEncryption()
    {
        IPacketHandlerPlugInBase[] handlers =
        [
            new PingHandlerPlugIn(),
            new WarpGateHandler075PlugIn(),
            new WarpGateHandlerPlugIn(),
            new AreaSkillHitHandlerPlugIn095(),
            new DropItemHandlerPlugIn(),
            new ItemMoveExtendedHandlerPlugIn(),
            new ItemMoveHandlerPlugIn(),
            new ConsumeItemHandlerPlugIn(),
            new BuyNpcItemHandlerPlugIn(),
            new SellItemToNpcHandlerPlugIn(),
            new DuelStartRequestHandlerPlugIn(),
            new DuelStartResponseHandlerPlugIn(),
            new DuelStopResponseHandlerPlugIn(),
            new DuelChannelJoinRequestHandlerPlugIn(),
            new DuelChannelQuitRequestHandlerPlugIn(),
            new LogOutHandlerPlugIn(),
        ];

        var notEncrypted = handlers
            .Where(h => !h.IsEncryptionExpected)
            .Select(h => h.GetType().Name)
            .ToList();

        Assert.That(notEncrypted, Is.Empty, "All 16 handlers for C3-framed C2S packets must enforce IsEncryptionExpected.");
    }

    /// <summary>
    /// Verifies that <see cref="MainPacketHandlerPlugInContainer"/> drops unencrypted <c>C1</c> frames
    /// targeting a newly enforced <c>C3</c> handler (e.g. <see cref="DropItemHandlerPlugIn"/>).
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task Container_DropsUnencryptedC1ForDropItemRequestAsync()
    {
        var manager = new PlugInManager(null, new NullLoggerFactory(), null, null);
        manager.RegisterPlugIn<IPacketHandlerPlugIn, DropItemHandlerPlugIn>();
        var versionProvider = new Mock<IClientVersionProvider>();
        versionProvider.Setup(p => p.ClientVersion).Returns(new ClientVersion(6, 3, ClientLanguage.English));

        using var container = new MainPacketHandlerPlugInContainer(versionProvider.Object, manager, new NullLoggerFactory());
        container.Initialize();

        var handler = container[DropItemRequest.Code];
        Assert.That(handler, Is.InstanceOf<DropItemHandlerPlugIn>());
        Assert.That(handler!.IsEncryptionExpected, Is.True);

        var playerContext = new Mock<IPlayerContext> { DefaultValue = DefaultValue.Mock };
        await using var gameContext = LoginTestSetup.CreateGameServerContext(
            LoginTestSetup.CreatePersistence(playerContext.Object),
            new Mock<ILoginServer>().Object);
        var player = new LoginTestPlayer(gameContext);

        // Build an unencrypted C1 DropItemRequest packet; container must drop it before invoking the handler.
        var c1Packet = new byte[DropItemRequest.Length];
        c1Packet[0] = 0xC1;
        c1Packet[1] = (byte)c1Packet.Length;
        c1Packet[2] = DropItemRequest.Code;

        var handleMethod = typeof(PacketHandlerPlugInContainer<IPacketHandlerPlugIn>)
            .GetMethod("HandlePacketAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var task = (ValueTask)handleMethod.Invoke(container, [player, new Memory<byte>(c1Packet), handler])!;
        await task.ConfigureAwait(false);
        playerContext.VerifyNoOtherCalls();
    }

    /// <summary>
    /// Verifies that <see cref="PlayerContext"/> feature-state upsert SQL initializes version to 1
    /// and increments <c>hnmo.player_feature_state.version</c> on conflict so optimistic concurrency holds.
    /// </summary>
    [Test]
    public void PlayerContext_UpsertFeatureStateSql_IncrementsVersionOnConflict()
    {
        var field = typeof(PlayerContext).GetField("UpsertFeatureStateSql", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
        Assert.That(field, Is.Not.Null, "Expected PlayerContext.UpsertFeatureStateSql constant.");
        var sql = (string)field!.GetRawConstantValue()!;
        Assert.That(sql, Does.Contain("version"));
        Assert.That(sql, Does.Contain("hnmo.player_feature_state.version + 1"));
    }
}
