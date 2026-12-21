// <copyright file="DiscordGameMasterCommands.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.Discord;

using System.Globalization;
using System.Threading;
using HNMO.DataModel.Entities;
using HNMO.Interfaces;
using HNMO.Persistence;
using Microsoft.Extensions.Logging;

/// <summary>
/// Executes dual-gated GM moderation slash commands (<c>/announce</c>, <c>/kick</c>, <c>/ban</c>) with audit alerts.
/// </summary>
public sealed class DiscordGameMasterCommands
{
    /// <summary>Maximum permitted character length for <c>/announce</c> text.</summary>
    public const int MaxAnnouncementLength = 200;

    private readonly Func<IPlayerContext> _createContext;
    private readonly Func<IReadOnlyList<IGameServer>> _getGameServers;
    private readonly CultureInfo _culture;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger? _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordGameMasterCommands"/> class.
    /// </summary>
    /// <param name="createContext">Persistence context factory.</param>
    /// <param name="getGameServers">Provider returning all game servers.</param>
    /// <param name="culture">Response culture.</param>
    /// <param name="timeProvider">Optional time provider.</param>
    /// <param name="logger">Optional audit logger.</param>
    public DiscordGameMasterCommands(
        Func<IPlayerContext> createContext,
        Func<IReadOnlyList<IGameServer>> getGameServers,
        CultureInfo culture,
        TimeProvider? timeProvider = null,
        ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(createContext);
        ArgumentNullException.ThrowIfNull(getGameServers);
        this._createContext = createContext;
        this._getGameServers = getGameServers;
        this._culture = culture;
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._logger = logger;
    }

    /// <summary>Executes <c>/announce</c>.</summary>
    /// <param name="userId">Caller Discord user ID.</param>
    /// <param name="userName">Caller Discord username.</param>
    /// <param name="hasGmRoleOnRoutingGuild">Whether caller holds the layout <c>gm</c> role on the routing guild.</param>
    /// <param name="text">Notice text.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Reply, optional staff alert, and optional global notice embed.</returns>
    public async ValueTask<DiscordGameMasterAnswer> AnnounceAsync(
        ulong userId,
        string userName,
        bool hasGmRoleOnRoutingGuild,
        string text,
        CancellationToken cancellationToken = default)
    {
        var now = this._timeProvider.GetUtcNow().UtcDateTime;
        var gmChar = await this.AuthorizeAsync(userId, hasGmRoleOnRoutingGuild, cancellationToken).ConfigureAwait(false);
        if (gmChar is null)
        {
            return this.NotAllowed(now);
        }

        var trimmed = (text ?? string.Empty).Trim();
        if (trimmed.Length > MaxAnnouncementLength)
        {
            return new DiscordGameMasterAnswer(
                new DiscordEmbed(
                    DiscordLocalization.Get("Gm_Title", this._culture),
                    DiscordLocalization.Format("Gm_AnnouncementTooLong", this._culture, MaxAnnouncementLength),
                    DiscordMarkdown.EventColor,
                    now));
        }

        var servers = this._getGameServers();
        var succeeded = 0;
        foreach (var server in servers)
        {
            try
            {
                await server.SendGlobalMessageAsync(trimmed, MessageType.GoldenCenter).ConfigureAwait(false);
                succeeded++;
            }
            catch (Exception ex)
            {
                this._logger?.LogWarning("GM /announce failed on server {ServerId}: {Message}", server.Id, DiscordSecretRedactor.Redact(ex));
            }
        }

        var escapedText = DiscordMarkdown.Escape(trimmed);
        var replyText = succeeded == servers.Count && servers.Count > 0
            ? DiscordLocalization.Format("Gm_Announced", this._culture, escapedText)
            : DiscordLocalization.Format("Gm_AnnouncedPartially", this._culture, escapedText, succeeded, servers.Count);

        var alert = this.BuildStaffAlert(userName, userId, gmChar, "announce", trimmed, now);
        var announcement = succeeded > 0
            ? new DiscordEmbed(DiscordLocalization.Get("GlobalNotice_Title", this._culture), escapedText, DiscordMarkdown.NoticeColor, now, Footer: null)
            : null;

        return new DiscordGameMasterAnswer(
            new DiscordEmbed(DiscordLocalization.Get("Gm_Title", this._culture), replyText, DiscordMarkdown.EventColor, now),
            alert,
            announcement);
    }

