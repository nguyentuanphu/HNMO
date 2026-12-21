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

    private Dictionary<DiscordChannelCategory, string> _webhooks = [];
    private string _language = "en";
    private List<DiscordChannelCategory> _disabledNotifications = [];
    private List<byte> _eventAnnouncingServerIds = [];
    private int _maximumQueuedMessages = 100;
    private bool? _useBot;
    private DiscordBotSettings _bot = new();

    /// <summary>Gets or sets category webhook URLs used when the bot is disabled, offline, or unmapped.</summary>
    public Dictionary<DiscordChannelCategory, string> Webhooks
    {
        get => this._webhooks;
        set => this._webhooks = value;
    }

    /// <summary>Gets or sets the two-letter language code (<c>en</c> or <c>vi</c>).</summary>
    public string Language
    {
        get => this._language;
        set => this._language = value;
    }

    /// <summary>Gets or sets categories suppressed across both bot and webhook delivery.</summary>
    public List<DiscordChannelCategory> DisabledNotifications
    {
        get => this._disabledNotifications;
        set => this._disabledNotifications = value;
    }

    /// <summary>Gets or sets game server IDs permitted to publish mini-game and invasion events (empty = all).</summary>
    public List<byte> EventAnnouncingServerIds
    {
        get => this._eventAnnouncingServerIds;
        set => this._eventAnnouncingServerIds = value;
    }

    /// <summary>Gets or sets the per-channel notification embed queue capacity (clamped to at least 1).</summary>
    public int MaximumQueuedMessages
    {
        get => this._maximumQueuedMessages;
        set => this._maximumQueuedMessages = value;
    }

    /// <summary>
    /// Gets or sets whether to use the Discord bot.
    /// <see langword="null"/> or <see langword="true"/> enables the bot when <see cref="DiscordBotSettings.Token"/> is set;
    /// <see langword="false"/> forces webhook-only mode.
    /// </summary>
    public bool? UseBot
    {
        get => this._useBot;
        set => this._useBot = value;
    }

    /// <summary>Gets or sets nested Discord bot settings.</summary>
    public DiscordBotSettings Bot
    {
        get => this._bot;
        set => this._bot = value;
    }

    /// <summary>Gets a value indicating whether any bot or webhook notification delivery is configured.</summary>
    [JsonIgnore]
    public bool IsNotificationEnabled =>
        (this._useBot != false && this._bot.IsEnabled)
        || this._webhooks.Values.Any(static entry => !string.IsNullOrWhiteSpace(entry));

    /// <summary>Returns <see cref="MaximumQueuedMessages"/> clamped to at least 1.</summary>
    /// <returns>The effective queue capacity.</returns>
    public int GetEffectiveMaximumQueuedMessages() => Math.Max(this._maximumQueuedMessages, 1);
}

/// <summary>
/// Configuration for the Discord bot client, guild routing, layout, and scheduled events.
/// </summary>
public sealed class DiscordBotSettings
{
    /// <summary>Default interval between periodic status and maintenance updates.</summary>
    public static readonly TimeSpan DefaultStatusUpdateInterval = TimeSpan.FromMinutes(1);

    private string? _token;
    private ulong? _guildId;
    private ulong? _statusChannelId;
    private Dictionary<DiscordChannelCategory, ulong> _channels = [];
    private string? _layoutFile;
    private bool _createScheduledEvents;
    private TimeSpan _statusUpdateInterval = DefaultStatusUpdateInterval;
    private DiscordChatBridgeSettings _chatBridge = new();

    /// <summary>Gets or sets the bot authentication token (secret; never logged or echoed).</summary>
    public string? Token
    {
        get => this._token;
        set => this._token = value;
    }

    /// <summary>Gets or sets the routing guild snowflake ID (auto-selected only when the bot is in exactly 1 guild).</summary>
    public ulong? GuildId
    {
        get => this._guildId;
        set => this._guildId = value;
    }

    /// <summary>Gets or sets an explicit status channel snowflake ID overriding the layout <c>showsStatus</c> channel.</summary>
    public ulong? StatusChannelId
    {
        get => this._statusChannelId;
        set => this._statusChannelId = value;
    }

