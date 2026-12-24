// <copyright file="CastleSiegeAttackerChoice.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CastleSiege;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.Interfaces;
using HNMO.Persistence;
using Guild = HNMO.DataModel.Entities.Guild;

/// <summary>Chooses the guilds which take part in the castle siege.</summary>
/// <param name="gameContext">The running game.</param>
internal sealed class CastleSiegeAttackerChoice(IGameContext gameContext)
{
    /// <summary>Forgets the guilds which took part.</summary>
    /// <param name="storage">The context of the data.</param>
    /// <param name="data">The data.</param>
    /// <returns>The task.</returns>
    public static async ValueTask ClearAsync(IContext storage, CastleSiegeData data)
    {
        foreach (var guild in data.Guilds.ToList())
        {
            data.Guilds.Remove(guild);
            await storage.DeleteAsync(guild).ConfigureAwait(false);
        }
    }

    /// <summary>Chooses the defenders and the attackers with the highest scores, and writes them into the data of the castle.</summary>
    /// <param name="registrations">The registered guilds.</param>
    /// <param name="maximumAttackers">The highest number of attacking alliances.</param>
    /// <param name="storage">The context of the data.</param>
    /// <param name="data">The data.</param>
    /// <returns>The task.</returns>
    public async ValueTask SelectAsync(IReadOnlyList<CastleSiegeGuildRegistration> registrations, int maximumAttackers, IContext storage, CastleSiegeData data)
    {
        await ClearAsync(storage, data).ConfigureAwait(false);
        using var guilds = gameContext.PersistenceContextProvider.CreateNewGuildContext();
        if (data is { IsOccupied: true, OwnerGuildId: { } ownerId } && await guilds.GetByIdAsync<Guild>(ownerId).ConfigureAwait(false) is { } owner)
        {
            await AddAsync(guilds, owner, CastleSiegeJoinSide.Defense, 0, storage, data).ConfigureAwait(false);
        }

        var candidates = new List<(Guild Guild, int Score)>();
        foreach (var registration in registrations.Where(x => x.Marks > 0))
        {
            if (await guilds.GetByIdAsync<Guild>(registration.GuildId).ConfigureAwait(false) is { } guild)
            {
                candidates.Add((guild, CastleSiegeRules.GetScore(registration.Marks, guild.Members.Count, await this.GetMasterLevelAsync(guild).ConfigureAwait(false))));
            }
        }

        // The registrations come in their order, and those with the same score keep it.
        var side = CastleSiegeJoinSide.Attack1;
        foreach (var (guild, score) in candidates.OrderByDescending(x => x.Score))
        {
            if (side - CastleSiegeJoinSide.Attack1 >= Math.Min(maximumAttackers, CastleSiegeRules.MaximumAttackers))
            {
                break;
            }

            var masterId = guild.AllianceGuild?.GetId() ?? guild.Id;
            if (data.Guilds.All(x => x.GuildId != guild.Id && x.GuildId != masterId)
                && await guilds.GetByIdAsync<Guild>(masterId).ConfigureAwait(false) is { } master)
            {
                await AddAsync(guilds, master, side++, score, storage, data).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Gives the defence to a new owner with its alliance. The former defenders don't take part anymore.</summary>
    /// <param name="ownerId">The new owner.</param>
    /// <param name="storage">The context of the data.</param>
    /// <param name="data">The data.</param>
    /// <returns>The task.</returns>
    public async ValueTask ReplaceDefenderAsync(Guid ownerId, IContext storage, CastleSiegeData data)
    {
        using var guilds = gameContext.PersistenceContextProvider.CreateNewGuildContext();
        var owner = await guilds.GetByIdAsync<Guild>(ownerId).ConfigureAwait(false);
        var alliance = owner is null ? [] : (await guilds.GetAlliancesAsync(ownerId).ConfigureAwait(false)).Select(x => x.Id).Append(ownerId).ToHashSet();
        foreach (var guild in data.Guilds.Where(x => x.Side == CastleSiegeJoinSide.Defense || alliance.Contains(x.GuildId)).ToList())
        {
            data.Guilds.Remove(guild);
            await storage.DeleteAsync(guild).ConfigureAwait(false);
        }

        if (owner is not null)
        {
            await AddAsync(guilds, owner, CastleSiegeJoinSide.Defense, 0, storage, data).ConfigureAwait(false);
        }
    }

    private static async ValueTask AddAsync(IGuildServerContext guilds, Guild master, CastleSiegeJoinSide side, int score, IContext storage, CastleSiegeData data)
    {
        var others = (await guilds.GetAlliancesAsync(master.Id).ConfigureAwait(false)).Where(x => x.Id != master.Id);
        foreach (var guild in others.Prepend(master).ToList())
        {
            var participant = storage.CreateNew<CastleSiegeGuild>();
            (participant.GuildId, participant.GuildName, participant.Side, participant.Score, participant.IsAllianceMaster)
                = (guild.Id, guild.Name ?? string.Empty, side, score, guild == master);
            data.Guilds.Add(participant);
        }
    }

    private async ValueTask<int> GetMasterLevelAsync(Guild guild)
    {
        if (guild.Members.FirstOrDefault(x => x.Status == GuildPosition.GuildMaster) is not { } member)
        {
            return 0;
        }

        // As long as the master plays, the stored level is an old one.
        foreach (var player in await gameContext.GetPlayersAsync().ConfigureAwait(false))
        {
            if (player.SelectedCharacter?.Id == member.Id && player.Attributes is { } attributes)
            {
                return (int)(attributes[Stats.Level] + attributes[Stats.MasterLevel]);
            }
        }

        using var characters = gameContext.PersistenceContextProvider.CreateNewTypedContext(typeof(Character), false, gameContext.Configuration);
        var master = await characters.GetByIdAsync<Character>(member.Id).ConfigureAwait(false);
        return (int)(master?.Attributes.Where(x => x.Definition == Stats.Level || x.Definition == Stats.MasterLevel).Sum(x => x.Value) ?? 0);
    }
}
