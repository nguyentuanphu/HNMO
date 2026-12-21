// <copyright file="DiscordChatBridge.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.Discord;

using System.ComponentModel;
using System.Globalization;
using System.Threading;
using HNMO.DataModel.Entities;
using HNMO.Interfaces;
using HNMO.Persistence;

/// <summary>
/// Coordinates bidirectional chat bridging, guild/alliance channel binding rules,
/// flood guarding, and localized reply formatting (spec §5.8, OQ-13).
/// </summary>
public sealed class DiscordChatBridge
{
    private readonly DiscordChatBridgeSettings _settings;
    private readonly GuildChatBindingStore _bindingStore;
    private readonly DiscordFloodGuard _floodGuard;
    private readonly Func<IPlayerContext> _createContext;
    private readonly Func<IGuildServerContext>? _createGuildContext;
    private readonly IGuildServer? _guildServer;
    private readonly IEventPublisher? _eventPublisher;
    private readonly Func<ulong?> _getWorldChatChannelId;
    private readonly IReadOnlyList<IExternalChatMessageReceivedPlugIn> _filters;
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordChatBridge"/> class.
    /// </summary>
    /// <param name="settings">Chat bridge settings.</param>
    /// <param name="bindingStore">Realm-scoped binding store.</param>
    /// <param name="createContext">Player persistence context factory.</param>
    /// <param name="getWorldChatChannelId">Delegate returning the active world chat channel ID.</param>
    /// <param name="eventPublisher">Optional game event publisher.</param>
    /// <param name="guildServer">Optional runtime guild server.</param>
    /// <param name="createGuildContext">Optional guild persistence context factory.</param>
    /// <param name="filters">Optional external chat filter plug-ins.</param>
    /// <param name="timeProvider">Optional time provider.</param>
    public DiscordChatBridge(
        DiscordChatBridgeSettings settings,
        GuildChatBindingStore bindingStore,
        Func<IPlayerContext> createContext,
        Func<ulong?> getWorldChatChannelId,
        IEventPublisher? eventPublisher = null,
        IGuildServer? guildServer = null,
        Func<IGuildServerContext>? createGuildContext = null,
        IReadOnlyList<IExternalChatMessageReceivedPlugIn>? filters = null,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(bindingStore);
        ArgumentNullException.ThrowIfNull(createContext);
        ArgumentNullException.ThrowIfNull(getWorldChatChannelId);

        this._settings = settings;
        this._bindingStore = bindingStore;
        this._createContext = createContext;
        this._getWorldChatChannelId = getWorldChatChannelId;
        this._eventPublisher = eventPublisher;
        this._guildServer = guildServer;
        this._createGuildContext = createGuildContext;
        this._filters = filters ?? [];
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._floodGuard = new DiscordFloodGuard(settings.GetEffectiveMaximumMessagesPerMinute(), this._timeProvider);
    }

    /// <summary>
    /// Parses a slash command <c>scope</c> option (case-sensitive match to <c>"alliance"</c>, else <see cref="GuildChatScope.Guild"/>).
    /// </summary>
    /// <param name="scopeOption">Raw option string.</param>
    /// <returns>The parsed scope.</returns>
    public static GuildChatScope ParseScope(string? scopeOption) =>
        string.Equals(scopeOption, "alliance", StringComparison.Ordinal) ? GuildChatScope.Alliance : GuildChatScope.Guild;

    /// <summary>
    /// Validates whether binding is permitted under <see cref="DiscordChatBridgeSettings.BindingMode"/> and <see cref="DiscordChatBridgeSettings.AllowedDiscordServerIds"/>.
    /// </summary>
    /// <param name="settings">Chat bridge settings.</param>
    /// <param name="isHosted">Whether the target server is the game's hosted Discord server.</param>
    /// <param name="discordServerId">Target Discord guild snowflake ID.</param>
    /// <returns><see cref="DiscordChatBindResult.Success"/> when allowed, else refusal reason.</returns>
    public static DiscordChatBindResult CheckAllowed(DiscordChatBridgeSettings settings, bool isHosted, ulong discordServerId)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (isHosted && settings.BindingMode == DiscordGuildChatBindingMode.GuildOwnedOnly)
        {
            return DiscordChatBindResult.ModeNotAllowed;
        }

