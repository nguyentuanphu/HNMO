// <copyright file="BotGuildHandler.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots;

using HNMO.GameLogic.PlayerActions.Guild;
using HNMO.Interfaces;

/// <summary>
/// Lets the server-side bots found small guilds of their own and join them, one bot after the other.
/// </summary>
/// <remarks>
/// These guilds have members and an emblem, and nothing else: bots start no guild war, no alliance and no castle siege and
/// answer no such request, and the guild levels with their rewards don't count bots. Players can't join, see
/// <see cref="GuildRequestAction"/>.
/// </remarks>
internal static class BotGuildHandler
{
    /// <summary>The most members of a guild of bots.</summary>
    internal const int MaximumMembers = 10;

    /// <summary>For each of so many bots of the population, online or not, there is at most one guild.</summary>
    internal const int BotsPerGuild = 15;

    /// <summary>The level at which a bot joins a guild at the earliest.</summary>
    private const int MinimumJoinLevel = 6;

    /// <summary>The longest name which the client shows.</summary>
    private const int MaximumNameLength = 8;

    private const int EmblemSize = 8;

    private static readonly TimeSpan MinimumPause = TimeSpan.FromMinutes(5);

    private static readonly TimeSpan MaximumPause = TimeSpan.FromMinutes(15);

    private static readonly GuildCreateAction CreateAction = new();

    private static readonly string[] Names =
    [
        "Legends", "Phoenix", "Nomads", "Vikings", "Titans", "Eclipse", "Avalon", "Outlaws", "Spartans", "Hunters",
        "Ravens", "Wolves", "Dragons", "Immortal", "Rebels", "Knights", "Fury", "Storm", "Genesis", "Nemesis",
        "HacLong", "BachHo", "AnhEm", "ThanhGio", "SaoBang", "LacViet", "DaiViet", "HoaSen", "TuDo", "BinhMinh",
        "HoGam", "SongLong", "BatTu", "ThienHa", "VoDich", "HuyenVu", "MienTay", "SaiGon", "HaNoi", "ThangLoi",
    ];

    /// <summary>Gets the pause until the next bot founds or joins a guild.</summary>
    internal static TimeSpan NextPause => MinimumPause + ((MaximumPause - MinimumPause) * Rand.NextDouble());

    /// <summary>
    /// Lets one bot without a guild join a guild of bots with a free place, or found a new one.
    /// </summary>
    /// <param name="context">The context of the game server.</param>
    /// <param name="bots">The bots which are online on this server.</param>
    /// <param name="population">The number of all bots of all servers, online or not.</param>
    /// <param name="countGuildsAsync">Overrides <see cref="CountGuildsAsync"/> (used by tests).</param>
    /// <returns>The bot which got a guild; <c>null</c>, if none did.</returns>
    internal static async ValueTask<Player?> LetOneBotAsync(IGameServerContext context, IReadOnlyCollection<Player> bots, int population, Func<ValueTask<int>>? countGuildsAsync = null)
    {
        var candidates = bots.Where(bot => bot.GuildStatus is null && bot.PlayerState.CurrentState == PlayerState.EnteredWorld && bot.Level >= MinimumJoinLevel).ToList();
        if (candidates.Count == 0)
        {
            return null;
        }

        var masters = bots.Where(bot => bot.GuildStatus?.Position == GuildPosition.GuildMaster).ToList();
        var candidate = candidates[Rand.NextInt(0, candidates.Count)];
        foreach (var master in masters.OrderBy(_ => Rand.NextInt(0, int.MaxValue)))
        {
            if (await TryJoinAsync(context, candidate, master).ConfigureAwait(false))
            {
                return candidate;
            }
        }

        var minimumLevel = PlugIns.GameplayRules.GuildLimitsPlugIn.GetMinimumCreateLevel(context);
        var founders = candidates.Where(bot => bot.Level >= minimumLevel).ToList();
        if (founders.Count == 0)
        {
            return null;
        }

        // Guilds whose members are all away count as well, else more and more would come over the weeks.
        var guilds = await (countGuildsAsync?.Invoke() ?? CountGuildsAsync(context)).ConfigureAwait(false);
        return guilds < population / BotsPerGuild && await TryFoundAsync(context, founders[Rand.NextInt(0, founders.Count)]).ConfigureAwait(false) is { } founder
            ? founder
            : null;
    }

    /// <summary>
    /// Counts the guilds whose master is a bot, online or not.
    /// </summary>
    /// <param name="context">The context of the game.</param>
    /// <returns>The number of guilds.</returns>
    internal static async ValueTask<int> CountGuildsAsync(IGameContext context)
    {
        using var guildContext = context.PersistenceContextProvider.CreateNewGuildContext();
        var masters = await guildContext.GetGuildMasterNamesAsync().ConfigureAwait(false);
        using var playerContext = context.PersistenceContextProvider.CreateNewPlayerContext(context.Configuration);
        var names = await playerContext.ReadBotAccountKeysAsync().ConfigureAwait(false);
        return masters.Values.Count(names.Contains);
    }

