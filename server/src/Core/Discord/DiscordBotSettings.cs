// <copyright file="DiscordBotSettings.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Discord;

using System.Text.Json.Serialization;

/// <summary>Nested Discord bot configuration (§2.1).</summary>
public sealed class DiscordBotSettings
{
    private TimeSpan _statusUpdateInterval = TimeSpan.FromMinutes(1);

    /// <summary>Gets or sets the Discord bot token.</summary>
    public string? Token { get; set; }

    /// <summary>Gets a value indicating whether a non-whitespace bot token is configured.</summary>
    [JsonIgnore]
    public bool IsEnabled => !string.IsNullOrWhiteSpace(this.Token);

    /// <summary>Gets or sets the routing Discord guild ID.</summary>
    public ulong? GuildId { get; set; }

    /// <summary>Gets or sets the explicit status channel override.</summary>
    public ulong? StatusChannelId { get; set; }

    /// <summary>Gets or sets explicit per-category channel overrides.</summary>
    public Dictionary<DiscordChannelCategory, ulong> Channels { get; set; } = new();

    /// <summary>Gets or sets the optional custom layout JSON path.</summary>
    public string? LayoutFile { get; set; }

    /// <summary>Gets or sets a value indicating whether Castle Siege scheduled events are synced.</summary>
    public bool CreateScheduledEvents { get; set; }

    /// <summary>Gets or sets the periodic status update interval (values &lt;= 0 fall back to 1 minute).</summary>
    public TimeSpan StatusUpdateInterval
    {
        get => this._statusUpdateInterval > TimeSpan.Zero ? this._statusUpdateInterval : TimeSpan.FromMinutes(1);
        set => this._statusUpdateInterval = value > TimeSpan.Zero ? value : TimeSpan.FromMinutes(1);
    }

    /// <summary>Gets or sets the nested chat bridge settings.</summary>
    public DiscordChatBridgeSettings ChatBridge { get; set; } = new();
}
