// <copyright file="DiscordInboundChatPipeline.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Discord;

/// <summary>10-step inbound Discord-to-game chat pipeline and binding allowlist checks (§5.8).</summary>
public static class DiscordInboundChatPipeline
{
    /// <summary>Evaluates <see cref="DiscordChatBridgeSettings"/> binding mode and server allowlist (§5.8).</summary>
    /// <param name="settings">The chat bridge settings.</param>
    /// <param name="isHosted">Whether the binding is hosted on the routing guild.</param>
    /// <param name="discordServerId">The target Discord guild ID.</param>
    /// <returns><see cref="DiscordChatBindResult.Success"/> or rejection reason.</returns>
    public static DiscordChatBindResult CheckBindingAllowed(
        DiscordChatBridgeSettings settings,
        bool isHosted,
        ulong discordServerId)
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

    /// <summary>Executes the ordered validation pipeline for <c>/say</c> and <c>MessageReceived</c> (§5.8).</summary>
    /// <param name="isChannelBridged">Step 1: channel is bound or is world chat.</param>
    /// <param name="floodGuard">Step 2: flood guard (checked before DB).</param>
    /// <param name="userId">Discord user ID.</param>
    /// <param name="utcNow">Current UTC timestamp.</param>
    /// <param name="settings">Chat bridge settings.</param>
    /// <param name="rawMessage">Raw Discord message text.</param>
    /// <param name="resolveAccountLinkAsync">Step 3-6 resolver returning (<c>IsLinked</c>, <c>HasOwnedCharacter</c>, <c>ChatBanUntilUtc</c>, <c>IsMember</c>).</param>
    /// <param name="filterMessage">Step 8 external filter returning <c>true</c> if allowed.</param>
    /// <param name="publishAsync">Step 9-10 publisher returning <c>false</c> if event publisher absent.</param>
    /// <returns>The pipeline result.</returns>
    public static async Task<DiscordChatPostResult> ProcessAsync(
        bool isChannelBridged,
        DiscordFloodGuard floodGuard,
        ulong userId,
        DateTime utcNow,
        DiscordChatBridgeSettings settings,
        string? rawMessage,
        Func<ulong, Task<(bool IsLinked, bool HasOwnedCharacter, DateTime? ChatBanUntilUtc, bool IsMember)>> resolveAccountLinkAsync,
        Func<string, bool>? filterMessage = null,
        Func<string, Task<bool>>? publishAsync = null)
    {
        ArgumentNullException.ThrowIfNull(floodGuard);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(resolveAccountLinkAsync);

        if (!isChannelBridged)
        {
            return DiscordChatPostResult.NotBridged;
        }

        if (!floodGuard.TryRegister(userId, utcNow))
        {
            return DiscordChatPostResult.TooFast;
        }

        var (isLinked, hasOwnedCharacter, chatBanUntilUtc, isMember) = await resolveAccountLinkAsync(userId).ConfigureAwait(false);
        if (!isLinked)
        {
            return DiscordChatPostResult.NotLinked;
        }

        if (!hasOwnedCharacter)
        {
            return DiscordChatPostResult.NoCharacter;
        }

        if (chatBanUntilUtc is { } banUntil && DateTime.SpecifyKind(banUntil, DateTimeKind.Utc) > DateTime.SpecifyKind(utcNow, DateTimeKind.Utc))
        {
            return DiscordChatPostResult.ChatBanned;
        }

        if (!isMember)
        {
            return DiscordChatPostResult.NotMember;
        }

        var cleaned = DiscordFormatting.ToGameChatText(rawMessage, settings.MaximumMessageLength);
        if (cleaned.Length == 0)
        {
            return DiscordChatPostResult.Empty;
        }

        if (filterMessage is not null && !filterMessage(cleaned))
        {
            return DiscordChatPostResult.Filtered;
        }

        if (publishAsync is null || !await publishAsync(cleaned).ConfigureAwait(false))
        {
            return DiscordChatPostResult.NotBridged;
        }

        return DiscordChatPostResult.Sent;
    }
}
