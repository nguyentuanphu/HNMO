// <copyright file="PlayerViews.Guild.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Players;

using HNMO.GameLogic.GuildWar;
using HNMO.GameLogic.Views.Guild;
using HNMO.Interfaces;

/// <content>What the client is told about guilds.</content>
internal sealed partial class PlayerViews : IShowGuildCreateResultPlugIn, IShowGuildCreationDialogPlugIn, IShowGuildInfoPlugIn, IShowGuildListPlugIn,
    IGuildKickResultPlugIn, IGuildJoinResponsePlugIn, IShowGuildJoinRequestPlugIn, IShowGuildWarRequestPlugIn, IShowShowGuildWarRequestResultPlugIn,
    IShowGuildWarDeclaredPlugIn, IGuildWarScoreUpdatePlugIn, IShowGuildWarResultPlugIn, IGuildRelationshipChangeResultPlugIn, IShowGuildRelationshipRequestPlugIn,
    IPlayerLeftGuildPlugIn
{
    /// <summary>Gets or sets what happens when a player leaves a guild.</summary>
    public Func<Player, ValueTask>? OnLeftGuild { get; set; }

    /// <inheritdoc />
    public async ValueTask PlayerLeftGuildAsync(Player player)
    {
        await this.Write($"left guild {player.Name}").ConfigureAwait(false);
        if (this.OnLeftGuild is { } onLeft)
        {
            await onLeft(player).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public ValueTask ShowGuildCreateResultAsync(GuildCreateErrorDetail errorDetail) => this.Write($"guild {errorDetail}");

    /// <inheritdoc />
    public ValueTask ShowGuildCreationDialogAsync() => this.Write("guild creation");

    /// <inheritdoc />
    public ValueTask ShowGuildInfoAsync(uint guildId) => this.Write($"guild info {guildId}");

    /// <inheritdoc />
    public ValueTask ShowGuildListAsync(IReadOnlyCollection<GuildListEntry> players, Guild guild)
        => this.Write($"guild {guild.Name}: {string.Join(' ', players.Select(x => x.PlayerName))}");

    /// <inheritdoc />
    public ValueTask GuildKickResultAsync(GuildKickSuccess successCode) => this.Write($"kick {successCode}");

    /// <inheritdoc />
    public ValueTask ShowGuildJoinResponseAsync(GuildRequestAnswerResult response) => this.Write($"join {response}");

    /// <inheritdoc />
    public ValueTask ShowGuildJoinRequestAsync(Player requester) => this.Write($"may {requester.Name} join?");

    /// <inheritdoc />
    public ValueTask ShowRequestAsync(string requestingGuildName, GuildWarType warType) => this.Write($"{warType} war with {requestingGuildName}?");

    /// <inheritdoc />
    public ValueTask ShowResultAsync(GuildWarRequestResult result) => this.Write($"war {result}");

    /// <inheritdoc />
    public ValueTask ShowDeclaredAsync() => this.Write($"war with {this.Player.GuildWarContext!.EnemyGuildName}");

    /// <inheritdoc />
    public ValueTask UpdateScoreAsync()
    {
        var score = this.Player.GuildWarContext!.Score;
        return this.Write($"war {score.FirstGuildScore}:{score.SecondGuildScore}");
    }

    /// <inheritdoc />
    public ValueTask ShowResultAsync(string hostileGuildName, GuildWarResult result) => this.Write($"{result} against {hostileGuildName}");

    /// <inheritdoc />
    public ValueTask ShowResultAsync(GuildRelationshipType relationshipType, GuildRelationshipRequestType requestType, GuildRelationshipChangeResultType resultType, ushort? guildMasterId)
        => this.Write($"{requestType} {relationshipType} {resultType} {guildMasterId}".TrimEnd());

    /// <inheritdoc />
    public ValueTask ShowRemoveResultAsync(bool result, GuildRelationshipType relationshipType = GuildRelationshipType.Alliance, GuildRelationshipRequestType requestType = GuildRelationshipRequestType.Leave)
        => this.Write($"{requestType} {relationshipType} {result}");

    /// <inheritdoc />
    public ValueTask ShowRequestAsync(Player requestingGuildMaster, GuildRelationshipType relationshipType, GuildRelationshipRequestType requestType)
        => this.Write($"{requestType} {relationshipType} with {requestingGuildMaster.Name}?");
}