    /// <summary>
    /// Takes a bot out of its guild before its character is deleted.
    /// If the bot is the guild master and any real player (online or offline) is still a member,
    /// leadership is handed over to that real player first so the player's guild is never deleted.
    /// If the handover fails, returns without kicking the master.
    /// </summary>
    /// <param name="context">The context of the game.</param>
    /// <param name="characterName">The name of the character.</param>
    internal static async ValueTask LeaveAsync(IGameContext context, string characterName)
    {
        if (context is not IGameServerContext { GuildServer: { } guildServer })
        {
            return;
        }

        using var guildContext = context.PersistenceContextProvider.CreateNewGuildContext();
        var membership = await guildContext.GetGuildMembershipAsync(characterName).ConfigureAwait(false);
        if (membership is null)
        {
            return;
        }

        var guildId = await guildServer.GetGuildIdAsync(membership.GuildId).ConfigureAwait(false);
        if (guildId == 0)
        {
            return;
        }

        if (membership.Position == GuildPosition.GuildMaster)
        {
            var members = await guildServer.GetGuildListAsync(guildId).ConfigureAwait(false);
            using var playerContext = context.PersistenceContextProvider.CreateNewPlayerContext(context.Configuration);
            var botNames = await playerContext.ReadBotAccountKeysAsync().ConfigureAwait(false);
            var successor = members
                .Where(m => !string.IsNullOrWhiteSpace(m.PlayerName)
                            && !string.Equals(m.PlayerName, characterName, StringComparison.OrdinalIgnoreCase)
                            && !botNames.Contains(m.PlayerName))
                .OrderByDescending(m => m.PlayerPosition == GuildPosition.AssistantMaster)
                .ThenByDescending(m => m.PlayerPosition == GuildPosition.BattleMaster)
                .ThenBy(m => m.PlayerName, StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault();

            if (successor?.PlayerName is { } successorName)
            {
                if (!await guildServer.PassLeadershipAsync(guildId, characterName, successorName).ConfigureAwait(false))
                {
                    context.LoggerFactory.CreateLogger(nameof(BotGuildHandler))
                        .LogWarning(
                            "Skipped kicking bot guild master '{BotName}' from guild {GuildId} because leadership handover to '{Successor}' failed.",
                            characterName,
                            guildId,
                            successorName);
                    return;
                }
            }
        }

        await guildServer.KickMemberAsync(guildId, characterName).ConfigureAwait(false);
    }

    /// <summary>
    /// Creates an emblem: a pattern of two colours whose halves mirror each other, on an empty ground.
    /// </summary>
    /// <returns>The emblem of 8 x 8 cells with 4 bits for each.</returns>
    internal static byte[] CreateEmblem()
    {
        var first = Rand.NextInt(1, 16);
        var second = Rand.NextInt(1, 16);
        var emblem = new byte[EmblemSize * EmblemSize / 2];
        for (var y = 0; y < EmblemSize; y++)
        {
            for (var x = 0; x < EmblemSize / 2; x++)
            {
                var color = Rand.NextInt(0, 5) switch { < 2 => first, 2 => second, _ => 0 };
                Set(x, y, color);
                Set(EmblemSize - 1 - x, y, color);
            }
        }

        // Never empty.
        Set(3, 3, first);
        Set(4, 3, first);
        return emblem;

        void Set(int x, int y, int color)
        {
            var index = ((y * EmblemSize) + x) / 2;
            emblem[index] = x % 2 == 0
                ? (byte)((color << 4) | (emblem[index] & 0x0F))
                : (byte)((emblem[index] & 0xF0) | color);
        }
    }

    private static async ValueTask<bool> TryJoinAsync(IGameServerContext context, Player bot, Player master)
    {
        if (master.GuildStatus is not { } status || bot.SelectedCharacter is not { } character)
        {
            return false;
        }

        var members = await context.GuildServer.GetGuildListAsync(status.GuildId).ConfigureAwait(false);
        if (members.Count is 0 or >= MaximumMembers
            || await GuildRequestAction.IsGuildJoinDeniedAsync(bot, master).ConfigureAwait(false))
        {
            return false;
        }

        await context.GuildServer.CreateGuildMemberAsync(status.GuildId, character.Id, character.Name, GuildPosition.NormalMember, context.Id).ConfigureAwait(false);
        return true;
    }

    private static async ValueTask<Player?> TryFoundAsync(IGameServerContext context, Player bot)
    {
        var name = Names[Rand.NextInt(0, Names.Length)];
        if (await context.GuildServer.GuildExistsAsync(name).ConfigureAwait(false))
        {
            var number = Rand.NextInt(2, 100).ToString(System.Globalization.CultureInfo.InvariantCulture);
            name = name[..Math.Min(name.Length, MaximumNameLength - number.Length)] + number;
        }

        await CreateAction.CreateGuildAsync(bot, name, CreateEmblem()).ConfigureAwait(false);
        return bot.GuildStatus is null ? null : bot;
    }
}
