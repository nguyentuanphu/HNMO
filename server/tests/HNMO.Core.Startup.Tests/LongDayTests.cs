// <copyright file="LongDayTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using System.Text;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameServer;
using HNMO.Network.Packets;
using HNMO.Network.Packets.ClientToServer;
using HNMO.Persistence;
using static HNMO.Startup.Tests.JourneySteps;

/// <summary>
/// A long day of two players, through the real ports and with the real rows: they hunt together, trade, use the vault, and the server stops while both
/// are in the game. Then everything is read again from the database, and the day goes on until one of them dies.
/// </summary>
[TestFixture]
[NonParallelizable]
internal sealed class LongDayTests
{
    private const string Hunter = "test0Dk";
    private const string Novice = "Novice";
    private const string Wizard = "test2Dw";
    private const string Champion = "test9Dk";
    private const byte JewelSlot = 12;
    private const byte VaultJewelSlot = 13;
    private const int Gift = 10_000;
    private const int Savings = 5_000;
    private const int HuntedLevel = 6;
    private const int DeadlyLevel = 14;
    private const int WizardLevel = 21;

    /// <summary>Two players spend a day together, and the server stops in the middle of it.</summary>
    /// <param name="season">The key of the realm.</param>
    /// <param name="port">The port of the client's version at the first realm.</param>
    /// <param name="version">The version of the client.</param>
    /// <returns>The task.</returns>
    /// <remarks>Each realm has it with one of its clients only, because it takes some minutes. The packets of the others are in <see cref="GameDayTests"/>.</remarks>
    [TestCase("s6", 45901, "10404")]
    [TestCase("s9", 45902, "20404")]
    [TestCase("arena", 45902, "20404")]
    [TestCase("classic", 45901, "09704")]
    public async Task LongDayAsync(string season, int port, string version)
    {
        var isArena = season == "arena";
        var offset = RunningRealm.FindPortOffset();
        var extensions = GetRealContent(offset);
        await using var database = await TestRealmDatabase.CreateAsync(season).ConfigureAwait(false);
        string hunterBefore;
        string noviceBefore;
        string championBefore;
        var score = 0;
        byte place = 0;
        await using (var realm = await RunningRealm.StartAsync(season, extensions, offset, database.ConnectionSettings, args: "-autostart").ConfigureAwait(false))
        {
            // At first, because the others would stand among the monsters for all this time.
            await using (var third = await ConnectAsync(realm, port, version).ConfigureAwait(false))
            {
                var champion = await EnterAsync(realm, third, "test9", Champion).ConfigureAwait(false);
                if (isArena)
                {
                    await DevilSquareSteps.CheckRefusalAsync(third, champion).ConfigureAwait(false);
                }
                else
                {
                    score = await DevilSquareSteps.TakePartAsync(third, champion).ConfigureAwait(false);
                }

                championBefore = Describe(champion);
                CheckProblems(extensions);
                await LeaveAsync(third, realm, Champion).ConfigureAwait(false);
            }

            await using var client = await ConnectAsync(realm, port, version).ConfigureAwait(false);
            await using var otherClient = await ConnectAsync(realm, port, version).ConfigureAwait(false);
            var hunter = new Side(client, await EnterAsync(realm, client, "test0", Hunter).ConfigureAwait(false));
            var novice = new Side(otherClient, await CreateNoviceAsync(realm, otherClient).ConfigureAwait(false));
            await MeetAsync(hunter, novice).ConfigureAwait(false);
            var level = novice.Player.Attributes![Stats.Level];
            await HuntAsync(hunter, novice, () => novice.Player.Attributes[Stats.Level] > level).ConfigureAwait(false);
            await UsePointsAsync(novice).ConfigureAwait(false);
            if (isArena)
            {
                await CheckRefusalsAsync(hunter, novice).ConfigureAwait(false);
            }
            else
            {
                await TradeAsync(hunter, novice).ConfigureAwait(false);
                place = await SaveInVaultAsync(hunter).ConfigureAwait(false);
            }

            // Nobody leaves before: the server has to store both by itself.
            hunterBefore = Describe(hunter.Player);
            noviceBefore = Describe(novice.Player);
            Assert.That(await realm.EndAsync().ConfigureAwait(false), Is.Zero);
            await WaitUntilAsync(() => Task.FromResult(!client.Connection.Connected && !otherClient.Connection.Connected), "The clients are still connected.").ConfigureAwait(false);
        }

        await using (var realm = await RunningRealm.StartAsync(season, extensions, offset, database.ConnectionSettings, args: "-autostart").ConfigureAwait(false))
        {
            await using var client = await ConnectAsync(realm, port, version).ConfigureAwait(false);
            await using var otherClient = await ConnectAsync(realm, port, version).ConfigureAwait(false);
            var hunter = new Side(client, await EnterAsync(realm, client, "test0", Hunter).ConfigureAwait(false));
            var novice = new Side(otherClient, await EnterAsync(realm, otherClient, "test2", Novice).ConfigureAwait(false));
            Assert.Multiple(() =>
            {
                Assert.That(Describe(hunter.Player), Is.EqualTo(hunterBefore));
                Assert.That(Describe(novice.Player), Is.EqualTo(noviceBefore));
                Assert.That((hunter.Player.Party, novice.Player.Party), Is.EqualTo(((Party?)null, (Party?)null)), "Parties aren't stored.");
            });
            if (!isArena)
            {
                await TakeFromVaultAsync(hunter, place).ConfigureAwait(false);
            }

            await using (var third = await ConnectAsync(realm, port, version).ConfigureAwait(false))
            {
                var champion = await EnterAsync(realm, third, "test9", Champion).ConfigureAwait(false);
                Assert.That(Describe(champion), Is.EqualTo(championBefore));
                if (!isArena)
                {
                    await DevilSquareSteps.CheckRankingAsync(champion, score).ConfigureAwait(false);
                }

                await LeaveAsync(third, realm, Champion).ConfigureAwait(false);
            }

            // The other player goes on with another character.
            await otherClient.Connection.SendLogOutAsync(LogOutType.BackToCharacterSelection).ConfigureAwait(false);
            await otherClient.WaitForAsync("F102").ConfigureAwait(false);
            await otherClient.GetCharactersAsync().ConfigureAwait(false);
            await otherClient.EnterAsync(Wizard).ConfigureAwait(false);
            var wizard = new Side(otherClient, await GetPlayerAsync(realm, Wizard).ConfigureAwait(false));
            await MeetAsync(hunter, wizard).ConfigureAwait(false);
            var experience = wizard.Player.SelectedCharacter!.Experience;
            await HuntAsync(hunter, wizard, () => wizard.Player.SelectedCharacter.Experience > experience).ConfigureAwait(false);
            await DieAsync(wizard).ConfigureAwait(false);
            var wizardBefore = Describe(wizard.Player);
            await LeaveAsync(otherClient, realm, Wizard).ConfigureAwait(false);
            await using (var again = await ConnectAsync(realm, port, version).ConfigureAwait(false))
            {
                Assert.That(Describe(await EnterAsync(realm, again, "test2", Wizard).ConfigureAwait(false)), Is.EqualTo(wizardBefore));
                await LeaveAsync(again, realm, Wizard).ConfigureAwait(false);
            }

            await LeaveAsync(client, realm, Hunter).ConfigureAwait(false);
            Assert.That(await realm.EndAsync().ConfigureAwait(false), Is.Zero);
        }

        CheckProblems(extensions);
    }