        if (!isHosted && settings.BindingMode == DiscordGuildChatBindingMode.HostedOnly)
        {
            return DiscordChatBindResult.ModeNotAllowed;
        }

        if (!isHosted
            && settings.AllowedDiscordServerIds.Count > 0
            && !settings.AllowedDiscordServerIds.Contains(discordServerId))
        {
            return DiscordChatBindResult.ServerNotAllowed;
        }

        return DiscordChatBindResult.Success;
    }

    /// <summary>Formats a localized reply embed for a <see cref="DiscordChatPostResult"/>.</summary>
    /// <param name="result">Post outcome.</param>
    /// <param name="characterName">Optional character name.</param>
    /// <param name="culture">Response culture.</param>
    /// <param name="timestampUtc">Embed timestamp.</param>
    /// <returns>The reply embed.</returns>
    public static DiscordEmbed FormatPostAnswer(DiscordChatPostResult result, string? characterName, CultureInfo culture, DateTime timestampUtc)
    {
        var escapedChar = DiscordMarkdown.Escape(characterName ?? string.Empty);
        var description = result switch
        {
            DiscordChatPostResult.Sent => DiscordLocalization.Format("Chat_Sent", culture, escapedChar),
            DiscordChatPostResult.NotBridged => DiscordLocalization.Get("Chat_NotBridged", culture),
            DiscordChatPostResult.NotLinked => DiscordLocalization.Get("Link_NotLinked", culture),
            DiscordChatPostResult.NoCharacter => DiscordLocalization.Get("Chat_NoCharacter", culture),
            DiscordChatPostResult.NotMember => DiscordLocalization.Format("Chat_NotMember", culture, escapedChar),
            DiscordChatPostResult.ChatBanned => DiscordLocalization.Get("Chat_ChatBanned", culture),
            DiscordChatPostResult.TooFast => DiscordLocalization.Get("Chat_TooFast", culture),
            DiscordChatPostResult.Filtered => DiscordLocalization.Get("Chat_Filtered", culture),
            DiscordChatPostResult.Empty => DiscordLocalization.Get("Chat_Empty", culture),
            _ => DiscordLocalization.Get("Command_Failed", culture),
        };

        return new DiscordEmbed(DiscordLocalization.Get("Chat_Title", culture), description, DiscordMarkdown.EventColor, timestampUtc);
    }

    /// <summary>Formats a localized reply embed for a <see cref="DiscordChatBindResult"/>.</summary>
    /// <param name="result">Bind outcome.</param>
    /// <param name="scope">Guild or alliance scope.</param>
    /// <param name="guildName">Optional guild name.</param>
    /// <param name="existingChannelId">Optional already-bound channel ID.</param>
    /// <param name="culture">Response culture.</param>
    /// <param name="timestampUtc">Embed timestamp.</param>
    /// <returns>The reply embed.</returns>
    public static DiscordEmbed FormatBindAnswer(
        DiscordChatBindResult result,
        GuildChatScope scope,
        string? guildName,
        ulong? existingChannelId,
        CultureInfo culture,
        DateTime timestampUtc)
    {
        var escapedGuild = DiscordMarkdown.Escape(guildName ?? string.Empty);
        var description = result switch
        {
            DiscordChatBindResult.Success => DiscordLocalization.Format(
                scope == GuildChatScope.Alliance ? "Bind_AllianceBound" : "Bind_GuildBound",
                culture,
                escapedGuild),
            DiscordChatBindResult.ModeNotAllowed => DiscordLocalization.Get("Bind_ModeNotAllowed", culture),
            DiscordChatBindResult.ServerNotAllowed => DiscordLocalization.Get("Bind_ServerNotAllowed", culture),
            DiscordChatBindResult.NotLinked => DiscordLocalization.Get("Link_NotLinked", culture),
            DiscordChatBindResult.NotGuildMaster => DiscordLocalization.Get("Bind_NotGuildMaster", culture),
            DiscordChatBindResult.NotAllianceMaster => DiscordLocalization.Get("Bind_NotAllianceMaster", culture),
            DiscordChatBindResult.ChannelInUse => DiscordLocalization.Get("Bind_ChannelInUse", culture),
            DiscordChatBindResult.NotBound => DiscordLocalization.Get("Bind_NotBound", culture),
            DiscordChatBindResult.AlreadyBound => DiscordLocalization.Format("Bind_AlreadyBound", culture, escapedGuild, $"<#{existingChannelId}>"),
            _ => DiscordLocalization.Get("Command_Failed", culture),
        };

        return new DiscordEmbed(DiscordLocalization.Get("Bind_Title", culture), description, DiscordMarkdown.EventColor, timestampUtc);
    }

    /// <summary>
    /// Runs the spec §5.8 10-step inbound Discord-to-game chat pipeline (flood guard checked BEFORE DB queries).
    /// </summary>
    /// <param name="userId">Discord user snowflake ID.</param>
    /// <param name="channelId">Discord channel snowflake ID.</param>
    /// <param name="rawMessage">Raw Discord message text.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Post result, resolved character name, and sanitized message.</returns>
    public async ValueTask<(DiscordChatPostResult Result, string? CharacterName, string SanitizedMessage)> PostToGameAsync(
        ulong userId,
        ulong channelId,
        string rawMessage,
        CancellationToken cancellationToken = default)
    {
        // Step 1: Channel bound or equals WorldChatChannelId.
        var isWorldChat = this._getWorldChatChannelId() == channelId;
        var binding = isWorldChat ? null : this._bindingStore.FindByChannel(channelId);
        if (!isWorldChat && binding is null)
        {
            return (DiscordChatPostResult.NotBridged, null, string.Empty);
        }

        // Step 2: Flood guard BEFORE any DB access.
        if (!this._floodGuard.TryRegister(userId))
        {
            return (DiscordChatPostResult.TooFast, null, string.Empty);
        }

        // Step 3: Account link exists.
        using var context = this._createContext();
        var link = await context.GetAccountExternalLinkByUserAsync(
            DiscordRealmProfile.AccountLinkProvider,
            userId.ToString(CultureInfo.InvariantCulture),
            cancellationToken).ConfigureAwait(false);
        if (link?.ExternalUserId is null)
        {
            return (DiscordChatPostResult.NotLinked, null, string.Empty);
        }

        // Step 4: Selected character exists and account still owns it.
        if (string.IsNullOrEmpty(link.CharacterName)
            || await context.GetAccountIdByCharacterNameAsync(link.CharacterName, cancellationToken).ConfigureAwait(false) != link.AccountId)
        {
            return (DiscordChatPostResult.NoCharacter, link.CharacterName, string.Empty);
        }

        var characterName = link.CharacterName;

        // Step 5: Account chat ban check.
        var banUntil = await context.GetAccountChatBanUntilAsync(link.AccountId, cancellationToken).ConfigureAwait(false);
        if (banUntil is { } until && until > this._timeProvider.GetUtcNow().UtcDateTime)
        {
            return (DiscordChatPostResult.ChatBanned, characterName, string.Empty);
        }

        // Step 6: Guild/alliance membership check.
        var gameChannel = GameChatChannel.World;
        if (binding is not null)
        {
            gameChannel = binding.Scope == GuildChatScope.Alliance ? GameChatChannel.Alliance : GameChatChannel.Guild;
            if (!await this.IsMemberAsync(characterName, binding, cancellationToken).ConfigureAwait(false))
            {
                return (DiscordChatPostResult.NotMember, characterName, string.Empty);
            }
        }

        // Step 7: Sanitize and check empty.
        var sanitized = DiscordChatText.ToGame(rawMessage, this._settings.MaximumMessageLength);
        if (sanitized.Length == 0)
        {
            return (DiscordChatPostResult.Empty, characterName, string.Empty);
        }

        // Step 8: External chat filter plug-ins.
        if (this._filters.Count > 0)
        {
            var cancelArgs = new CancelEventArgs();
            foreach (var filter in this._filters)
            {
                filter.ExternalChatMessageReceived(characterName, sanitized, gameChannel, cancelArgs);
                if (cancelArgs.Cancel)
                {
                    return (DiscordChatPostResult.Filtered, characterName, sanitized);
                }
            }
        }

        // Step 9: Publisher exists.
        if (this._eventPublisher is null)
        {
            return (DiscordChatPostResult.NotBridged, characterName, sanitized);
        }

        // Step 10: Publish message (OQ-13 parity: offline guild with runtime id 0 still returns Sent).
        var sender = BridgedChatSender.Format(characterName);
        if (gameChannel == GameChatChannel.World)
        {
            await this._eventPublisher.WorldChatMessageAsync(sender, sanitized).ConfigureAwait(false);
            return (DiscordChatPostResult.Sent, characterName, sanitized);
        }

        var runtimeGuildId = this._guildServer is not null
            ? await this._guildServer.GetGuildIdAsync(binding!.GuildId).ConfigureAwait(false)
            : 0u;
        if (runtimeGuildId != 0)
        {
            if (gameChannel == GameChatChannel.Alliance)
            {
                await this._eventPublisher.AllianceMessageAsync(runtimeGuildId, sender, sanitized).ConfigureAwait(false);
            }
            else
            {
                await this._eventPublisher.GuildMessageAsync(runtimeGuildId, sender, sanitized).ConfigureAwait(false);
            }
        }

        return (DiscordChatPostResult.Sent, characterName, sanitized);
    }

    /// <summary>
    /// Validates caller eligibility and binds a Discord channel to a guild or alliance chat.
    /// </summary>
    /// <param name="userId">Caller Discord user snowflake ID.</param>
    /// <param name="serverId">Discord server snowflake ID.</param>
    /// <param name="channelId">Discord channel snowflake ID.</param>
    /// <param name="scope">Requested guild or alliance scope.</param>
    /// <param name="isHosted">Whether hosted on the routing guild.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Bind outcome, resolved guild name, and conflicting channel ID if any.</returns>
    public async ValueTask<(DiscordChatBindResult Result, string? GuildName, ulong? ExistingChannelId)> BindChannelAsync(
        ulong userId,
        ulong serverId,
        ulong channelId,
        GuildChatScope scope,
        bool isHosted,
        CancellationToken cancellationToken = default)
    {
        var allowed = CheckAllowed(this._settings, isHosted, serverId);
        if (allowed != DiscordChatBindResult.Success)
        {
            return (allowed, null, null);
        }

        var check = await this.ValidateMasterAsync(userId, scope, cancellationToken).ConfigureAwait(false);
        if (check.Result != DiscordChatBindResult.Success)
        {
            return (check.Result, check.GuildName, null);
        }

        var (bindResult, existing) = await this._bindingStore.BindAsync(
            check.TargetGuildId,
            scope,
            serverId,
            channelId,
            isHosted,
            check.CharacterName!,
            cancellationToken).ConfigureAwait(false);

        ulong? existingChannelId = null;
        if (bindResult == DiscordChatBindResult.AlreadyBound && existing is not null
            && ulong.TryParse(existing.ExternalChannelId, NumberStyles.None, CultureInfo.InvariantCulture, out var parsedId))
        {
            existingChannelId = parsedId;
        }

        return (bindResult, check.GuildName, existingChannelId);
    }

    /// <summary>
    /// Unbinds a channel when the caller either holds <c>ManageChannel</c> or is the linked GM/alliance master of that binding.
    /// </summary>
    /// <param name="userId">Caller Discord user snowflake ID.</param>
    /// <param name="channelId">Target channel snowflake ID.</param>
    /// <param name="userManagesChannel">Whether caller has <c>ManageChannel</c> permission.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Unbind result.</returns>
    public async ValueTask<DiscordChatBindResult> UnbindChannelAsync(
        ulong userId,
        ulong channelId,
        bool userManagesChannel,
        CancellationToken cancellationToken = default)
    {
        var binding = this._bindingStore.FindByChannel(channelId);
        if (binding is null)
        {
            return DiscordChatBindResult.NotBound;
        }

        if (!userManagesChannel)
        {
            var check = await this.ValidateMasterAsync(userId, binding.Scope, cancellationToken).ConfigureAwait(false);
            if (check.Result != DiscordChatBindResult.Success || check.TargetGuildId != binding.GuildId)
            {
                return binding.Scope == GuildChatScope.Alliance
                    ? DiscordChatBindResult.NotAllianceMaster
                    : DiscordChatBindResult.NotGuildMaster;
            }
        }

        await this._bindingStore.RemoveAsync(guildId: null, channelId, cancellationToken).ConfigureAwait(false);
        return DiscordChatBindResult.Success;
    }

    private async ValueTask<bool> IsMemberAsync(string characterName, GuildChatBinding binding, CancellationToken cancellationToken)
    {
        if (this._createGuildContext is null)
        {
            return false;
        }

        using var guildContext = this._createGuildContext();
        var membership = await guildContext.GetGuildMembershipAsync(characterName).ConfigureAwait(false);
        if (membership is null)
        {
            return false;
        }

        return binding.Scope == GuildChatScope.Alliance
            ? (membership.AllianceMasterGuildId ?? membership.GuildId) == binding.GuildId
            : membership.GuildId == binding.GuildId;
    }

    private async ValueTask<(DiscordChatBindResult Result, Guid TargetGuildId, string? GuildName, string? CharacterName)> ValidateMasterAsync(
        ulong userId,
        GuildChatScope scope,
        CancellationToken cancellationToken)
    {
        using var context = this._createContext();
        var link = await context.GetAccountExternalLinkByUserAsync(
            DiscordRealmProfile.AccountLinkProvider,
            userId.ToString(CultureInfo.InvariantCulture),
            cancellationToken).ConfigureAwait(false);
        if (link?.ExternalUserId is null)
        {
            return (DiscordChatBindResult.NotLinked, Guid.Empty, null, null);
        }

        if (string.IsNullOrEmpty(link.CharacterName)
            || await context.GetAccountIdByCharacterNameAsync(link.CharacterName, cancellationToken).ConfigureAwait(false) != link.AccountId)
        {
            return (DiscordChatBindResult.NotGuildMaster, Guid.Empty, null, null);
        }

        if (this._createGuildContext is null)
        {
            return (DiscordChatBindResult.NotGuildMaster, Guid.Empty, null, null);
        }

        using var guildContext = this._createGuildContext();
        var membership = await guildContext.GetGuildMembershipAsync(link.CharacterName).ConfigureAwait(false);
        if (membership is null || membership.Position != GuildPosition.GuildMaster)
        {
            return (DiscordChatBindResult.NotGuildMaster, Guid.Empty, null, link.CharacterName);
        }

        if (scope == GuildChatScope.Alliance)
        {
            if (membership.AllianceMasterGuildId is { } masterId && masterId != membership.GuildId)
            {
                return (DiscordChatBindResult.NotAllianceMaster, Guid.Empty, null, link.CharacterName);
            }

            var alliances = await guildContext.GetAlliancesAsync(membership.GuildId).ConfigureAwait(false);
            if (alliances.Count == 0)
            {
                return (DiscordChatBindResult.NotAllianceMaster, Guid.Empty, null, link.CharacterName);
            }
        }

        var names = await guildContext.GetPersistentGuildNamesAsync([membership.GuildId]).ConfigureAwait(false);
        names.TryGetValue(membership.GuildId, out var guildName);
        return (DiscordChatBindResult.Success, membership.GuildId, guildName, link.CharacterName);
    }
}
