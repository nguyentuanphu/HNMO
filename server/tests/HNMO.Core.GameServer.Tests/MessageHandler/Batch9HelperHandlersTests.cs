// <copyright file="Batch9HelperHandlersTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests.MessageHandler;

using HNMO.GameServer.MessageHandler.MuHelper;
using HNMO.GameServer.RemoteView.MuHelper;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Tests MuHelper packet bounds validation and binary settings serialization.</summary>
[TestFixture]
internal class Batch9HelperHandlersTests : HandlerTestBase
{
    /// <summary>MuHelperSaveDataRequestHandlerPlugin saves valid configs and ignores truncated/oversized payloads without overwriting.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SaveDataHandlerValidatesPayloadBoundsAsync()
    {
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        var handler = new MuHelperSaveDataRequestHandlerPlugin();

        // Build valid MuHelperSaveDataRequest packet
        var validPacket = new byte[MuHelperSaveDataRequest.Length];
        var req = new MuHelperSaveDataRequest(validPacket);
        var validPayload = req.HelperData.ToArray();
        validPayload[2] = 0x53; // HuntingRange = 3, ObtainRange = 5
        validPayload[25] = 0x01; // UseHealPotion = true
        validPayload.CopyTo(req.HelperData);

        await handler.HandlePacketAsync(this.Player, validPacket).ConfigureAwait(false);
        Assert.That(this.Player.SelectedCharacter!.MuHelperConfiguration, Is.EqualTo(validPayload));
        Assert.That(this.Player.MuHelperSettings?.HuntingRange, Is.EqualTo(3));
        Assert.That(this.Player.MuHelperSettings?.ObtainRange, Is.EqualTo(5));
        Assert.That(this.Player.MuHelperSettings?.UseHealPotion, Is.True);

        // Truncated payload (< MinimumLength) is ignored without overwriting saved settings
        var shortPacket = new byte[24];
        shortPacket[0] = 0xC2;
        shortPacket[1] = 0;
        shortPacket[2] = (byte)shortPacket.Length;
        shortPacket[3] = 0xAE;
        await handler.HandlePacketAsync(this.Player, shortPacket).ConfigureAwait(false);
        Assert.That(this.Player.SelectedCharacter.MuHelperConfiguration, Is.EqualTo(validPayload));

        // Oversized payload (> MaximumConfigurationBytes) is ignored without overwriting saved settings
        var hugePacket = new byte[MuHelperSaveDataRequestHandlerPlugin.MaximumConfigurationBytes + 20];
        hugePacket[0] = 0xC2;
        hugePacket[1] = (byte)(hugePacket.Length >> 8);
        hugePacket[2] = (byte)(hugePacket.Length & 0xFF);
        hugePacket[3] = 0xAE;
        await handler.HandlePacketAsync(this.Player, hugePacket).ConfigureAwait(false);
        Assert.That(this.Player.SelectedCharacter.MuHelperConfiguration, Is.EqualTo(validPayload));
    }

    /// <summary>MuHelperSettingsSerializer returns null for null/truncated blobs and reads extra item names safely.</summary>
    [Test]
    public void SettingsSerializerChecksMinimumLength()
    {
        Assert.That(MuHelperSettingsSerializer.TryDeserialize(null), Is.Null);
        Assert.That(MuHelperSettingsSerializer.TryDeserialize(new byte[68]), Is.Null);

        var valid = new byte[245];
        "Jewel of Bless"u8.CopyTo(valid.AsSpan(65));
        var parsed = MuHelperSettingsSerializer.TryDeserialize(valid);
        Assert.That(parsed, Is.Not.Null);
        Assert.That(parsed!.ExtraItemNames, Is.EqualTo(new[] { "Jewel of Bless" }));
    }
}