    private static async Task<Player> CreateNoviceAsync(RunningRealm realm, TestClient client)
    {
        Assert.That(await client.LogInAsync("test2").ConfigureAwait(false), Is.EqualTo(1), "The login");
        await client.GetCharactersAsync().ConfigureAwait(false);
        await client.Connection.SendCreateCharacterAsync(Novice, CharacterClassNumber.DarkKnight).ConfigureAwait(false);
        Assert.That((await client.WaitForAsync("F301").ConfigureAwait(false))[4], Is.EqualTo(1), "The new character");
        await client.EnterAsync(Novice).ConfigureAwait(false);
        return await GetPlayerAsync(realm, Novice).ConfigureAwait(false);
    }

    /// <summary>What has to be the same after everything was read again.</summary>
    private static string Describe(Player player)
    {
        var character = player.SelectedCharacter!;
        var attributes = player.Attributes!;
        var vault = player.Account!.Vault;
        return $"""
            {character.Name} in map {player.CurrentMap!.Definition.Number}, level {attributes[Stats.Level]}, {character.Experience} experience, {character.LevelUpPoints} points
            {attributes[Stats.BaseStrength]} strength, {attributes[Stats.BaseAgility]} agility, {attributes[Stats.BaseVitality]} vitality, {attributes[Stats.BaseEnergy]} energy
            {player.Money} money: {DescribeItems(player.Inventory!.Items)}
            {vault?.Money ?? 0} money in the vault: {DescribeItems(vault?.Items ?? [])}
            """;
    }

