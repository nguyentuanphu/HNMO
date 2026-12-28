// <copyright file="DiscordChatBridgeSettings.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Discord;

/// <summary>Nested chat bridge configuration (§2.1).</summary>
public sealed class DiscordChatBridgeSettings
{
    private int _maximumMessageLength = 100;
    private int _maximumMessagesPerMinute = 10;

    /// <summary>Gets or sets the guild chat binding mode.</summary>
    public DiscordGuildChatBindingMode BindingMode { get; set; } = DiscordGuildChatBindingMode.Both;

    /// <summary>Gets or sets allowed Discord guild IDs for guild-owned bindings (empty = all).</summary>
    public List<ulong> AllowedDiscordServerIds { get; set; } = [];

    /// <summary>Gets or sets a value indicating whether hosted guild channels are auto-created.</summary>
    public bool AutoCreateHostedChannels { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether passive channel reading is enabled.</summary>
    public bool ReadMessages { get; set; }

    /// <summary>Gets or sets the maximum converted inbound message length (clamped to >= 1).</summary>
    public int MaximumMessageLength
    {
        get => this._maximumMessageLength;
        set => this._maximumMessageLength = Math.Max(value, 1);
    }

    /// <summary>Gets or sets the per-user flood limit per 60 seconds (clamped to >= 1).</summary>
    public int MaximumMessagesPerMinute
    {
        get => this._maximumMessagesPerMinute;
        set => this._maximumMessagesPerMinute = Math.Max(value, 1);
    }
}
