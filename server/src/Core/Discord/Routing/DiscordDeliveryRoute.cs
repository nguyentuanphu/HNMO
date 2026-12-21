// <copyright file="DiscordDeliveryRoute.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.Discord;

using HNMO.Interfaces;

/// <summary>
/// Resolves whether a notification category is suppressed, sent through a bot channel, or sent through a webhook.
/// </summary>
/// <param name="ChannelId">Target bot channel snowflake ID, if routed via bot.</param>
/// <param name="WebhookUrl">Target webhook URL, if routed via webhook.</param>
public readonly record struct DiscordDeliveryRoute(ulong? ChannelId, string? WebhookUrl)
{
    /// <summary>
    /// Computes the delivery route according to spec §5.1.
    /// </summary>
    /// <param name="settings">Active Discord settings.</param>
    /// <param name="category">Notification category.</param>
    /// <param name="bot">Optional bot instance (checked for <see cref="ServerState.Started"/> when implementing <see cref="IManageableServer"/>).</param>
    /// <param name="resolveBotChannelId">Delegate resolving the bot channel ID for <paramref name="category"/>.</param>
    /// <returns>The resolved route (both fields <see langword="null"/> when suppressed or unconfigured).</returns>
    public static DiscordDeliveryRoute Resolve(
        DiscordSettings settings,
        DiscordChannelCategory category,
        object? bot,
        Func<DiscordChannelCategory, ulong?> resolveBotChannelId)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(resolveBotChannelId);

        if (settings.DisabledNotifications.Contains(category))
        {
            return default;
        }

        if (settings.UseBot != false && bot is not null)
        {
            var isBotUnavailable = bot is IManageableServer manageable && manageable.ServerState != ServerState.Started;
            if (!isBotUnavailable && resolveBotChannelId(category) is { } channelId)
            {
                return new DiscordDeliveryRoute(channelId, null);
            }
        }

        if (settings.Webhooks.TryGetValue(category, out var webhookUrl) && !string.IsNullOrWhiteSpace(webhookUrl))
        {
            return new DiscordDeliveryRoute(null, webhookUrl);
        }

        return default;
    }
}