    private static string DescribeItems(IEnumerable<HNMO.DataModel.Entities.Item> items)
        => string.Join(", ", items.OrderBy(x => x.ItemSlot).Select(x => $"{x.ItemSlot}: {x.Definition!.Group}/{x.Definition.Number}+{x.Level} ({x.Durability}) {x.GetId()}"));

    /// <summary>One comes to the other, and they make a party.</summary>
    private static async Task MeetAsync(Side leader, Side member)
    {
        await WalkNearAsync(member.Client, member.Player, leader.Player).ConfigureAwait(false);
        await leader.Client.Connection.SendPartyInviteRequestAsync(member.Player.Id).ConfigureAwait(false);
        var request = await member.Client.WaitForAsync("40").ConfigureAwait(false);
        Assert.That((request[3] << 8) | request[4], Is.EqualTo(leader.Player.Id), "Who asks for a party");
        await member.Client.Connection.SendPartyInviteResponseAsync(true, leader.Player.Id).ConfigureAwait(false);
        await WaitUntilAsync(member.Client, () => member.Player.Party is not null && member.Player.Party == leader.Player.Party, "There is no party.").ConfigureAwait(false);
        Assert.That(leader.Player.Party!.PartyList, Is.EqualTo(new[] { leader.Player, member.Player }));
        await leader.Client.WaitForAsync("42").ConfigureAwait(false);
        await member.Client.WaitForAsync("42").ConfigureAwait(false);
    }

    /// <summary>Both hit the same monsters.</summary>
    private static async Task HuntAsync(Side leader, Side member, Func<bool> isEnough)
    {
        var end = DateTime.UtcNow + TimeSpan.FromMinutes(5);
        var (experience, other) = (leader.Player.SelectedCharacter!.Experience, member.Player.SelectedCharacter!.Experience);
        Monster? target = null;
        while (!isEnough())
        {
            Assert.That(DateTime.UtcNow, Is.LessThan(end), $"The hunt takes too long. They stand at {leader.Player.Position} and {member.Player.Position} and got {leader.Player.SelectedCharacter.Experience - experience} and {member.Player.SelectedCharacter.Experience - other} experience.");
            if (!leader.Player.IsAlive || !member.Player.IsAlive)
            {
                await ReviveAsync(leader).ConfigureAwait(false);
                await ReviveAsync(member).ConfigureAwait(false);
                target = null;
            }

            target = target is { IsAlive: true } && !(leader.Player.CurrentMap?.Terrain.IsSafe(target.Position) ?? true) ? target : FindMonster(leader.Player, x => x <= HuntedLevel);
            if (target is not null)
            {
                await Task.WhenAll(HitAsync(leader, target), HitAsync(member, target)).ConfigureAwait(false);
            }

            await Task.Delay(300).ConfigureAwait(false);
        }

        Assert.That(leader.Player.SelectedCharacter.Experience, Is.GreaterThan(experience), "Both get experience.");
    }

