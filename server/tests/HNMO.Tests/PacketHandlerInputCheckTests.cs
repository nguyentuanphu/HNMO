// <copyright file="PacketHandlerInputCheckTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.GameLogic;
using HNMO.GameServer.MessageHandler;
using HNMO.GameServer.MessageHandler.CashShop;
using HNMO.GameServer.MessageHandler.Character;
using HNMO.GameServer.MessageHandler.Guild;
using HNMO.GameServer.MessageHandler.Items;
using HNMO.GameServer.MessageHandler.Login;
using HNMO.GameServer.MessageHandler.Messenger;
using HNMO.GameServer.MessageHandler.MiniGames;
using HNMO.GameServer.MessageHandler.MuHelper;
using HNMO.GameServer.MessageHandler.Pet;
using HNMO.GameServer.MessageHandler.PlayerShop;
using HNMO.GameServer.MessageHandler.Vault;

/// <summary>
/// Tests that the packet handlers ignore packets which are too short or contain unknown values, instead of raising an
/// exception.
/// </summary>
[TestFixture]
public class PacketHandlerInputCheckTests
{
    private const int LongestGenericPacket = 16;

    private static IEnumerable<Type> HandlerTypes => typeof(IPacketHandlerPlugInBase).Assembly.GetTypes()
        .Where(type => type is { IsAbstract: false, IsInterface: false, IsGenericTypeDefinition: false }
                       && typeof(IPacketHandlerPlugInBase).IsAssignableFrom(type)
                       && !typeof(GroupPacketHandlerPlugIn).IsAssignableFrom(type))
        .OrderBy(type => type.FullName, StringComparer.Ordinal);

    /// <summary>
    /// No handler reads beyond the end of a packet. This includes the handlers which are added later.
    /// </summary>
    /// <param name="handlerType">The type of the handler.</param>
    [TestCaseSource(nameof(HandlerTypes))]
    public async ValueTask HandlerDoesNotReadBeyondTheEndAsync(Type handlerType)
    {
        var handler = (IPacketHandlerPlugInBase)Activator.CreateInstance(handlerType, nonPublic: true)!;
        var gameContext = GameContextTestHelper.CreateGameContext();
        var smallestLength = handler is ISubPacketHandlerPlugIn ? 4 : 3;
        for (var length = smallestLength; length <= LongestGenericPacket; length++)
        {
            // A new player each time, because some commands are limited to a few per second and player.
            var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
            await AssertNoReadBeyondTheEndAsync(handler, player, length).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// The same for packets which are one byte shorter than what their handler needs, where it needs more than the test above covers.
    /// </summary>
    /// <param name="handlerType">The type of the handler.</param>
    /// <param name="length">The length of the packet.</param>
    [TestCase(typeof(CashShopItemBuyRequestHandlerPlugIn), 21)]
    [TestCase(typeof(CashShopItemGiftRequestHandlerPlugIn), 37)]
    [TestCase(typeof(ChatRoomInvitationRequestPlugIn), 19)]
    [TestCase(typeof(GuildCreateHandlerPlugIn), 43)]
    [TestCase(typeof(GuildCreateHandlerPlugIn075), 42)]
    [TestCase(typeof(MuHelperSaveDataRequestHandlerPlugin), 260)]
    [TestCase(typeof(PlayerShopBuyRequestPacketHandlerPlugIn), 16)]
    public async ValueTask HandlerOfALongPacketDoesNotReadBeyondTheEndAsync(Type handlerType, int length)
    {
        var handler = (IPacketHandlerPlugInBase)Activator.CreateInstance(handlerType, nonPublic: true)!;
        var player = await CreatePlayerAsync().ConfigureAwait(false);
        await AssertNoReadBeyondTheEndAsync(handler, player, length).ConfigureAwait(false);
    }

    /// <summary>
    /// A packet with an unknown value is ignored.
    /// </summary>
    /// <param name="handlerType">The type of the handler.</param>
    /// <param name="packet">The packet.</param>
    [TestCase(typeof(CharacterStatIncreasePacketHandlerPlugIn), new byte[] { 0xC1, 5, 0xF3, 6, 9 })]
    [TestCase(typeof(PetCommandRequestHandlerPlugIn), new byte[] { 0xC1, 7, 0xA7, 0, 80, 0, 0 })]
    [TestCase(typeof(PetInfoRequestHandlerPlugIn), new byte[] { 0xC1, 6, 0xA9, 0, 99, 0 })]
    [TestCase(typeof(MiniGameOpeningStateRequestHandlerPlugIn), new byte[] { 0xC1, 5, 0x91, 99, 1 })]
    [TestCase(typeof(VaultMoneyHandlerPlugIn), new byte[] { 0xC1, 8, 0x81, 99, 0, 0, 0, 0 })]
    [TestCase(typeof(ItemMoveExtendedHandlerPlugIn), new byte[] { 0xC3, 7, 0x24, 99, 12, 99, 13 })]
    [TestCase(typeof(GuildRelationshipChangeHandlerPlugIn), new byte[] { 0xC1, 7, 0xE5, 99, 99, 0, 1 })]
    [TestCase(typeof(GuildRelationshipChangeResponseHandlerPlugIn), new byte[] { 0xC1, 8, 0xE6, 99, 99, 1, 0, 1 })]
    public async ValueTask UnknownValueIsIgnoredAsync(Type handlerType, byte[] packet)
    {
        var handler = (IPacketHandlerPlugInBase)Activator.CreateInstance(handlerType, nonPublic: true)!;
        var player = await CreatePlayerAsync().ConfigureAwait(false);

        await handler.HandlePacketAsync(player, packet).ConfigureAwait(false);

        Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld));
    }