    /// <summary>Executes <c>/kick</c>.</summary>
    /// <param name="userId">Caller Discord user ID.</param>
    /// <param name="userName">Caller Discord username.</param>
    /// <param name="hasGmRoleOnRoutingGuild">Whether caller holds the layout <c>gm</c> role on the routing guild.</param>
    /// <param name="characterName">Target character name.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Reply and staff alert.</returns>
    public async ValueTask<DiscordGameMasterAnswer> KickAsync(
        ulong userId,
        string userName,
        bool hasGmRoleOnRoutingGuild,
        string characterName,
        CancellationToken cancellationToken = default)
    {
        var now = this._timeProvider.GetUtcNow().UtcDateTime;
        var gmChar = await this.AuthorizeAsync(userId, hasGmRoleOnRoutingGuild, cancellationToken).ConfigureAwait(false);
        if (gmChar is null)
        {
            return this.NotAllowed(now);
        }

        var target = (characterName ?? string.Empty).Trim();
        var disconnected = false;
        foreach (var server in this._getGameServers())
        {
            if (await server.DisconnectPlayerAsync(target).ConfigureAwait(false))
            {
                disconnected = true;
                break;
            }
        }

        var escaped = DiscordMarkdown.Escape(target);
        var replyText = disconnected
            ? DiscordLocalization.Format("Gm_Kicked", this._culture, escaped)
            : DiscordLocalization.Format("Gm_NotOnline", this._culture, escaped);

        return new DiscordGameMasterAnswer(
            new DiscordEmbed(DiscordLocalization.Get("Gm_Title", this._culture), replyText, DiscordMarkdown.EventColor, now),
            this.BuildStaffAlert(userName, userId, gmChar, "kick", target, now));
    }

    /// <summary>Executes <c>/ban</c>.</summary>
    /// <param name="userId">Caller Discord user ID.</param>
    /// <param name="userName">Caller Discord username.</param>
    /// <param name="hasGmRoleOnRoutingGuild">Whether caller holds the layout <c>gm</c> role on the routing guild.</param>
    /// <param name="characterName">Target character name.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Reply and staff alert.</returns>
    public async ValueTask<DiscordGameMasterAnswer> BanAsync(
        ulong userId,
        string userName,
        bool hasGmRoleOnRoutingGuild,
        string characterName,
        CancellationToken cancellationToken = default)
    {
        var now = this._timeProvider.GetUtcNow().UtcDateTime;
        var gmChar = await this.AuthorizeAsync(userId, hasGmRoleOnRoutingGuild, cancellationToken).ConfigureAwait(false);
        if (gmChar is null)
        {
            return this.NotAllowed(now);
        }

        var target = (characterName ?? string.Empty).Trim();
        var banned = false;
        foreach (var server in this._getGameServers())
        {
            if (await server.BanPlayerAsync(target).ConfigureAwait(false))
            {
                banned = true;
                break;
            }
        }

        var escaped = DiscordMarkdown.Escape(target);
        var replyText = banned
            ? DiscordLocalization.Format("Gm_Banned", this._culture, escaped)
            : DiscordLocalization.Format("Gm_NotOnline", this._culture, escaped);

        return new DiscordGameMasterAnswer(
            new DiscordEmbed(DiscordLocalization.Get("Gm_Title", this._culture), replyText, DiscordMarkdown.EventColor, now),
            this.BuildStaffAlert(userName, userId, gmChar, "ban", target, now));
    }

    private async ValueTask<string?> AuthorizeAsync(ulong userId, bool hasGmRoleOnRoutingGuild, CancellationToken cancellationToken)
    {
        if (!hasGmRoleOnRoutingGuild)
        {
            return null;
        }

        using var context = this._createContext();
        var link = await context.GetAccountExternalLinkByUserAsync(
            DiscordRealmProfile.AccountLinkProvider,
            userId.ToString(CultureInfo.InvariantCulture),
            cancellationToken).ConfigureAwait(false);

        if (link is null || string.IsNullOrEmpty(link.CharacterName))
        {
            return null;
        }

        var ownerAccountId = await context.GetAccountIdByCharacterNameAsync(link.CharacterName, cancellationToken).ConfigureAwait(false);
        if (ownerAccountId != link.AccountId)
        {
            return null;
        }

        var status = await context.GetCharacterStatusAsync(link.CharacterName, cancellationToken).ConfigureAwait(false);
        return status == CharacterStatus.GameMaster ? link.CharacterName : null;
    }

    private DiscordGameMasterAnswer NotAllowed(DateTime now) =>
        new(new DiscordEmbed(
            DiscordLocalization.Get("Gm_Title", this._culture),
            DiscordLocalization.Get("Gm_NotAllowed", this._culture),
            DiscordMarkdown.EventColor,
            now));

    private DiscordEmbed BuildStaffAlert(string userName, ulong userId, string gmCharacter, string command, string arg, DateTime now)
    {
        this._logger?.LogInformation("GM audit: {UserName} ({UserId}, {Character}) executed /{Command} {Argument}", userName, userId, gmCharacter, command, arg);
        return new DiscordEmbed(
            DiscordLocalization.Get("StaffAlert_Title", this._culture),
            DiscordLocalization.Format("StaffAlert_Text", this._culture, DiscordMarkdown.Escape(userName), DiscordMarkdown.Escape(gmCharacter), command, DiscordMarkdown.Escape(arg)),
            DiscordMarkdown.CastleSiegeColor,
            now);
    }
}
