// <copyright file="GuildReadOperationsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Operations;

using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.Web.AdminPanel.Operations;
using EntityGuild = HNMO.DataModel.Entities.Guild;

/// <summary>Tests for <see cref="GuildReadOperations"/>.</summary>
[TestFixture]
public sealed class GuildReadOperationsTests
{
    /// <summary>
    /// <see cref="GuildReadOperations.GetAsync"/> orders members by rank (master, assistant, battle master,
    /// normal member), then by character name, before applying the row cap.
    /// </summary>
    [Test]
    public async Task GetAsync_OrdersMembersByRankThenNameBeforeCappingAsync()
    {
        var persistence = new InMemoryPersistenceContextProvider();
        var config = new GameConfiguration();
        var guildId = await CreateGuildAsync(persistence, "Knights").ConfigureAwait(false);

        // Give normal members the lowest GUIDs and ranked members / alphabetically earlier names the highest GUIDs,
        // so ordering by Member.Id would drop the guild master and ranked officers past the 100-row cap.
        await AddMemberAsync(persistence, config, guildId, IdWithTail(1), "ZackNormal", GuildPosition.NormalMember).ConfigureAwait(false);
        await AddMemberAsync(persistence, config, guildId, IdWithTail(2), "aliceNormal", GuildPosition.NormalMember).ConfigureAwait(false);
        for (var i = 3; i <= 101; i++)
        {
            await AddMemberAsync(persistence, config, guildId, IdWithTail(i), $"Member_{i:D3}", GuildPosition.NormalMember).ConfigureAwait(false);
        }

        await AddMemberAsync(persistence, config, guildId, MaxTail(1), "AardvarkNormal", GuildPosition.NormalMember).ConfigureAwait(false);
        await AddMemberAsync(persistence, config, guildId, MaxTail(2), "BobBattle", GuildPosition.BattleMaster).ConfigureAwait(false);
        await AddMemberAsync(persistence, config, guildId, MaxTail(3), "CharlieAssistant", GuildPosition.AssistantMaster).ConfigureAwait(false);
        await AddMemberAsync(persistence, config, guildId, MaxTail(4), "DaveMaster", GuildPosition.GuildMaster).ConfigureAwait(false);

        var operations = new GuildReadOperations(persistence);
        var result = await operations.GetAsync("Knights", CancellationToken.None).ConfigureAwait(false);

        Assert.That(result["memberCount"]!.GetValue<int>(), Is.EqualTo(105));
        var members = result["members"]!.AsArray();
        Assert.That(members, Has.Count.EqualTo(100));

        var firstFive = members.Take(5)
            .Select(m => (Name: m!["name"]!.GetValue<string>(), Status: m["status"]!.GetValue<string>()))
            .ToArray();
        Assert.That(
            firstFive,
            Is.EqualTo(new[]
            {
                ("DaveMaster", nameof(GuildPosition.GuildMaster)),
                ("CharlieAssistant", nameof(GuildPosition.AssistantMaster)),
                ("BobBattle", nameof(GuildPosition.BattleMaster)),
                ("AardvarkNormal", nameof(GuildPosition.NormalMember)),
                ("aliceNormal", nameof(GuildPosition.NormalMember)),
            }));
        Assert.That(members.Select(m => m!["name"]?.GetValue<string>()), Does.Not.Contain("ZackNormal"));
    }

    private static Guid IdWithTail(int value)
        => Guid.ParseExact($"00000000000000000000{value:x12}", "N");

    private static Guid MaxTail(int value)
        => Guid.ParseExact($"ffffffffffffffffffff{value:x12}", "N");

    private static async Task<Guid> CreateGuildAsync(InMemoryPersistenceContextProvider persistence, string name)
    {
        using var context = persistence.CreateNewGuildContext();
        var guild = context.CreateNew<EntityGuild>();
        guild.Name = name;
        await context.SaveChangesAsync().ConfigureAwait(false);
        return guild.GetId();
    }

    private static async Task AddMemberAsync(
        InMemoryPersistenceContextProvider persistence,
        GameConfiguration config,
        Guid guildId,
        Guid characterId,
        string characterName,
        GuildPosition position)
    {
        using (var playerContext = persistence.CreateNewPlayerContext(config))
        {
            var character = (Character)playerContext.CreateNewWithId(typeof(Character), characterId);
            character.Name = characterName;
            await playerContext.SaveChangesAsync().ConfigureAwait(false);
        }

        using var guildContext = persistence.CreateNewGuildContext();
        var member = guildContext.CreateNew<GuildMember>(characterId);
        member.GuildId = guildId;
        member.Status = position;
        var guild = await guildContext.GetByIdAsync<EntityGuild>(guildId).ConfigureAwait(false);
        guild!.Members.Add(member);
        await guildContext.SaveChangesAsync().ConfigureAwait(false);
    }
}