    /// <summary>Gets or sets explicit notification channel snowflake IDs overriding layout discovery.</summary>
    public Dictionary<DiscordChannelCategory, ulong> Channels
    {
        get => this._channels;
        set => this._channels = value;
    }

    /// <summary>Gets or sets an optional path to a custom server layout JSON file.</summary>
    public string? LayoutFile
    {
        get => this._layoutFile;
        set => this._layoutFile = value;
    }

    /// <summary>Gets or sets a value indicating whether Castle Siege external scheduled events are synced.</summary>
    public bool CreateScheduledEvents
    {
        get => this._createScheduledEvents;
        set => this._createScheduledEvents = value;
    }

    /// <summary>Gets or sets the status update loop interval (values &lt;= 0 fall back to 1 minute).</summary>
    public TimeSpan StatusUpdateInterval
    {
        get => this._statusUpdateInterval;
        set => this._statusUpdateInterval = value;
    }

    /// <summary>Gets or sets nested chat bridge settings.</summary>
    public DiscordChatBridgeSettings ChatBridge
    {
        get => this._chatBridge;
        set => this._chatBridge = value;
    }

    /// <summary>Gets a value indicating whether a non-whitespace bot token is configured.</summary>
    [JsonIgnore]
    public bool IsEnabled => !string.IsNullOrWhiteSpace(this._token);

    /// <summary>Returns <see cref="StatusUpdateInterval"/>, falling back to 1 minute if zero or negative.</summary>
    /// <returns>The effective interval.</returns>
    public TimeSpan GetEffectiveStatusUpdateInterval() =>
        this._statusUpdateInterval <= TimeSpan.Zero ? DefaultStatusUpdateInterval : this._statusUpdateInterval;
}

/// <summary>
/// Configuration for bidirectional guild, alliance, and world chat bridging.
/// </summary>
public sealed class DiscordChatBridgeSettings
{
    private DiscordGuildChatBindingMode _bindingMode = DiscordGuildChatBindingMode.Both;
    private List<ulong> _allowedDiscordServerIds = [];
    private bool _autoCreateHostedChannels = true;
    private bool _readMessages;
    private int _maximumMessageLength = 100;
    private int _maximumMessagesPerMinute = 10;

    /// <summary>Gets or sets which binding kinds are permitted.</summary>
    public DiscordGuildChatBindingMode BindingMode
    {
        get => this._bindingMode;
        set => this._bindingMode = value;
    }

    /// <summary>Gets or sets the guild-owned Discord server IDs permitted to bind (empty = all).</summary>
    public List<ulong> AllowedDiscordServerIds
    {
        get => this._allowedDiscordServerIds;
        set => this._allowedDiscordServerIds = value;
    }

    /// <summary>Gets or sets a value indicating whether hosted guild channels are created automatically.</summary>
    public bool AutoCreateHostedChannels
    {
        get => this._autoCreateHostedChannels;
        set => this._autoCreateHostedChannels = value;
    }

    /// <summary>Gets or sets a value indicating whether raw channel messages are bridged (requires MessageContent intent).</summary>
    public bool ReadMessages
    {
        get => this._readMessages;
        set => this._readMessages = value;
    }

    /// <summary>Gets or sets the maximum sanitized Discord-to-game message length.</summary>
    public int MaximumMessageLength
    {
        get => this._maximumMessageLength;
        set => this._maximumMessageLength = value;
    }

    /// <summary>Gets or sets the per-user sliding-window rate limit (clamped to at least 1).</summary>
    public int MaximumMessagesPerMinute
    {
        get => this._maximumMessagesPerMinute;
        set => this._maximumMessagesPerMinute = value;
    }

    /// <summary>Returns <see cref="MaximumMessagesPerMinute"/> clamped to at least 1.</summary>
    /// <returns>The effective per-minute cap.</returns>
    public int GetEffectiveMaximumMessagesPerMinute() => Math.Max(this._maximumMessagesPerMinute, 1);
}
