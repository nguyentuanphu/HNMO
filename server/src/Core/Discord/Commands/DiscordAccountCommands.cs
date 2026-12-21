// <copyright file="DiscordAccountCommands.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.Discord;

using System.Globalization;
using System.Threading;
using HNMO.DataModel.Entities;
using HNMO.Interfaces;
using HNMO.Persistence;

/// <summary>
/// Handles account-linking slash commands (<c>/link</c>, <c>/unlink</c>, <c>/character</c>, <c>/notify</c>).
/// </summary>
public sealed class DiscordAccountCommands
{
    private readonly AccountLinkManager _linkManager;
    private readonly CultureInfo _culture;
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordAccountCommands"/> class.
    /// </summary>
    /// <param name="linkManager">Account link manager.</param>
    /// <param name="culture">Response culture.</param>
    /// <param name="timeProvider">Optional time provider.</param>
    public DiscordAccountCommands(AccountLinkManager linkManager, CultureInfo culture, TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(linkManager);
        this._linkManager = linkManager;
        this._culture = culture;
        this._timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <summary>Formats active notification flags for Discord replies.</summary>
    /// <param name="notifications">Flag bitmask.</param>
    /// <param name="culture">Target culture.</param>
    /// <returns>Comma-separated localized names, or localized <c>nothing</c>.</returns>
    public static string FormatNotifications(AccountNotificationTypes notifications, CultureInfo culture)
    {
        var items = new List<string>(3);
        if (notifications.HasFlag(AccountNotificationTypes.LoginAttempt))
        {
            items.Add(DiscordLocalization.Get("Notify_Type_Login", culture));
        }

        if (notifications.HasFlag(AccountNotificationTypes.LetterReceived))
        {
            items.Add(DiscordLocalization.Get("Notify_Type_Letter", culture));
        }

        if (notifications.HasFlag(AccountNotificationTypes.FriendOnline))
        {
            items.Add(DiscordLocalization.Get("Notify_Type_Friend", culture));
        }

        return items.Count > 0 ? string.Join(", ", items) : DiscordLocalization.Get("Notify_None", culture);
    }

    /// <summary>Handles <c>/link code:&lt;code&gt;</c>.</summary>
    /// <param name="userId">Discord user snowflake ID.</param>
    /// <param name="userName">Discord username.</param>
    /// <param name="code">One-time link code.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Reply embed and role changes.</returns>
    public async ValueTask<DiscordCommandAnswer> LinkAsync(
        ulong userId,
        string userName,
        string code,
        CancellationToken cancellationToken = default)
    {
        var now = this._timeProvider.GetUtcNow().UtcDateTime;
        var title = DiscordLocalization.Get("Link_Title", this._culture);
        var linked = await this._linkManager.LinkAsync(code, userId.ToString(CultureInfo.InvariantCulture), userName, cancellationToken).ConfigureAwait(false);
        if (linked is null)
        {
            return new DiscordCommandAnswer(
                new DiscordEmbed(title, DiscordLocalization.Get("Link_InvalidCode", this._culture), DiscordMarkdown.EventColor, now),
                []);
        }

        var roleChanges = new List<DiscordRoleChange>(2) { new(userId, IsLinked: true) };
        if (ulong.TryParse(linked.ReplacedExternalUserId, NumberStyles.None, CultureInfo.InvariantCulture, out var previousId)
            && previousId != userId)
        {
            roleChanges.Add(new DiscordRoleChange(previousId, IsLinked: false));
        }

        return new DiscordCommandAnswer(
            new DiscordEmbed(
                title,
                DiscordLocalization.Format("Link_Linked", this._culture, DiscordMarkdown.Escape(linked.CharacterName ?? string.Empty)),
                DiscordMarkdown.EventColor,
                now),
            roleChanges);
    }

    /// <summary>Handles <c>/unlink</c>.</summary>
    /// <param name="userId">Discord user snowflake ID.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Reply embed and role change when previously linked.</returns>
    public async ValueTask<DiscordCommandAnswer> UnlinkAsync(ulong userId, CancellationToken cancellationToken = default)
    {
        var now = this._timeProvider.GetUtcNow().UtcDateTime;
        var title = DiscordLocalization.Get("Link_Title", this._culture);
        var removed = await this._linkManager.UnlinkUserAsync(userId.ToString(CultureInfo.InvariantCulture), cancellationToken).ConfigureAwait(false);
        if (!removed)
        {
            return new DiscordCommandAnswer(
                new DiscordEmbed(title, DiscordLocalization.Get("Link_NotLinked", this._culture), DiscordMarkdown.EventColor, now),
                []);
        }

        return new DiscordCommandAnswer(
            new DiscordEmbed(title, DiscordLocalization.Get("Link_Unlinked", this._culture), DiscordMarkdown.EventColor, now),
            [new DiscordRoleChange(userId, IsLinked: false)]);
    }

    /// <summary>Handles <c>/character name:&lt;name&gt;</c>.</summary>
    /// <param name="userId">Discord user snowflake ID.</param>
    /// <param name="characterName">Target character name.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Reply embed.</returns>
    public async ValueTask<DiscordCommandAnswer> SelectCharacterAsync(ulong userId, string characterName, CancellationToken cancellationToken = default)
    {
        var now = this._timeProvider.GetUtcNow().UtcDateTime;
        var title = DiscordLocalization.Get("Link_Title", this._culture);
        var outcome = await this._linkManager.SelectCharacterAsync(userId.ToString(CultureInfo.InvariantCulture), characterName, cancellationToken).ConfigureAwait(false);
        var text = outcome switch
        {
            LinkCharacterSelectionOutcome.Selected => DiscordLocalization.Format("Character_Selected", this._culture, DiscordMarkdown.Escape(characterName)),
            LinkCharacterSelectionOutcome.CharacterNotFound => DiscordLocalization.Format("Character_NotOfAccount", this._culture, DiscordMarkdown.Escape(characterName)),
            _ => DiscordLocalization.Get("Link_NotLinked", this._culture),
        };

        return new DiscordCommandAnswer(new DiscordEmbed(title, text, DiscordMarkdown.EventColor, now), []);
    }

    /// <summary>Handles <c>/notify type:&lt;login|letter|friend&gt; enabled:&lt;bool&gt;</c>.</summary>
    /// <param name="userId">Discord user snowflake ID.</param>
    /// <param name="typeKeyword">Notification keyword.</param>
    /// <param name="enabled">Explicit enabled state.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Reply embed.</returns>
    public async ValueTask<DiscordCommandAnswer> SetNotificationAsync(
        ulong userId,
        string typeKeyword,
        bool enabled,
        CancellationToken cancellationToken = default)
    {
        var now = this._timeProvider.GetUtcNow().UtcDateTime;
        var title = DiscordLocalization.Get("Link_Title", this._culture);
        var flag = AccountLinkManager.ParseNotificationKeyword(typeKeyword);
        var updated = await this._linkManager.SetNotificationByUserAsync(
            userId.ToString(CultureInfo.InvariantCulture),
            flag,
            enabled,
            cancellationToken).ConfigureAwait(false);

        var description = updated is { } flags
            ? DiscordLocalization.Format("Notify_Changed", this._culture, FormatNotifications(flags, this._culture))
            : DiscordLocalization.Get("Link_NotLinked", this._culture);

        return new DiscordCommandAnswer(new DiscordEmbed(title, description, DiscordMarkdown.EventColor, now));
    }
}

/// <summary>
/// Builds opt-in Discord direct message notifications for login blocks, letters, and friend logins.
/// </summary>
public sealed class DiscordDirectMessages
{
    private readonly Func<IPlayerContext> _createContext;
    private readonly CultureInfo _culture;
    private readonly Func<byte, string?>? _getServerName;
    private readonly Func<string, CancellationToken, ValueTask<byte?>>? _getFriendOnlineServerIdAsync;
    private readonly Func<Guid, CancellationToken, ValueTask<IReadOnlyList<Guid>>>? _getFriendAccountIdsAsync;

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordDirectMessages"/> class.
    /// </summary>
    /// <param name="createContext">Persistence context factory.</param>
    /// <param name="culture">Response culture.</param>
    /// <param name="getServerName">Optional server display name resolver.</param>
    /// <param name="getFriendOnlineServerIdAsync">Optional visibility check returning <see langword="null"/> when invisible/offline.</param>
    /// <param name="getFriendAccountIdsAsync">Optional lookup returning account IDs of players who have the entering character as a friend.</param>
    public DiscordDirectMessages(
        Func<IPlayerContext> createContext,
        CultureInfo culture,
        Func<byte, string?>? getServerName = null,
        Func<string, CancellationToken, ValueTask<byte?>>? getFriendOnlineServerIdAsync = null,
        Func<Guid, CancellationToken, ValueTask<IReadOnlyList<Guid>>>? getFriendAccountIdsAsync = null)
    {
        ArgumentNullException.ThrowIfNull(createContext);
        this._createContext = createContext;
        this._culture = culture;
        this._getServerName = getServerName;
        this._getFriendOnlineServerIdAsync = getFriendOnlineServerIdAsync;
        this._getFriendAccountIdsAsync = getFriendAccountIdsAsync;
    }

