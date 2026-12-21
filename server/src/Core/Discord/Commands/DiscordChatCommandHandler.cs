// <copyright file="DiscordChatCommandHandler.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.Discord;

using System.Globalization;
using System.Threading;
using HNMO.DataModel.Entities;
using HNMO.Interfaces;

/// <summary>
/// Handles the in-game <c>/discord</c> chat command (<c>link</c>, <c>unlink</c>, <c>notify</c>, status).
/// Enforces the same 30-second cooldown on <c>/discord link</c> as packet <c>C1 F5:04</c> (OQ-10).
/// </summary>
public sealed class DiscordChatCommandHandler
{
    private readonly AccountLinkManager _linkManager;
    private readonly IEventPublisher? _eventPublisher;
    private readonly byte _serverId;

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordChatCommandHandler"/> class.
    /// </summary>
    /// <param name="linkManager">Shared account link manager.</param>
    /// <param name="eventPublisher">Optional event publisher for unlink events.</param>
    /// <param name="serverId">Originating game server ID.</param>
    public DiscordChatCommandHandler(AccountLinkManager linkManager, IEventPublisher? eventPublisher = null, byte serverId = 0)
    {
        ArgumentNullException.ThrowIfNull(linkManager);
        this._linkManager = linkManager;
        this._eventPublisher = eventPublisher;
        this._serverId = serverId;
    }

    /// <summary>
    /// Executes an in-game <c>/discord</c> command and returns the localized player notice text.
    /// </summary>
    /// <param name="accountId">Calling account ID.</param>
    /// <param name="characterName">Calling character name.</param>
    /// <param name="playerKey">Player instance for weak-reference cooldown sharing with packet C1 F5:04.</param>
    /// <param name="action">Sub-action (<c>null</c>/empty, <c>link</c>, <c>unlink</c>, or <c>notify</c>).</param>
    /// <param name="argument">Optional keyword for <c>notify</c> (<c>login</c>, <c>letter</c>, <c>friend</c>).</param>
    /// <param name="culture">Player culture.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Result tuple containing link-code status (when applicable) and player-facing notice text.</returns>
    public async ValueTask<(DiscordLinkCodeResult? CodeResult, string Message)> ExecuteAsync(
        Guid accountId,
        string characterName,
        object? playerKey,
        string? action,
        string? argument,
        CultureInfo culture,
        CancellationToken cancellationToken = default)
    {
        var normalizedAction = action?.Trim().ToLowerInvariant() ?? string.Empty;
        switch (normalizedAction)
        {
            case "":
            {
                var link = await this._linkManager.GetLinkAsync(accountId, cancellationToken).ConfigureAwait(false);
                if (link is null)
                {
                    return (null, DiscordLocalization.GetPlayerMessage("DiscordNotLinked", culture));
                }

                return (null, DiscordLocalization.FormatPlayerMessage(
                    "DiscordLinked",
                    culture,
                    link.ExternalUserName ?? link.ExternalUserId ?? string.Empty,
                    link.CharacterName ?? characterName));
            }

            case "link":
            {
                var (result, code) = await this._linkManager.TryCreateCodeWithCooldownAsync(
                    accountId,
                    characterName,
                    playerKey,
                    cancellationToken).ConfigureAwait(false);
                if (result == DiscordLinkCodeResult.TooSoon)
                {
                    return (DiscordLinkCodeResult.TooSoon, DiscordLocalization.Get("Chat_TooFast", culture));
                }

                return (DiscordLinkCodeResult.Created, DiscordLocalization.FormatPlayerMessage(
                    "DiscordLinkCode",
                    culture,
                    code ?? string.Empty,
                    (int)AccountLinkManager.CodeValidity.TotalMinutes));
            }

            case "unlink":
            {
                var removed = await this._linkManager.UnlinkAccountAsync(accountId, this._eventPublisher, this._serverId, cancellationToken).ConfigureAwait(false);
                return (null, removed is null
                    ? DiscordLocalization.GetPlayerMessage("DiscordNotLinked", culture)
                    : DiscordLocalization.GetPlayerMessage("DiscordUnlinked", culture));
            }

            case "notify":
            {
                var flag = AccountLinkManager.ParseNotificationKeyword(argument);
                var updated = await this._linkManager.SetNotificationAsync(accountId, flag, enabled: null, cancellationToken).ConfigureAwait(false);
                if (updated is not { } flags)
                {
                    return (null, DiscordLocalization.GetPlayerMessage("DiscordNotLinked", culture));
                }

                return (null, DiscordLocalization.FormatPlayerMessage(
                    "DiscordNotifications",
                    culture,
                    DiscordAccountCommands.FormatNotifications(flags, culture)));
            }

            default:
                return (null, DiscordLocalization.GetPlayerMessage("DiscordNotLinked", culture));
        }
    }
}
