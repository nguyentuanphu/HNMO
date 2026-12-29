// <copyright file="Batch12ConnectLoginResilienceTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests.MessageHandler;

using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.Interfaces;
using HNMO.Network;
using HNMO.Network.Xor;

/// <summary>Resilience tests for 0xF1 0x01 login packet routing across valid, truncated, wrong-header, and oversized frames.</summary>
[TestFixture]
internal sealed class Batch12ConnectLoginResilienceTests : HandlerTestBase
{
    /// <summary>Configures synthetic protocol keys and version mappings.</summary>
    [SetUp]
    public void SetUpLoginResilience()
    {
        this.World.Servers.Answers[nameof(ILoginServer.TryLoginAsync)] = _ => true;
        ProtocolKeyStore.Configure(new LoginAndCharacterHandlerTests.Keys());
        ClientVersionResolver.Register("10404"u8.ToArray(), SeasonSix);
    }

    /// <summary>Resets synthetic protocol keys.</summary>
    [TearDown]
    public void TearDownLoginResilience() => ProtocolKeyStore.Reset();

    /// <summary>Verifies 0xF1 0x01 rejects truncated/wrong-header frames safely, accepts oversized C3 login frame layout, and releases seats on disconnect.</summary>
    /// <param name="header">Packet header byte.</param>
    /// <param name="length">Total packet byte length.</param>
    /// <param name="expectedAccepted">Whether login succeeds.</param>
    /// <returns>The task.</returns>
    [TestCase(0xC3, 4, false)]
    [TestCase(0xC3, 47, false)]
    [TestCase(0xC1, 60, false)]
    [TestCase(0xC3, 60, true)]
    [TestCase(0xC3, 128, true)]
    public async Task LoginPacketBoundaryRoutingAndSeatCleanupAsync(byte header, int length, bool expectedAccepted)
    {
        var seats = new LicensedPlaces();
        this.World.LicensedPlaces = seats;

        using (var ctx = this.World.PersistenceContextProvider.CreateNewPlayerContext(this.World.Configuration))
        {
            var account = ctx.CreateNew<Account>();
            account.LoginName = "b12hero";
            account.PasswordHash = BCrypt.Net.BCrypt.HashPassword("SafePass123!", 4);
            await ctx.SaveChangesAsync().ConfigureAwait(false);
        }

        this.Player.Account = null;
        this.Player.ClientVersion = Classic;
        await this.Player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
        this.Connection.TakePackets();

        var packet = new byte[length];
        packet[0] = header;
        packet[1] = (byte)Math.Min(length, 255);
        if (length >= 4)
        {
            packet[2] = 0xF1;
            packet[3] = 0x01;
        }

        if (length >= 60)
        {
            WriteEncrypted("b12hero", packet.AsSpan(4, 10));
            WriteEncrypted("SafePass123!", packet.AsSpan(14, 20));
            System.Text.Encoding.UTF8.GetBytes("10404").CopyTo(packet.AsSpan(38, 5));
        }

        await this.Connection.ReceiveAsync(packet).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(this.Player.PlayerState.CurrentState, Is.EqualTo(expectedAccepted ? PlayerState.Authenticated : PlayerState.LoginScreen));
            Assert.That(seats.TotalActiveCount, Is.EqualTo(expectedAccepted ? 1 : 0));
        });

        this.Problems.Clear();
        await this.Player.DisconnectAsync().ConfigureAwait(false);
        Assert.That(seats.TotalActiveCount, Is.Zero);
    }

    private static void WriteEncrypted(string text, Span<byte> destination)
    {
        System.Text.Encoding.UTF8.GetBytes(text).CopyTo(destination);
        new Xor3Encryptor().Encrypt(destination);
    }
}