    /// <summary>
    /// A logout with an unknown type leaves the character in the game.
    /// </summary>
    [Test]
    public async ValueTask LogoutWithUnknownTypeIsIgnoredAsync()
    {
        var player = await CreatePlayerAsync().ConfigureAwait(false);

        await new LogOutHandlerPlugIn().HandlePacketAsync(player, new byte[] { 0xC1, 5, 0xF1, 2, 99 }).ConfigureAwait(false);

        Assert.That(player.SelectedCharacter, Is.Not.Null);
        Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld));
    }

    /// <summary>
    /// The key configuration has another size in each client version, so every size is accepted, but an empty one
    /// doesn't replace the saved one.
    /// </summary>
    /// <param name="size">The size of the configuration.</param>
    /// <param name="isSaved">Whether it's saved.</param>
    [TestCase(0, false)]
    [TestCase(10, true)]
    [TestCase(30, true)]
    public async ValueTask KeyConfigurationOfEverySizeIsSavedAsync(int size, bool isSaved)
    {
        var player = await CreatePlayerAsync().ConfigureAwait(false);
        var before = new byte[] { 1, 2, 3 };
        player.SelectedCharacter!.KeyConfiguration = before;
        var packet = CreatePacket(new CharacterKeyConfigurationPacketHandlerPlugIn(), size + 4);

        await new CharacterKeyConfigurationPacketHandlerPlugIn().HandlePacketAsync(player, packet).ConfigureAwait(false);

        Assert.That(player.SelectedCharacter.KeyConfiguration, Is.EqualTo(isSaved ? new byte[size] : before));
    }

    /// <summary>
    /// The payload of the party options may be anything. What can't be read gets its default value.
    /// </summary>
    /// <param name="payload">The payload.</param>
    [TestCase("[]")]
    [TestCase("5")]
    [TestCase("{")]
    [TestCase("{\"password\":5,\"spot\":{},\"leader\":[],\"minLevel\":\"a\",\"maxLevel\":true}")]
    public void UnreadablePartyOptionsGetDefaultValues(string payload)
    {
        Assert.That(
            HnmoPartyOptionsCommandHandlerPlugIn.ParsePayload(payload),
            Is.EqualTo((string.Empty, string.Empty, string.Empty, 1, 0)));
    }

    private static async ValueTask<Player> CreatePlayerAsync()
        => await PlayerTestHelper.CreatePlayerAsync(GameContextTestHelper.CreateGameContext()).ConfigureAwait(false);

    private static byte[] CreatePacket(IPacketHandlerPlugInBase handler, int length)
    {
        var packet = new byte[length];
        packet[0] = 0xC1;
        packet[1] = (byte)length;
        if (handler is ISubPacketHandlerPlugIn)
        {
            packet[3] = handler.Key;
        }
        else
        {
            packet[2] = handler.Key;
        }

        return packet;
    }

    private static async ValueTask AssertNoReadBeyondTheEndAsync(IPacketHandlerPlugInBase handler, Player player, int length)
    {
        try
        {
            await handler.HandlePacketAsync(player, CreatePacket(handler, length)).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IndexOutOfRangeException or ArgumentOutOfRangeException)
        {
            Assert.Fail($"{handler.GetType().Name} raised an exception for a packet of {length} bytes: {ex}");
        }
        catch (Exception ex)
        {
            // The player and the game of this test are minimal, so a packet which is long enough may fail later on.
            TestContext.Out.WriteLine($"{handler.GetType().Name}, {length} bytes: {ex.GetType().Name}");
        }
    }
}
