// <copyright file="GameDayTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.Network.Packets;
using HNMO.Network.Packets.ClientToServer;
using Microsoft.Extensions.DependencyInjection;
using static HNMO.Startup.Tests.JourneySteps;

/// <summary>What a player does on a usual day, through the real ports and with the real rows: server list, items, a shop, another map, a skill.</summary>
[TestFixture]
[NonParallelizable]
internal sealed class GameDayTests
{
    private const string Trader = "test4Dk";
    private const string Wizard = "testgmDw";
    private const byte HelmSlot = 2;
    private const byte JewelSlot = 12;
    private const int NoriaWarp = 3;
    private const int Noria = 3;
    private const int EnergyBall = 17;

    /// <summary>Each of the two lists of a realm gives the port for its own clients, and they can log in there; also after the lists started again.</summary>
    /// <param name="season">The key of the realm.</param>
    /// <param name="version">The version of the client at the first list.</param>
    /// <returns>The task.</returns>
    [TestCase("s6", "10404")]
    [TestCase("s9", "10404")]
    [TestCase("arena", "10404")]
    [TestCase("classic", "09704")]
    public async Task EachListHasItsPortAsync(string season, string version)
    {
        var offset = RunningRealm.FindPortOffset();
        var extensions = GetRealContent(offset);
        await using var database = await TestRealmDatabase.CreateAsync(season).ConfigureAwait(false);
        await using (var realm = await RunningRealm.StartAsync(season, extensions, offset, database.ConnectionSettings, args: "-autostart").ConfigureAwait(false))
        {
            await CheckListsAsync(realm).ConfigureAwait(false);
            await realm.Services.GetRequiredService<ConnectServerContainer>().RestartAllAsync(CancellationToken.None).ConfigureAwait(false);
            await CheckListsAsync(realm).ConfigureAwait(false);
        }

        CheckProblems(extensions);

        async Task CheckListsAsync(RunningRealm realm)
        {
            foreach (var (listPort, port, client) in new[] { (44405, 45901, version), (44406, 45902, "20404") })
            {
                var found = await FindServerAsync(listPort + realm.PortOffset, client).ConfigureAwait(false) - realm.PortOffset;
                Assert.That(found, Is.EqualTo(port), $"The port which the list {listPort} gives");
                await using var player = await ConnectAsync(realm, found, client).ConfigureAwait(false);
                await EnterAsync(realm, player, "test4", Trader).ConfigureAwait(false);
                await LeaveAsync(player, realm, Trader).ConfigureAwait(false);
            }
        }
    }

