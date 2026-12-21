// <copyright file="DiscordSettings.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.Discord;

using System.Text.Json.Serialization;

/// <summary>
/// Root configuration object bound to the <c>Discord</c> section of <c>appsettings.json</c>.
/// </summary>
public sealed class DiscordSettings
{
    /// <summary>Configuration section name.</summary>
    public const string SectionName = "Discord";

    /// <summary>Gets or sets category webhook URLs used when the bot is disabled, offline, or unmapped.</summary>
    public Dictionary<DiscordChannelCategory, string> Webhooks { get; set; } = [];

    /// <summary>Gets or sets the two-letter language code (<c>en</c> or <c>vi</c>).</summary>
    public string Language { get; set; } = "en";

    /// <summary>Gets or sets categories suppressed across both bot and webhook delivery.</summary>
    public List<DiscordChannelCategory> DisabledNotifications { get; set; } = [];

    /// <summary>Gets or sets game server IDs permitted to publish mini-game and invasion events (empty = all).</summary>
    public List<byte> EventAnnouncingServerIds { get; set; } = [];

    /// <summary>Gets or sets the per-channel notification embed queue capacity (clamped to at least 1).</summary>
    public int MaximumQueuedMessages { get; set; } = 100;

    /// <summary>
    /// Gets or sets whether to use the Discord bot.
    /// <see langword="null"/> or <see langword="true"/> enables the bot when <see cref="DiscordBotSettings.Token"/> is set;
    /// <see langword="false"/> forces webhook-only mode.
    /// </summary>
    public bool? UseBot { get; set; }

    /// <summary>Gets or sets nested Discord bot settings.</summary>
    public DiscordBotSettings Bot { get; set; } = new();

    /// <summary>Gets a value indicating whether any bot or webhook notification delivery is configured.</summary>
    [JsonIgnore]
    public bool IsNotificationEnabled =>
        (this.UseBot != false && this.Bot.IsEnabled)
        || this.Webhooks.Values.Any(static value => !string.IsNullOrWhiteSpace(value));

    /// <summary>Returns <see cref="MaximumQueuedMessages"/> clamped to at least 1.</summary>
    /// <returns>The effective queue capacity.</returns>
    public int GetEffectiveMaximumQueuedMessages() => Math.Max(this.MaximumQueuedMessages, 1);
}

/// <summary>
/// Configuration for the Discord bot client, guild routing, layout, and scheduled events.
/// </summary>
public sealed class DiscordBotSettings
{
    /// <summary>Default interval between periodic status and maintenance updates.</summary>
    public static readonly TimeSpan DefaultStatusUpdateInterval = TimeSpan.FromMinutes(1);

    /// <summary>Gets or sets the bot authentication token (secret; never logged or echoed).</summary>
    public string? Token { get; set; }

    /// <summary>Gets or sets the routing guild snowflake ID (auto-selected only when the bot is in exactly 1 guild).</summary>
    public ulong? GuildId { get; set; }

    /// <summary>Gets or sets an explicit status channel snowflake ID overriding the layout <c>showsStatus</c> channel.</summary>
    public ulong? StatusChannelId { get; set; }

    /// <summary>Gets or sets explicit notification channel snowflake IDs overriding layout discovery.</summary>
    public Dictionary<DiscordChannelCategory, ulong> Channels { get; set; } = [];

    /// <summary>Gets or sets an optional path to a custom server layout JSON file.</summary>
    public string? LayoutFile { get; set; }

    /// <summary>Gets or sets a value indicating whether Castle Siege external scheduled events are synced.</summary>
    public bool CreateScheduledEvents { get; set; }

    /// <summary>Gets or sets the status update loop interval (values &lt;= 0 fall back to 1 minute).</summary>
    public TimeSpan StatusUpdateInterval { get; set; } = DefaultStatusUpdateInterval;

    /// <summary>Gets or sets nested chat bridge settings.</summary>
    public DiscordChatBridgeSettings ChatBridge { get; set; } = new();

    /// <summary>Gets a value indicating whether a non-whitespace bot token is configured.</summary>
    [JsonIgnore]
    public bool IsEnabled => !string.IsNullOrWhiteSpace(this.Token);

    /// <summary>Returns <see cref="StatusUpdateInterval"/>, falling back to 1 minute if zero or negative.</summary>
    /// <returns>The effective interval.</returns>
    public TimeSpan GetEffectiveStatusUpdateInterval() =>
        this.StatusUpdateInterval <= TimeSpan.Zero ? DefaultStatusUpdateInterval : this.StatusUpdateInterval;
}

/// <summary>
/// Configuration for bidirectional guild, alliance, and world chat bridging.
/// </summary>
public sealed class DiscordChatBridgeSettings
{
    /// <summary>Gets or sets which binding kinds are permitted.</summary>
    public DiscordGuildChatBindingMode BindingMode { get; set; } = DiscordGuildChatBindingMode.Both;

    /// <summary>Gets or sets the guild-owned Discord server IDs permitted to bind (empty = all).</summary>
    public List<ulong> AllowedDiscordServerIds { get; set; } = [];

    /// <summary>Gets or sets a value indicating whether hosted guild channels are created automatically.</summary>
    public bool AutoCreateHostedChannels { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether raw channel messages are bridged (requires MessageContent intent).</summary>
    public bool ReadMessages { get; set; }

    /// <summary>Gets or sets the maximum sanitized Discord-to-game message length.</summary>
    public int MaximumMessageLength { get; set; } = 100;

    /// <summary>Gets or sets the per-user sliding-window rate limit (clamped to at least 1).</summary>
    public int MaximumMessagesPerMinute { get; set; } = 10;

    /// <summary>Returns <see cref="MaximumMessagesPerMinute"/> clamped to at least 1.</summary>
    /// <returns>The effective per-minute cap.</returns>
    public int GetEffectiveMaximumMessagesPerMinute() => Math.Max(this.MaximumMessagesPerMinute, 1);
}
