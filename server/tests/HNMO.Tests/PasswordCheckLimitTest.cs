// <copyright file="PasswordCheckLimitTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.GameLogic;
using HNMO.GameLogic.Views.Vault;
using HNMO.GameServer.MessageHandler;
using HNMO.GameServer.MessageHandler.Vault;
using HNMO.Network.Packets.ClientToServer;
using Moq;

/// <summary>
/// A client can't keep a processor busy with password checks.
/// </summary>
[TestFixture]
public class PasswordCheckLimitTest
{
    private const string Right = "right";

    private const string Pin = "1234";

    /// <summary>In a loop only the first few packets are checked, for both packets of the vault PIN together.</summary>
    [Test]
    public async Task ALoopOfWrongPasswordsIsCutOffAsync()
    {
        var player = await CreatePlayerAsync().ConfigureAwait(false);
        for (var i = 0; i < 20; i++)
        {
            await new RemoveVaultPinPlugIn().HandlePacketAsync(player, CreateRemovePacket("wrong")).ConfigureAwait(false);
            await new SetVaultPinPlugIn().HandlePacketAsync(player, CreateSetPacket("wrong")).ConfigureAwait(false);
        }

        var answers = Mock.Get(player.ViewPlugIns.GetPlugIn<IShowVaultLockChangeResponse>()!).Invocations.Count;
        Assert.That(answers, Is.InRange(PasswordCheckLimit.Burst, PasswordCheckLimit.Burst + 5));
    }

    /// <summary>After a typing error the right password still works.</summary>
    [Test]
    public async Task ATypingErrorIsNoProblemAsync()
    {
        var player = await CreatePlayerAsync().ConfigureAwait(false);
        await new RemoveVaultPinPlugIn().HandlePacketAsync(player, CreateRemovePacket("wrong")).ConfigureAwait(false);
        Assert.That(player.Account!.VaultPassword, Is.EqualTo(Pin));

        await new RemoveVaultPinPlugIn().HandlePacketAsync(player, CreateRemovePacket(Right)).ConfigureAwait(false);
        Assert.That(player.Account!.VaultPassword, Is.Empty);
    }

    private static async Task<Player> CreatePlayerAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.Account!.PasswordHash = BCrypt.Net.BCrypt.HashPassword(Right, 4);
        player.Account.VaultPassword = Pin;
        return player;
    }

    private static Memory<byte> CreateRemovePacket(string password)
    {
        var bytes = new byte[RemoveVaultPin.Length];
        _ = new RemoveVaultPin(bytes) { Password = password };
        return bytes;
    }

    private static Memory<byte> CreateSetPacket(string password)
    {
        var bytes = new byte[SetVaultPin.Length];
        _ = new SetVaultPin(bytes) { Pin = 1234, Password = password };
        return bytes;
    }
}