    /// <summary>A player finds the server in the list, uses items, warps, trades with a merchant, and finds everything again later. Another one kills a monster with a skill.</summary>
    /// <param name="season">The key of the realm.</param>
    /// <param name="listPort">The port of the server list at the first realm.</param>
    /// <param name="port">The port of the game server at the first realm.</param>
    /// <param name="version">The version of the client.</param>
    /// <returns>The task.</returns>
    [TestCase("s6", 44405, 45901, "10404")]
    [TestCase("s6", 44406, 45902, "20404")]
    [TestCase("s9", 44405, 45901, "10404")]
    [TestCase("s9", 44406, 45902, "20404")]
    [TestCase("arena", 44405, 45901, "10404")]
    [TestCase("arena", 44406, 45902, "20404")]
    [TestCase("classic", 44405, 45901, "09704")]
    [TestCase("classic", 44406, 45902, "20404")]
    public async Task UsualDayAsync(string season, int listPort, int port, string version)
    {
        var offset = RunningRealm.FindPortOffset();
        var extensions = GetRealContent(offset);
        await using var database = await TestRealmDatabase.CreateAsync(season).ConfigureAwait(false);
        await using (var realm = await RunningRealm.StartAsync(season, extensions, offset, database.ConnectionSettings, args: "-autostart").ConfigureAwait(false))
        {
            Assert.That(await FindServerAsync(listPort + realm.PortOffset, version).ConfigureAwait(false) - realm.PortOffset, Is.EqualTo(port), "The port which the list gives");
            int money;
            short map;
            await using (var client = await ConnectAsync(realm, port, version).ConfigureAwait(false))
            {
                var player = await EnterAsync(realm, client, "test4", Trader).ConfigureAwait(false);
                await UndressAsync(client, player).ConfigureAwait(false);
                if (season == "arena")
                {
                    await CheckRefusalsAsync(client, player).ConfigureAwait(false);
                }
                else
                {
                    await DropAndPickUpAsync(client, player).ConfigureAwait(false);
                    await WarpAsync(client, player).ConfigureAwait(false);
                }

                map = player.CurrentMap!.Definition.Number;
                await TradeAsync(client, player).ConfigureAwait(false);
                money = player.Money;

                // Back to the list of the characters, and into the game again with the same connection.
                await client.Connection.SendLogOutAsync(LogOutType.BackToCharacterSelection).ConfigureAwait(false);
                Assert.That((await client.WaitForAsync("F102").ConfigureAwait(false))[4], Is.EqualTo((byte)LogOutType.BackToCharacterSelection));
                Assert.That(Encoding.ASCII.GetString(await client.GetCharactersAsync().ConfigureAwait(false)), Does.Contain(Trader));
                await client.EnterAsync(Trader).ConfigureAwait(false);
                await CheckAsync(realm, money, map).ConfigureAwait(false);
                await LeaveAsync(client, realm, Trader).ConfigureAwait(false);
            }

            await using (var client = await ConnectAsync(realm, port, version).ConfigureAwait(false))
            {
                await EnterAsync(realm, client, "test4", Trader).ConfigureAwait(false);
                await CheckAsync(realm, money, map).ConfigureAwait(false);
                await LeaveAsync(client, realm, Trader).ConfigureAwait(false);
            }

            // The accounts of the classic realm have no character with skills.
            if (season != "classic")
            {
                await using var client = await ConnectAsync(realm, port, version).ConfigureAwait(false);
                var player = await EnterAsync(realm, client, "testgm", Wizard).ConfigureAwait(false);
                await KillWithSkillAsync(client, player).ConfigureAwait(false);
                await LeaveAsync(client, realm, Wizard).ConfigureAwait(false);
            }

            Assert.That(await realm.EndAsync().ConfigureAwait(false), Is.Zero);
        }

        CheckProblems(extensions);
    }

    private static async Task<Player> EnterAsync(RunningRealm realm, TestClient client, string account, string character)
    {
        Assert.That(await client.LogInAsync(account).ConfigureAwait(false), Is.EqualTo(1), "The login");
        Assert.That(Encoding.ASCII.GetString(await client.GetCharactersAsync().ConfigureAwait(false)), Does.Contain(character));
        await client.EnterAsync(character).ConfigureAwait(false);
        return await GetPlayerAsync(realm, character).ConfigureAwait(false);
    }

