// <copyright file="DiscordSettings.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Discord;

using System.Text.Json.Serialization;

/// <summary>Root configuration bound to <c>appsettings</c> section <c>Discord</c> (§2.1).</summary>
public sealed class DiscordSettings
{
    private int _maximumQueuedMessages = 100;

    /// <summary>Gets or sets the per-category webhook URLs.</summary>
    public Dictionary<DiscordChannelCategory, string> Webhooks { get; set; } = new();

    /// <summary>Gets or sets the two-letter ISO language (<c>"en"</c> or <c>"vi"</c>).</summary>
    public string Language { get; set; } = "en";

    /// <summary>Gets or sets the disabled notification categories.</summary>
    public List<DiscordChannelCategory> DisabledNotifications { get; set; } = [];

    /// <summary>Gets or sets the sub-server IDs allowed to announce mini-game and invasion events.</summary>
    public List<byte> EventAnnouncingServerIds { get; set; } = [];

    /// <summary>Gets or sets the per-channel embed queue capacity (clamped to >= 1).</summary>
    public int MaximumQueuedMessages
    {
        get => this._maximumQueuedMessages;
        set => this._maximumQueuedMessages = Math.Max(value, 1);
    }

    /// <summary>Gets or sets whether the bot is used (<c>null</c> auto-enables when <see cref="DiscordBotSettings.Token"/> is set).</summary>
    public bool? UseBot { get; set; }

    /// <summary>Gets or sets the nested bot configuration.</summary>
    public DiscordBotSettings Bot { get; set; } = new();

    /// <summary>Gets a value indicating whether any notification transport is enabled.</summary>
    [JsonIgnore]
    public bool IsNotificationEnabled
        => (this.UseBot != false && this.Bot.IsEnabled)
           || this.Webhooks.Values.Any(static v => !string.IsNullOrWhiteSpace(v));
}
