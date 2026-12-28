// <copyright file="DiscordChatBindingInfo.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Discord;

using HNMO.DataModel.Entities;

/// <summary>Summary of an active Discord guild/alliance chat bridge binding (§2.2).</summary>
public sealed record DiscordChatBindingInfo(
    Guid Id,
    Guid GuildId,
    string GuildName,
    GuildChatScope Scope,
    ulong DiscordServerId,
    ulong DiscordChannelId,
    bool IsHosted);