    /// <summary>Builds DM messages triggered by a <see cref="GameEvent"/>.</summary>
    /// <param name="gameEvent">The event.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Zero or more direct messages to dispatch.</returns>
    public async ValueTask<IReadOnlyList<DiscordDirectMessage>> BuildAsync(GameEvent gameEvent, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(gameEvent);
        return gameEvent switch
        {
            AccountLoginBlockedEvent blocked => await this.ForLoginBlockedAsync(blocked, cancellationToken).ConfigureAwait(false),
            LetterReceivedEvent letter => await this.ForLetterReceivedAsync(letter, cancellationToken).ConfigureAwait(false),
            PlayerEnteredGameEvent entered => await this.ForPlayerEnteredAsync(entered, cancellationToken).ConfigureAwait(false),
            _ => [],
        };
    }

    private async ValueTask<IReadOnlyList<DiscordDirectMessage>> ForLoginBlockedAsync(AccountLoginBlockedEvent blocked, CancellationToken cancellationToken)
    {
        using var context = this._createContext();
        var accountId = await context.GetAccountIdByLoginNameAsync(blocked.LoginName, cancellationToken).ConfigureAwait(false);
        if (accountId is not { } id)
        {
            return [];
        }

        var link = await context.GetAccountExternalLinkAsync(id, DiscordRealmProfile.AccountLinkProvider, cancellationToken).ConfigureAwait(false);
        if (!TryGetTargetUserId(link, AccountNotificationTypes.LoginAttempt, out var userId))
        {
            return [];
        }

        var serverLabel = this._getServerName?.Invoke(blocked.ServerId) ?? blocked.ServerId.ToString(CultureInfo.InvariantCulture);
        return
        [
            new DiscordDirectMessage(
                userId,
                new DiscordEmbed(
                    DiscordLocalization.Get("Link_Title", this._culture),
                    DiscordLocalization.Format("Dm_LoginAttempt", this._culture, DiscordMarkdown.Escape(serverLabel)),
                    DiscordMarkdown.EventColor,
                    blocked.TimestampUtc)),
        ];
    }

