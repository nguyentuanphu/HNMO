// <copyright file="DiscordIntegrationInfo.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views;

/// <summary>What a client shows about Discord.</summary>
public sealed record DiscordIntegrationInfo
{
    /// <summary>Gets a value indicating whether the account is linked.</summary>
    public bool IsAccountLinked { get; init; }

    /// <summary>Gets the name of the linked user.</summary>
    public string LinkedUserName { get; init; } = string.Empty;

    /// <summary>Gets a value indicating whether the chat of the guild is mirrored.</summary>
    public bool IsGuildChatBridged { get; init; }

    /// <summary>Gets a value indicating whether the chat of the alliance is mirrored.</summary>
    public bool IsAllianceChatBridged { get; init; }

    /// <summary>Gets a value indicating whether the world chat is mirrored.</summary>
    public bool IsWorldChatBridged { get; init; }

    /// <summary>Gets the id with which the client shows in Discord what the user plays.</summary>
    public string RichPresenceApplicationId { get; init; } = string.Empty;

    /// <summary>Gets the name of the large picture for that.</summary>
    public string RichPresenceLargeImageKey { get; init; } = string.Empty;

    /// <summary>Gets the name of the small picture for that.</summary>
    public string RichPresenceSmallImageKey { get; init; } = string.Empty;

    /// <summary>Gets the address of the invitation.</summary>
    public string InviteUrl { get; init; } = string.Empty;
}