    private static async Task CheckAsync(RunningRealm realm, int money, short map)
    {
        var player = await GetPlayerAsync(realm, Trader).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(player.Money, Is.EqualTo(money), "The money");
            Assert.That(player.CurrentMap!.Definition.Number, Is.EqualTo(map), "The map");
            Assert.That(player.Inventory!.GetItem(HelmSlot), Is.Null, "The place of the helm");
            Assert.That(player.Inventory.Items.Count(x => x.Definition is { Group: 7, Number: 5 }), Is.EqualTo(1), "The helm");
            Assert.That(player.Inventory.Items.Count(x => x.Definition is { Group: 14, Number: 13 }), Is.EqualTo(8), "The jewels");
        });
    }

    /// <summary>Asks the server list for the first server, and then for its port.</summary>
    private static async Task<int> FindServerAsync(int listPort, string version)
    {
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, listPort).ConfigureAwait(false);
        var stream = client.GetStream();
        Assert.That(await ReadPacketAsync(stream).ConfigureAwait(false), Is.EqualTo(new byte[] { 0xC1, 0x04, 0x00, 0x01 }), "The hello");
        await stream.WriteAsync(new byte[] { 0xC1, 0x04, 0xF4, 0x06 }).ConfigureAwait(false);
        var list = await ReadPacketAsync(stream).ConfigureAwait(false);
        var isOld = version[0] == '0';
        Assert.That(list[..5], Is.EqualTo(new byte[] { 0xC2, 0, (byte)list.Length, 0xF4, isOld ? (byte)0x02 : (byte)0x06 }), "The list");
        byte[] request = isOld ? [0xC1, 0x05, 0xF4, 0x03, list[6]] : [0xC1, 0x06, 0xF4, 0x03, list[7], list[8]];
        await stream.WriteAsync(request).ConfigureAwait(false);
        var answer = await ReadPacketAsync(stream).ConfigureAwait(false);
        Assert.That(answer, Has.Length.EqualTo(22));
        Assert.That(Encoding.ASCII.GetString(answer, 4, 16).TrimEnd('\0'), Does.StartWith("127."));
        return BinaryPrimitives.ReadUInt16LittleEndian(answer.AsSpan(20));
    }

    private static async Task<byte[]> ReadPacketAsync(Stream stream)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var head = new byte[3];
        await stream.ReadExactlyAsync(head, limit.Token).ConfigureAwait(false);
        var result = new byte[head[0] == 0xC2 ? (head[1] << 8) | head[2] : head[1]];
        head.CopyTo(result, 0);
        await stream.ReadExactlyAsync(result.AsMemory(3), limit.Token).ConfigureAwait(false);
        return result;
    }

    private static async Task DropAndPickUpAsync(TestClient client, Player player)
    {
        var before = player.CurrentMap!.GetObjects().OfType<DroppedItem>().ToHashSet();
        await client.Connection.SendDropItemRequestAsync(player.Position.X, player.Position.Y, JewelSlot).ConfigureAwait(false);
        DroppedItem? drop = null;
        await WaitUntilAsync(client, () => (drop = player.CurrentMap.GetObjects().OfType<DroppedItem>().FirstOrDefault(x => !before.Contains(x) && x.Item.Definition is { Group: 14, Number: 13 })) is not null, "The jewel isn't on the ground.").ConfigureAwait(false);
        Assert.That(player.Inventory!.GetItem(JewelSlot), Is.Null);
        await client.Connection.SendPickupItemRequestAsync(drop!.Id).ConfigureAwait(false);
        await WaitUntilAsync(client, () => player.Inventory.GetItem(JewelSlot) is not null, "The jewel isn't back.").ConfigureAwait(false);
        Assert.That(player.CurrentMap.GetDrop(drop.Id), Is.Null);
    }

    /// <summary>The arena allows neither to drop something nor to go to another map.</summary>
    private static async Task CheckRefusalsAsync(TestClient client, Player player)
    {
        var (map, money) = (player.CurrentMap, player.Money);
        await client.WaitForAsync("0D").ConfigureAwait(false);
        await client.Connection.SendDropItemRequestAsync(player.Position.X, player.Position.Y, JewelSlot).ConfigureAwait(false);
        Assert.That(Encoding.UTF8.GetString(await client.WaitForAsync("0D").ConfigureAwait(false)), Does.Contain("Arena"));
        await client.Connection.SendWarpCommandRequestAsync(0, NoriaWarp).ConfigureAwait(false);
        Assert.That(Encoding.UTF8.GetString(await client.WaitForAsync("0D").ConfigureAwait(false)), Does.Contain("Arena"));
        Assert.That(player.Inventory!.GetItem(JewelSlot), Is.Not.Null);
        Assert.That((player.CurrentMap, player.Money), Is.EqualTo((map, money)));
    }

    /// <summary>Puts the helm into the bag.</summary>
    private static async Task UndressAsync(TestClient client, Player player)
    {
        var helm = player.Inventory!.GetItem(HelmSlot)!;
        var free = player.Inventory.CheckInvSpace(helm)!.Value;
        if (client.IsExtended)
        {
            await client.Connection.SendItemMoveRequestExtendedAsync(ItemStorageKind.Inventory, HelmSlot, ItemStorageKind.Inventory, free).ConfigureAwait(false);
        }
        else
        {
            // The data of the item is as long as this version writes it. The server doesn't look at it.
            var length = client.ItemLength;
            await client.SendAsync([0xC3, (byte)(7 + length), 0x24, 0, HelmSlot, .. new byte[length], 0, free]).ConfigureAwait(false);
        }

        await WaitUntilAsync(client, () => player.Inventory.GetItem(free) is not null, "The helm isn't in the bag.").ConfigureAwait(false);
        Assert.That(player.Inventory.GetItem(HelmSlot), Is.Null);
    }

    private static async Task WarpAsync(TestClient client, Player player)
    {
        var money = player.Money;
        await client.Connection.SendWarpCommandRequestAsync(0, NoriaWarp).ConfigureAwait(false);
        await client.WaitForAsync("1C").ConfigureAwait(false);
        await client.Connection.SendClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        await WaitUntilAsync(client, () => player.CurrentMap?.Definition.Number == Noria, "The map wasn't entered.").ConfigureAwait(false);
        Assert.That(player.Money, Is.EqualTo(money - 2000));
    }

    /// <summary>Goes to the nearest merchant to whom a way leads, buys the most expensive thing which the player can pay and carry, and sells it.</summary>
    private static async Task TradeAsync(TestClient client, Player player)
    {
        var merchant = player.CurrentMap!.GetObjects().OfType<NonPlayerCharacter>()
            .Where(x => x.Definition is { NpcWindow: NpcWindow.Merchant or NpcWindow.Merchant1, MerchantStore.Items.Count: > 0 })
            .OrderBy(x => GetDistance(x.Position, player.Position))
            .First(x => FindWay(player, x.Position) is { Count: > 0 });
        await WalkNearAsync(client, player, merchant).ConfigureAwait(false);
        await client.Connection.SendTalkToNpcRequestAsync(merchant.Id).ConfigureAwait(false);
        await WaitUntilAsync(client, () => player.OpenedNpc == merchant, "The shop isn't open.").ConfigureAwait(false);
        var money = player.Money;
        var before = player.Inventory!.Items.ToHashSet();
        var offer = merchant.Definition.MerchantStore!.Items.Where(x => player.Inventory.CheckInvSpace(x) is not null).MaxBy(GetPrice)!;
        await client.Connection.SendBuyItemFromNpcRequestAsync(offer.ItemSlot).ConfigureAwait(false);
        Item? item = null;
        await WaitUntilAsync(client, () => (item = player.Inventory.Items.FirstOrDefault(x => !before.Contains(x))) is not null, "Nothing was bought.").ConfigureAwait(false);
        Assert.That(item!.Definition, Is.EqualTo(offer.Definition));
        Assert.That(player.Money, Is.LessThan(money));
        var rest = player.Money;
        await client.Connection.SendSellItemToNpcRequestAsync(item.ItemSlot).ConfigureAwait(false);
        await WaitUntilAsync(client, () => !player.Inventory.Items.Contains(item), "The item wasn't sold.").ConfigureAwait(false);
        await WaitUntilAsync(client, () => player.Money > rest, "There was no money for the item.").ConfigureAwait(false);
        await client.Connection.SendCloseNpcRequestAsync().ConfigureAwait(false);
        await WaitUntilAsync(client, () => player.OpenedNpc is null, "The shop is still open.").ConfigureAwait(false);
        Assert.That(player.Money, Is.LessThan(money), "A merchant pays less than he takes.");

        long GetPrice(Item x) => player.GameContext.ItemPrices.GetBuyingPrice(x) is { } price && price < player.Money ? price : 0;
    }

    private static async Task WalkNearAsync(TestClient client, Player player, ILocateable target)
    {
        while (GetDistance(player.Position, target.Position) > 3)
        {
            await client.PingAsync().ConfigureAwait(false);
            await WalkAsync(client, player, target.Position).ConfigureAwait(false);
        }
    }

    private static async Task KillWithSkillAsync(TestClient client, Player player)
    {
        var end = DateTime.UtcNow + TimeSpan.FromMinutes(2);
        var experience = player.SelectedCharacter!.Experience;
        Monster? target = null;
        while (target is not { IsAlive: false })
        {
            await client.PingAsync().ConfigureAwait(false);
            Assert.That(DateTime.UtcNow, Is.LessThan(end), $"No monster died by the skill. The wizard stands at {player.Position}. Mana: {player.Attributes![Stats.CurrentMana]}. The client got: {client.History}");
            target ??= player.CurrentMap!.GetObjects().OfType<Monster>()
                .Where(x => x.IsAlive && x.Definition.ObjectKind == NpcObjectKind.Monster && !player.CurrentMap.Terrain.IsSafe(x.Position))
                .MinBy(x => GetDistance(x.Position, player.Position))!;
            if (GetDistance(target.Position, player.Position) > 3)
            {
                await WalkAsync(client, player, target.Position).ConfigureAwait(false);
                continue;
            }

            await client.Connection.SendTargetedSkillAsync(EnergyBall, target.Id).ConfigureAwait(false);
            await Task.Delay(300).ConfigureAwait(false);
        }

        Assert.That(player.SelectedCharacter.Experience, Is.GreaterThanOrEqualTo(experience));
    }
}
