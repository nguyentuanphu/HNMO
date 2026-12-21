// <copyright file="DiscordChannelRouting.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.Discord;

/// <summary>
/// Immutable routing snapshot mapping notification categories, status, and world chat to Discord channel snowflake IDs.
/// </summary>
public sealed class DiscordChannelRouting
{
    private readonly IReadOnlyDictionary<DiscordChannelCategory, ulong> _categoryChannels;

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordChannelRouting"/> class.
    /// </summary>
    /// <param name="categoryChannels">Resolved category-to-channel mappings.</param>
    /// <param name="statusChannelId">Resolved status channel ID, if any.</param>
    /// <param name="worldChatChannelId">Resolved world chat channel ID, if any.</param>
    public DiscordChannelRouting(
        IReadOnlyDictionary<DiscordChannelCategory, ulong> categoryChannels,
        ulong? statusChannelId,
        ulong? worldChatChannelId)
    {
        this._categoryChannels = categoryChannels;
        this.StatusChannelId = statusChannelId;
        this.WorldChatChannelId = worldChatChannelId;
    }

    /// <summary>Gets an empty routing table.</summary>
    public static DiscordChannelRouting Empty { get; } = new(new Dictionary<DiscordChannelCategory, ulong>(), null, null);

    /// <summary>Gets the resolved server-status channel snowflake ID.</summary>
    public ulong? StatusChannelId { get; }

    /// <summary>Gets the resolved world-chat channel snowflake ID.</summary>
    public ulong? WorldChatChannelId { get; }

    /// <summary>
    /// Builds a routing snapshot from layout definitions, discovered channel IDs, and explicit bot overrides.
    /// </summary>
    /// <param name="layout">The server layout definition.</param>
    /// <param name="discoveredChannelIds">Discovered channel IDs keyed by layout channel key.</param>
    /// <param name="settings">Bot settings containing optional overrides.</param>
    /// <returns>The resolved immutable routing snapshot.</returns>
    public static DiscordChannelRouting Build(
        DiscordServerLayout layout,
        IReadOnlyDictionary<string, ulong> discoveredChannelIds,
        DiscordBotSettings settings)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(discoveredChannelIds);
        ArgumentNullException.ThrowIfNull(settings);

        var categories = new Dictionary<DiscordChannelCategory, ulong>();
        ulong? discoveredStatusChannelId = null;
        ulong? worldChatChannelId = null;

        foreach (var category in layout.Categories)
        {
            foreach (var channel in category.Channels)
            {
                if (!discoveredChannelIds.TryGetValue(channel.Key, out var channelId))
                {
                    continue;
                }

                if (channel.Notifications is not null)
                {
                    foreach (var notificationCategory in channel.Notifications)
                    {
                        categories.TryAdd(notificationCategory, channelId);
                    }
                }

                if (channel.ShowsStatus && discoveredStatusChannelId is null)
                {
                    discoveredStatusChannelId = channelId;
                }

                if (channel.IsWorldChat && worldChatChannelId is null)
                {
                    worldChatChannelId = channelId;
                }
            }
        }

        foreach (var (category, channelId) in settings.Channels)
        {
            categories[category] = channelId;
        }

        var statusChannelId = settings.StatusChannelId ?? discoveredStatusChannelId;
        return new DiscordChannelRouting(categories, statusChannelId, worldChatChannelId);
    }

    /// <summary>
    /// Returns the mapped channel ID for <paramref name="category"/>, or <see langword="null"/> if unmapped.
    /// </summary>
    /// <param name="category">The notification category.</param>
    /// <returns>The snowflake channel ID, or <see langword="null"/>.</returns>
    public ulong? GetChannelId(DiscordChannelCategory category) =>
        this._categoryChannels.TryGetValue(category, out var channelId) ? channelId : null;
}
