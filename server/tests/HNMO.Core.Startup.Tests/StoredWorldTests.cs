// <copyright file="StoredWorldTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.AccountLinking;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.CastleSiege;
using HNMO.GameLogic.Gens;
using HNMO.GameLogic.PlugIns;
using HNMO.GameServer;
using HNMO.Interfaces;
using HNMO.Persistence;
using Microsoft.Extensions.DependencyInjection;
using static HNMO.Startup.Tests.JourneySteps;

/// <summary>What the game stores besides its players: the castle, Crywolf, the gens, the linked accounts and the bots. It's stored in the real database by the running realm.</summary>
[TestFixture]
[NonParallelizable]
internal sealed class StoredWorldTests
{
    private const string Master = "test9Dk";
    private const string Other = "test4Dk";
    private const string GuildName = "Attack";
    private const string OwnerName = "Defend";

    /// <summary>Everything is found again by another context, and the castle also after a restart.</summary>
    /// <param name="season">The key of the realm.</param>
    /// <param name="port">The port of the game server at the first realm.</param>
    /// <param name="version">The version of the client.</param>
    /// <returns>The task.</returns>
    [TestCase("s6", 45901, "10404")]
    [TestCase("s9", 45902, "20404")]
    public async Task WorldIsStoredAsync(string season, int port, string version)
    {
        var offset = RunningRealm.FindPortOffset();
        var extensions = GetRealContent(offset);
        await using var database = await TestRealmDatabase.CreateAsync(season).ConfigureAwait(false);
        string castle;
        await using (var realm = await RunningRealm.StartAsync(season, extensions, offset, database.ConnectionSettings, args: "-autostart").ConfigureAwait(false))
        {
            await using var client = await ConnectAsync(realm, port, version).ConfigureAwait(false);
            await using var otherClient = await ConnectAsync(realm, port, version).ConfigureAwait(false);
            var master = await EnterAsync(realm, client, "test9", Master).ConfigureAwait(false);
            var other = await EnterAsync(realm, otherClient, "test4", Other).ConfigureAwait(false);
            await CheckLinksAsync(master).ConfigureAwait(false);
            await CheckBotsAsync(master.GameContext).ConfigureAwait(false);
            await CheckGensAsync(master, other).ConfigureAwait(false);
            await CheckCrywolfAsync(GetFirstServer(realm)).ConfigureAwait(false);
            castle = await CheckCastleAsync(GetFirstServer(realm), master, other).ConfigureAwait(false);
            CheckProblems(extensions);
            Assert.That(await realm.EndAsync().ConfigureAwait(false), Is.Zero);
        }

        await using (var realm = await RunningRealm.StartAsync(season, extensions, offset, database.ConnectionSettings, args: "-autostart").ConfigureAwait(false))
        {
            var game = GetFirstServer(realm);
            await WaitUntilAsync(() => Task.FromResult(CastleSiegePlugIn.GetContext(game) is not null), "The castle isn't loaded.").ConfigureAwait(false);
            Assert.That(await DescribeCastleAsync(game).ConfigureAwait(false), Is.EqualTo(castle));
            await WaitUntilAsync(async () => (await ReadAsync<CrywolfData>(game).ConfigureAwait(false)).Single() is { IsWarRunning: false }, "The war goes on after the restart.").ConfigureAwait(false);
            Assert.That(await realm.EndAsync().ConfigureAwait(false), Is.Zero);
        }

        CheckProblems(extensions);
    }

    private static IGameServerContext GetFirstServer(RunningRealm realm)
        => realm.Services.GetRequiredService<IServerProvider>().Servers.OfType<GameServer>().Select(x => x.Context).Single(x => x.Id == 0);

    private static async Task<IReadOnlyList<T>> ReadAsync<T>(IGameContext game)
        where T : class
    {
        using var context = game.PersistenceContextProvider.CreateNewTypedContext(typeof(T), false, game.Configuration);
        return [.. await context.GetAsync<T>().ConfigureAwait(false)];
    }

    private static async Task CheckLinksAsync(Player player)
    {
        const string Service = "Discord";
        var service = new AccountLinkService(player.GameContext);
        var account = player.Account!.GetId();
        var code = await service.CreateCodeAsync(Service, account, player.Name).ConfigureAwait(false);
        Assert.That(await service.FindAsync(Service, account).ConfigureAwait(false), Is.Null, "Without the code from the other side it isn't linked.");
        Assert.That((await service.CompleteLinkAsync(Service, code, "1234", "Somebody").ConfigureAwait(false))?.AccountId, Is.EqualTo(account));
        var link = await service.FindAsync(Service, account).ConfigureAwait(false);
        Assert.That((link?.ExternalUserId, link?.ExternalUserName, link?.CharacterName, link?.CodeHash), Is.EqualTo(("1234", "Somebody", player.Name, (string?)null)));
        var before = link!.Notifications;
        var kind = Enum.GetValues<AccountNotificationTypes>().First(x => x != default);
        Assert.That(await service.ToggleNotificationAsync(Service, account, kind).ConfigureAwait(false), Is.EqualTo(before ^ kind));
        Assert.That((await service.FindAsync(Service, account).ConfigureAwait(false))!.Notifications, Is.EqualTo(before ^ kind));
        Assert.That(await service.UnlinkAsync(Service, account).ConfigureAwait(false), Is.True);
        Assert.That(await ReadAsync<AccountExternalLink>(player.GameContext).ConfigureAwait(false), Is.Empty);
    }

