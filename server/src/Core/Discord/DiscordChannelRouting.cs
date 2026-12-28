// <copyright file="DiscordChannelRouting.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Discord;

using HNMO.Discord.Provisioning;

/// <summary>Channel routing snapshot and delivery-route resolution (§5.1).</summary>
public sealed class DiscordChannelRouting
{
    private readonly Dictionary<DiscordChannelCategory, ulong> _categoryChannels;

    private DiscordChannelRouting(
        Dictionary<DiscordChannelCategory, ulong> categoryChannels,
        ulong? statusChannelId,
        ulong? worldChatChannelId)
    {
        this._categoryChannels = categoryChannels;
        this.StatusChannelId = statusChannelId;
        this.WorldChatChannelId = worldChatChannelId;
    }

    /// <summary>Gets the resolved status channel ID, if any.</summary>
    public ulong? StatusChannelId { get; }

    /// <summary>Gets the resolved world chat channel ID, if any.</summary>
    public ulong? WorldChatChannelId { get; }

    /// <summary>Builds a routing snapshot from layout discoveries and <paramref name="settings"/> (§5.1).</summary>
    /// <param name="layout">The server layout.</param>
    /// <param name="discoveredLayoutChannelIds">Discovered channel IDs keyed by layout channel key.</param>
    /// <param name="settings">The bot settings.</param>
    /// <returns>The routing snapshot.</returns>
    public static DiscordChannelRouting Build(
        DiscordServerLayout layout,
        IReadOnlyDictionary<string, ulong> discoveredLayoutChannelIds,
        DiscordBotSettings settings)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(discoveredLayoutChannelIds);
        ArgumentNullException.ThrowIfNull(settings);

        var channels = new Dictionary<DiscordChannelCategory, ulong>();
        ulong? discoveredStatus = null;
        ulong? worldChat = null;

        foreach (var category in layout.Categories)
        {
            foreach (var channel in category.Channels)
            {
                if (!discoveredLayoutChannelIds.TryGetValue(channel.Key, out var channelId))
                {
                    continue;
                }

                foreach (var notificationCategory in channel.Notifications)
                {
                    channels.TryAdd(notificationCategory, channelId);
                }

                if (channel.ShowsStatus && discoveredStatus is null)
                {
                    discoveredStatus = channelId;
                }

                if (channel.IsWorldChat && worldChat is null)
                {
                    worldChat = channelId;
                }
            }
        }

        foreach (var (category, overrideChannelId) in settings.Channels)
        {
            channels[category] = overrideChannelId;
        }

        return new DiscordChannelRouting(
            channels,
            settings.StatusChannelId ?? discoveredStatus,
            worldChat);
    }

    /// <summary>Resolves the delivery route for <paramref name="category"/> (§5.1).</summary>
    /// <param name="settings">The Discord settings.</param>
    /// <param name="routing">The active bot channel routing (if any).</param>
    /// <param name="isBotReady">Whether the bot is enabled and ready/started.</param>
    /// <param name="category">The notification category.</param>
    /// <returns>A tuple of (<c>ChannelId</c>, <c>WebhookUrl</c>).</returns>
    public static (ulong? ChannelId, string? WebhookUrl) ResolveDeliveryRoute(
        DiscordSettings settings,
        DiscordChannelRouting? routing,
        bool isBotReady,
        DiscordChannelCategory category)
    {
        ArgumentNullException.ThrowIfNull(settings);

        if (settings.DisabledNotifications.Contains(category))
        {
            return (null, null);
        }

        if (settings.UseBot != false && isBotReady && routing?.GetChannelId(category) is { } channelId)
        {
            return (channelId, null);
        }

        if (settings.Webhooks.TryGetValue(category, out var webhook) && !string.IsNullOrWhiteSpace(webhook))
        {
            return (null, webhook);
        }

        return (null, null);
    }

    /// <summary>Gets the resolved channel ID for <paramref name="category"/>, if any.</summary>
    /// <param name="category">The notification category.</param>
    /// <returns>The channel ID or <c>null</c>.</returns>
    public ulong? GetChannelId(DiscordChannelCategory category)
        => this._categoryChannels.TryGetValue(category, out var id) ? id : null;
}