    /// <summary>Hits a monster, or goes a part of the way to it.</summary>
    private static async Task HitAsync(Side side, Monster target)
    {
        await side.Client.PingAsync().ConfigureAwait(false);
        if (!side.Player.IsAlive)
        {
            return;
        }

        if (GetDistance(target.Position, side.Player.Position) > 1)
        {
            await WalkAsync(side.Client, side.Player, target.Position).ConfigureAwait(false);
            return;
        }

        var direction = side.Player.Position.GetDirectionTo(target.Position).ToPacketByte();
        await side.Client.SendAsync([0xC1, 0x07, side.Client.HitCode, (byte)(target.Id >> 8), (byte)target.Id, 120, direction]).ConfigureAwait(false);
    }

    private static Monster? FindMonster(Player player, Func<float, bool> isRight) => player.CurrentMap?.GetObjects().OfType<Monster>()
        .Where(x => x.IsAlive && x.Definition.ObjectKind == NpcObjectKind.Monster && isRight(x.Attributes[Stats.Level]) && !player.CurrentMap.Terrain.IsSafe(x.Position))
        .MinBy(x => GetDistance(x.Position, player.Position));

    private static async Task ReviveAsync(Side side)
    {
        if (!side.Player.IsAlive)
        {
            await WaitUntilAsync(() => Task.FromResult(side.Player.IsAlive), "The character didn't come back to life.").ConfigureAwait(false);
            await side.Client.Connection.SendClientReadyAfterMapChangeAsync().ConfigureAwait(false);
            await WaitUntilAsync(() => Task.FromResult(side.Player.CurrentMap is not null), "The character isn't in a map.").ConfigureAwait(false);
        }
    }

    /// <summary>Gives a point of the new level to the strength.</summary>
    private static async Task UsePointsAsync(Side side)
    {
        var character = side.Player.SelectedCharacter!;
        var (points, strength) = (character.LevelUpPoints, side.Player.Attributes![Stats.BaseStrength]);
        Assert.That(points, Is.EqualTo(5 * (side.Player.Attributes[Stats.Level] - 1)), "The points of the levels");
        await side.Client.Connection.SendIncreaseCharacterStatPointAsync(CharacterStatAttribute.Strength).ConfigureAwait(false);
        await WaitUntilAsync(side.Client, () => side.Player.Attributes[Stats.BaseStrength] > strength, "The strength didn't grow.").ConfigureAwait(false);
        Assert.That((character.LevelUpPoints, side.Player.Attributes[Stats.BaseStrength]), Is.EqualTo((points - 1, strength + 1)));
    }