    private static async Task CheckBotsAsync(IGameContext game)
    {
        var generator = new BotGenerator(game);

        // A wizard of a low level may not have the points for any item.
        var profile = new BotStartupProfile(100, 100, 0, 6, true);
        Assert.That(await generator.EnsureBotsAsync(2, 2, profile).ConfigureAwait(false), Is.EqualTo(4));
        Assert.That(await generator.EnsureBotsAsync(2, 3, profile).ConfigureAwait(false), Is.EqualTo(2), "Only the missing ones");
        using (var context = game.PersistenceContextProvider.CreateNewPlayerContext(game.Configuration))
        {
            var account = await context.GetAccountByLoginNameAsync(BotGenerator.GetLoginName(1)).ConfigureAwait(false);
            Assert.That((account?.IsBot, account?.Characters.Count), Is.EqualTo((true, 3)));
            foreach (var character in account!.Characters)
            {
                Assert.That((character.CharacterClass is null, character.CurrentMap is null, character.Inventory?.Items.Count > 0, character.Attributes.Count > 0), Is.EqualTo((false, false, true, true)), $"{character.Name}, {character.CharacterClass?.Number}");
            }
        }

        Assert.That(await generator.DeleteAllBotsAsync().ConfigureAwait(false), Is.EqualTo(2));
        Assert.That(await generator.DeleteAllBotsAsync().ConfigureAwait(false), Is.Zero);
    }

    private static async Task CheckGensAsync(Player first, Player second)
    {
        var game = first.GameContext;
        var (firstId, secondId) = (first.SelectedCharacter!.Id, second.SelectedCharacter!.Id);
        foreach (var (player, points, victim) in new[] { (first, 10, secondId), (second, 20, firstId) })
        {
            var member = player.PersistenceContext.CreateNew<GensMember>();
            (member.CharacterId, member.Gens, member.Contribution, member.JoinedAt) = (player.SelectedCharacter!.Id, GensType.Duprian, points, new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc));
            var kill = player.PersistenceContext.CreateNew<GensAbuse>();
            (kill.KillerId, kill.VictimId, kill.KillCount, kill.LastKillAt) = (member.CharacterId, victim, 1, player == first ? DateTime.UtcNow : DateTime.UtcNow.AddYears(-1));
            Assert.That(await player.SaveProgressAsync().ConfigureAwait(false), Is.True);
        }