    private async ValueTask<IReadOnlyList<DiscordDirectMessage>> ForLetterReceivedAsync(LetterReceivedEvent letter, CancellationToken cancellationToken)
    {
        using var context = this._createContext();
        var accountId = await context.GetAccountIdByCharacterNameAsync(letter.ReceiverName, cancellationToken).ConfigureAwait(false);
        if (accountId is not { } id)
        {
            return [];
        }

        var link = await context.GetAccountExternalLinkAsync(id, DiscordRealmProfile.AccountLinkProvider, cancellationToken).ConfigureAwait(false);
        if (!TryGetTargetUserId(link, AccountNotificationTypes.LetterReceived, out var userId))
        {
            return [];
        }

        return
        [
            new DiscordDirectMessage(
                userId,
                new DiscordEmbed(
                    DiscordLocalization.Get("Link_Title", this._culture),
                    DiscordLocalization.Format(
                        "Dm_LetterReceived",
                        this._culture,
                        DiscordMarkdown.Escape(letter.ReceiverName),
                        DiscordMarkdown.Escape(letter.SenderName),
                        DiscordMarkdown.Escape(letter.Subject)),
                    DiscordMarkdown.EventColor,
                    letter.TimestampUtc)),
        ];
    }

    private async ValueTask<IReadOnlyList<DiscordDirectMessage>> ForPlayerEnteredAsync(PlayerEnteredGameEvent entered, CancellationToken cancellationToken)
    {
        if (this._getFriendAccountIdsAsync is null)
        {
            return [];
        }

        if (this._getFriendOnlineServerIdAsync is not null)
        {
            var onlineServerId = await this._getFriendOnlineServerIdAsync(entered.CharacterName, cancellationToken).ConfigureAwait(false);
            if (onlineServerId is null)
            {
                return [];
            }
        }

        var friendAccountIds = await this._getFriendAccountIdsAsync(entered.CharacterId, cancellationToken).ConfigureAwait(false);
        if (friendAccountIds.Count == 0)
        {
            return [];
        }

        using var context = this._createContext();
        var links = await context.GetAccountExternalLinksAsync(DiscordRealmProfile.AccountLinkProvider, friendAccountIds, cancellationToken).ConfigureAwait(false);
        var result = new List<DiscordDirectMessage>(links.Count);

        foreach (var link in links)
        {
            if (!TryGetTargetUserId(link, AccountNotificationTypes.FriendOnline, out var userId))
            {
                continue;
            }

            result.Add(new DiscordDirectMessage(
                userId,
                new DiscordEmbed(
                    DiscordLocalization.Get("Link_Title", this._culture),
                    DiscordLocalization.Format("Dm_FriendOnline", this._culture, DiscordMarkdown.Escape(entered.CharacterName)),
                    DiscordMarkdown.EventColor,
                    entered.TimestampUtc)));
        }

        return result;
    }

    private static bool TryGetTargetUserId(AccountExternalLink? link, AccountNotificationTypes requiredFlag, out ulong userId)
    {
        userId = 0;
        if (link is null
            || link.ExternalUserId is null
            || !link.Notifications.HasFlag(requiredFlag)
            || !ulong.TryParse(link.ExternalUserId, NumberStyles.None, CultureInfo.InvariantCulture, out userId))
        {
            return false;
        }

        return true;
    }
}