    /// <summary>One gives a jewel and money to the other.</summary>
    private static async Task TradeAsync(Side giver, Side taker)
    {
        var jewel = giver.Player.Inventory!.GetItem(JewelSlot)!;
        var (money, otherMoney) = (giver.Player.Money, taker.Player.Money);
        var place = taker.Player.Inventory!.CheckInvSpace(jewel);
        await giver.Client.Connection.SendTradeRequestAsync(taker.Player.Id).ConfigureAwait(false);
        await taker.Client.WaitForAsync("36").ConfigureAwait(false);
        await taker.Client.Connection.SendTradeRequestResponseAsync(true).ConfigureAwait(false);
        await giver.Client.WaitForAsync("37").ConfigureAwait(false);
        await MoveItemAsync(giver.Client, ItemStorageKind.Inventory, JewelSlot, ItemStorageKind.Trade, 0).ConfigureAwait(false);
        await WaitUntilAsync(giver.Client, () => giver.Player.TemporaryStorage!.Items.Contains(jewel), "The jewel isn't offered.").ConfigureAwait(false);
        await giver.Client.Connection.SendSetTradeMoneyAsync(Gift).ConfigureAwait(false);
        await WaitUntilAsync(giver.Client, () => giver.Player.TradingMoney == Gift, "The money isn't offered.").ConfigureAwait(false);
        await giver.Client.Connection.SendTradeButtonStateChangeAsync(TradeButtonState.Checked).ConfigureAwait(false);
        await taker.Client.Connection.SendTradeButtonStateChangeAsync(TradeButtonState.Checked).ConfigureAwait(false);
        await WaitUntilAsync(taker.Client, () => taker.Player.Money == otherMoney + Gift, "The money didn't arrive.").ConfigureAwait(false);
        await WaitUntilAsync(giver.Client, () => giver.Player.PlayerState.CurrentState == PlayerState.EnteredWorld && taker.Player.PlayerState.CurrentState == PlayerState.EnteredWorld, "The trade didn't end.").ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(giver.Player.Money, Is.EqualTo(money - Gift));
            Assert.That(giver.Player.Inventory.GetItem(JewelSlot), Is.Null);
            Assert.That(taker.Player.Inventory.GetItem(place!.Value)?.Definition, Is.EqualTo(jewel.Definition));
        });
    }

    /// <summary>The arena allows neither a trade nor the vault.</summary>
    private static async Task CheckRefusalsAsync(Side one, Side other)
    {
        await one.Client.Connection.SendTradeRequestAsync(other.Player.Id).ConfigureAwait(false);
        Assert.That(await WaitForTextAsync(one.Client).ConfigureAwait(false), Does.Contain("Arena"));
        Assert.That((one.Player.TradeSession, other.Player.TradeSession), Is.EqualTo(((object?)null, (object?)null)));
        var keeper = await GoToVaultAsync(one).ConfigureAwait(false);
        await one.Client.Connection.SendTalkToNpcRequestAsync(keeper.Id).ConfigureAwait(false);
        Assert.That(await WaitForTextAsync(one.Client).ConfigureAwait(false), Does.Contain("Arena"));
        Assert.That((one.Player.Vault, one.Player.OpenedNpc), Is.EqualTo(((IStorage?)null, (NonPlayerCharacter?)null)));
    }

    private static async Task<string> WaitForTextAsync(TestClient client)
    {
        while (true)
        {
            var text = Encoding.UTF8.GetString(await client.WaitForAsync("0D").ConfigureAwait(false));
            if (text.Contains("Arena", StringComparison.Ordinal))
            {
                return text;
            }
        }
    }

    private static async Task<NonPlayerCharacter> GoToVaultAsync(Side side)
    {
        var keeper = side.Player.CurrentMap!.GetObjects().OfType<NonPlayerCharacter>()
            .Where(x => x.Definition.NpcWindow == NpcWindow.VaultStorage)
            .OrderBy(x => GetDistance(x.Position, side.Player.Position))
            .First(x => GetDistance(x.Position, side.Player.Position) <= 1 || FindWay(side.Player, x.Position) is { Count: > 0 });
        await WalkNearAsync(side.Client, side.Player, keeper).ConfigureAwait(false);
        return keeper;
    }

    private static async Task OpenVaultAsync(Side side)
    {
        var keeper = await GoToVaultAsync(side).ConfigureAwait(false);
        await side.Client.Connection.SendTalkToNpcRequestAsync(keeper.Id).ConfigureAwait(false);
        await WaitUntilAsync(side.Client, () => side.Player.Vault is not null && side.Player.OpenedNpc == keeper, "The vault isn't open.").ConfigureAwait(false);
    }

    private static async Task CloseVaultAsync(Side side)
    {
        await side.Client.Connection.SendVaultClosedAsync().ConfigureAwait(false);
        await WaitUntilAsync(side.Client, () => side.Player.Vault is null && side.Player.OpenedNpc is null, "The vault is still open.").ConfigureAwait(false);
    }

    /// <summary>Puts a jewel and money into the vault, and tells the slot of the jewel.</summary>
    private static async Task<byte> SaveInVaultAsync(Side side)
    {
        await OpenVaultAsync(side).ConfigureAwait(false);
        var (money, vault) = (side.Player.Money, side.Player.Vault!);
        var saved = side.Player.Account!.Vault!.Money;
        var jewel = side.Player.Inventory!.GetItem(VaultJewelSlot)!;
        var place = vault.CheckInvSpace(jewel)!.Value;
        await MoveItemAsync(side.Client, ItemStorageKind.Inventory, VaultJewelSlot, ItemStorageKind.Vault, place).ConfigureAwait(false);
        await WaitUntilAsync(side.Client, () => vault.GetItem(place)?.Definition == jewel.Definition, "The jewel isn't in the vault.").ConfigureAwait(false);
        await side.Client.Connection.SendVaultMoveMoneyRequestAsync(VaultMoveMoneyRequest.VaultMoneyMoveDirection.InventoryToVault, Savings).ConfigureAwait(false);
        await WaitUntilAsync(side.Client, () => side.Player.Account.Vault.Money == saved + Savings, "The money isn't in the vault.").ConfigureAwait(false);
        Assert.That((side.Player.Money, side.Player.Inventory.GetItem(VaultJewelSlot)), Is.EqualTo((money - Savings, (HNMO.DataModel.Entities.Item?)null)));
        await CloseVaultAsync(side).ConfigureAwait(false);
        return place;
    }

    private static async Task TakeFromVaultAsync(Side side, byte place)
    {
        await OpenVaultAsync(side).ConfigureAwait(false);
        var money = side.Player.Money;
        await MoveItemAsync(side.Client, ItemStorageKind.Vault, place, ItemStorageKind.Inventory, VaultJewelSlot).ConfigureAwait(false);
        await WaitUntilAsync(side.Client, () => side.Player.Inventory!.GetItem(VaultJewelSlot) is not null, "The jewel isn't back.").ConfigureAwait(false);
        await side.Client.Connection.SendVaultMoveMoneyRequestAsync(VaultMoveMoneyRequest.VaultMoneyMoveDirection.VaultToInventory, Savings).ConfigureAwait(false);
        await WaitUntilAsync(side.Client, () => side.Player.Money == money + Savings, "The money isn't back.").ConfigureAwait(false);
        Assert.That(side.Player.Vault!.GetItem(place), Is.Null);
        await CloseVaultAsync(side).ConfigureAwait(false);
    }

    /// <summary>Goes to a strong monster and does nothing. A death costs 3 percent of the experience of the level, but never the level, and 1 percent of the money.</summary>
    private static async Task DieAsync(Side side)
    {
        var player = side.Player;
        var end = DateTime.UtcNow + TimeSpan.FromMinutes(5);
        Assert.That(player.Attributes![Stats.Level], Is.EqualTo(WizardLevel));
        var (experience, money) = (player.SelectedCharacter!.Experience, player.Money);
        Monster? monster = null;
        while (player.IsAlive)
        {
            await side.Client.PingAsync().ConfigureAwait(false);
            Assert.That(DateTime.UtcNow, Is.LessThan(end), $"Nothing killed the character at {player.Position}. Health: {player.Attributes[Stats.CurrentHealth]}");
            monster = monster is { IsAlive: true } ? monster : FindMonster(player, x => x >= DeadlyLevel);
            if (monster is not null && GetDistance(monster.Position, player.Position) > 1)
            {
                await WalkAsync(side.Client, player, monster.Position).ConfigureAwait(false);
            }

            await Task.Delay(200).ConfigureAwait(false);
        }

        await ReviveAsync(side).ConfigureAwait(false);
        await WaitUntilAsync(side.Client, () => player.CurrentMap?.Terrain.IsSafe(player.Position) is true, "The character isn't at a safe place.").ConfigureAwait(false);
        var loss = (GetExperienceOf(WizardLevel + 1) - GetExperienceOf(WizardLevel)) * 3 / 100;
        Assert.Multiple(() =>
        {
            Assert.That(player.SelectedCharacter.Experience, Is.EqualTo(Math.Max(GetExperienceOf(WizardLevel), experience - loss)), "The experience");
            Assert.That(player.Money, Is.EqualTo(money - (money / 100)), "The money");
            Assert.That(player.Attributes[Stats.CurrentHealth], Is.EqualTo(player.Attributes[Stats.MaximumHealth]), "The health");
        });
    }

    private static long GetExperienceOf(int level) => 10L * (level + 8) * (level - 1) * (level - 1);

    private sealed record Side(TestClient Client, Player Player);
}