        GensRanking.Get(game).MakeDue();
        await WaitUntilAsync(async () => (await ReadAsync<GensMember>(game).ConfigureAwait(false)).All(x => x.RankingPosition > 0), "There is no ranking of the gens.").ConfigureAwait(false);
        Assert.That((await ReadAsync<GensMember>(game).ConfigureAwait(false)).OrderBy(x => x.RankingPosition).Select(x => x.CharacterId), Is.EqualTo(new[] { secondId, firstId }));
        await WaitUntilAsync(async () => (await ReadAsync<GensAbuse>(game).ConfigureAwait(false)).Count == 1, "The old kill isn't forgotten.").ConfigureAwait(false);
        Assert.That((await ReadAsync<GensAbuse>(game).ConfigureAwait(false)).Single().KillerId, Is.EqualTo(firstId));
    }

    private static async Task CheckCrywolfAsync(IGameServerContext game)
    {
        await WaitUntilAsync(() => Task.FromResult(CrywolfPlugIn.GetContext(game) is not null), "Crywolf isn't loaded.").ConfigureAwait(false);
        var crywolf = CrywolfPlugIn.GetContext(game)!;
        await crywolf.UpdateAsync(true).ConfigureAwait(false);
        Assert.That((await ReadAsync<CrywolfData>(game).ConfigureAwait(false)).Single().IsWarRunning, Is.False);
        await crywolf.UpdateAsync(true).ConfigureAwait(false);
        var stored = (await ReadAsync<CrywolfData>(game).ConfigureAwait(false)).Single();
        Assert.That((stored.IsWarRunning, stored.WarStart is not null), Is.EqualTo((true, true)));
    }

    private static async Task<string> CheckCastleAsync(IGameServerContext game, Player master, Player other)
    {
        await WaitUntilAsync(() => Task.FromResult(CastleSiegePlugIn.GetContext(game) is not null), "The castle isn't loaded.").ConfigureAwait(false);
        var siege = CastleSiegePlugIn.GetContext(game)!;
        var administration = new CastleSiegeAdministration();
        var settings = game.Configuration.CastleSiegeConfiguration!;
        (settings.RegisterMinLevel, settings.RegisterMinMembers) = (1, 1);
        foreach (var (player, name) in new[] { (master, GuildName), (other, OwnerName) })
        {
            var server = ((IGameServerContext)player.GameContext).Id;
            Assert.That(await game.GuildServer.CreateGuildAsync(name, player.Name, player.SelectedCharacter!.Id, new byte[32], server).ConfigureAwait(false), Is.True);
            await WaitUntilAsync(() => Task.FromResult(player.GuildStatus is not null), "The player has no guild.").ConfigureAwait(false);
        }

        Assert.That((await administration.SetOwnerAsync(game, OwnerName).ConfigureAwait(false)).Error, Is.EqualTo(CastleSiegeAdministrationError.None));
        Assert.That((await administration.SetTaxesAsync(game, 2, 3, 4000).ConfigureAwait(false)).Error, Is.EqualTo(CastleSiegeAdministrationError.None));

        var guardsman = new HNMO.GameLogic.NPC.NonPlayerCharacter(
            new HNMO.Persistence.BasicModel.MonsterSpawnArea(),
            new HNMO.Persistence.BasicModel.MonsterDefinition { Id = Guid.NewGuid(), NpcWindow = NpcWindow.CastleSiegeGuardsman, Number = 224, Designation = "Guard" },
            master.CurrentMap!)
        {
            Position = master.Position,
        };
        await new HNMO.GameLogic.PlayerActions.TalkNpcAction().TalkToNpcAsync(master, guardsman).ConfigureAwait(false);
        await ForceAsync(CastleSiegeState.RegisterGuild).ConfigureAwait(false);
        await siege.RegisterAsync(master).ConfigureAwait(false);
        var attacker = await game.GuildServer.GetPersistentGuildIdByNameAsync(GuildName).ConfigureAwait(false);
        Assert.That((await siege.GetRegistrationsAsync().ConfigureAwait(false)).Select(x => (x.GuildId, x.GuildName, x.Marks, x.RegistrationOrder)), Is.EqualTo(new[] { (attacker!.Value, GuildName, 0, 1) }));

        await ForceAsync(CastleSiegeState.RegisterMark).ConfigureAwait(false);
        var sign = master.PersistenceContext.CreateNew<Item>();
        (sign.Definition, sign.Level, sign.Durability) = (settings.SignOfLordItemDefinition, settings.SignOfLordItemLevel, 1);
        Assert.That(await master.Inventory!.AddItemAsync(sign).ConfigureAwait(false), Is.True);
        await siege.RegisterMarkAsync(master, sign.ItemSlot).ConfigureAwait(false);
        Assert.That((await siege.GetRegistrationsAsync().ConfigureAwait(false)).Single().Marks, Is.EqualTo(1));

        // The guilds are chosen shortly after the state has begun.
        await ForceAsync(CastleSiegeState.Notify).ConfigureAwait(false);
        await WaitUntilAsync(() => Task.FromResult(siege.Guilds.Any(x => x.Side == CastleSiegeJoinSide.Attack1)), "No attacker is chosen.").ConfigureAwait(false);
        var guilds = (await ReadAsync<CastleSiegeData>(game).ConfigureAwait(false)).Single().Guilds;
        Assert.That(guilds.Select(x => (x.GuildName, x.Side, x.IsAllianceMaster)), Is.EquivalentTo(new[] { (OwnerName, CastleSiegeJoinSide.Defense, true), (GuildName, CastleSiegeJoinSide.Attack1, true) }));
        Assert.That((await administration.ResetCycleAsync(game).ConfigureAwait(false)).Error, Is.EqualTo(CastleSiegeAdministrationError.None));
        Assert.That(await siege.GetRegistrationsAsync().ConfigureAwait(false), Is.Empty);
        return await DescribeCastleAsync(game).ConfigureAwait(false);

        async Task ForceAsync(CastleSiegeState state)
        {
            Assert.That(administration.ForceState(game, state).Error, Is.EqualTo(CastleSiegeAdministrationError.None));
            await WaitUntilAsync(() => Task.FromResult(siege.State == state), $"The siege isn't in the state {state}.").ConfigureAwait(false);
        }
    }

    private static async Task<string> DescribeCastleAsync(IGameServerContext game)
    {
        var data = (await ReadAsync<CastleSiegeData>(game).ConfigureAwait(false)).Single();
        var owner = await game.GuildServer.GetPersistentGuildNameAsync(data.OwnerGuildId!.Value).ConfigureAwait(false);
        var structures = data.NpcStates.OrderBy(x => x.MonsterNumber).ThenBy(x => x.InstanceId).Select(x => $"{x.MonsterNumber}/{x.InstanceId}:{x.CurrentHp}");
        Assert.That(data.NpcStates, Is.Not.Empty);

        // The guilds aren't compared: after a restart, the timetable of the day decides whether they are chosen again.
        return $"{owner} {data.IsOccupied} {data.TaxChaos} {data.TaxStore} {data.TaxHunt} {string.Join(' ', structures)}";
    }
}
