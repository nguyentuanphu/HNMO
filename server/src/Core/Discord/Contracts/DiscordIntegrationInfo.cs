// <copyright file="DiscordIntegrationInfo.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.Discord;

/// <summary>
/// Client-facing Discord integration snapshot matching packet <c>C1 F5:03</c>.
/// </summary>
/// <param name="IsAccountLinked">Whether the player's account is linked to Discord.</param>
/// <param name="IsGuildChatBridged">Whether the player's guild chat is mirrored to Discord.</param>
/// <param name="IsAllianceChatBridged">Whether the player's alliance chat is mirrored to Discord.</param>
/// <param name="IsWorldChatBridged">Whether world chat is mirrored to Discord.</param>
/// <param name="InviteUrl">Configured Discord invite URL.</param>
/// <param name="RichPresenceApplicationId">Configured Rich Presence application ID.</param>
/// <param name="RichPresenceLargeImageKey">Configured Rich Presence large image key.</param>
/// <param name="RichPresenceSmallImageKey">Configured Rich Presence small image key.</param>
public sealed record DiscordIntegrationInfo(
    bool IsAccountLinked,
    bool IsGuildChatBridged,
    bool IsAllianceChatBridged,
    bool IsWorldChatBridged,
    string InviteUrl = "",
    string RichPresenceApplicationId = "",
    string RichPresenceLargeImageKey = "",
    string RichPresenceSmallImageKey = "");
