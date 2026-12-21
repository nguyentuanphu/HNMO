// <copyright file="DiscordPlugInContracts.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.Discord;

using System.ComponentModel;
using System.Runtime.InteropServices;
using HNMO.Interfaces;
using HNMO.PlugIns;

/// <summary>
/// Database configuration for <see cref="DiscordIntegrationFeaturePlugIn"/>.
/// </summary>
public sealed class DiscordIntegrationConfiguration
{
    /// <summary>Gets or sets the public Discord invite URL displayed to clients.</summary>
    public string InviteUrl { get; set; } = string.Empty;

    /// <summary>Gets or sets the Discord application ID used for Rich Presence.</summary>
    public string RichPresenceApplicationId { get; set; } = string.Empty;

    /// <summary>Gets or sets the Rich Presence large image asset key.</summary>
    public string RichPresenceLargeImageKey { get; set; } = string.Empty;

    /// <summary>Gets or sets the Rich Presence small image asset key.</summary>
    public string RichPresenceSmallImageKey { get; set; } = string.Empty;
}

/// <summary>
/// Feature plug-in enabling Discord integration metadata for game clients.
/// </summary>
[Guid("26096524-5D7E-4D13-925C-04AAC0340B70")]
[PlugIn]
public sealed class DiscordIntegrationFeaturePlugIn : ISupportCustomConfiguration<DiscordIntegrationConfiguration>
{
    /// <summary>Gets the stable plug-in GUID.</summary>
    public static Guid Id { get; } = new("26096524-5D7E-4D13-925C-04AAC0340B70");

    /// <inheritdoc />
    public DiscordIntegrationConfiguration? Configuration { get; set; } = new();
}

/// <summary>
/// Database configuration shape for <c>GameEventPublisherPlugIn</c> (<c>B951E351-B258-49E7-9783-9C4B8ADC7B19</c>).
/// </summary>
public sealed class GameEventPublisherConfiguration
{
    /// <summary>Gets the stable GUID of the event publisher plug-in.</summary>
    public static Guid PlugInId { get; } = new("B951E351-B258-49E7-9783-9C4B8ADC7B19");

    /// <summary>Gets or sets a value indicating whether mini-game events are published.</summary>
    public bool PublishMiniGameEvents { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether invasion events are published.</summary>
    public bool PublishInvasionEvents { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether Castle Siege events are published.</summary>
    public bool PublishCastleSiegeEvents { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether global notices are published.</summary>
    public bool PublishGlobalNotices { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether excellent item drops are published.</summary>
    public bool PublishExcellentItemDrops { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether ancient item drops are published.</summary>
    public bool PublishAncientItemDrops { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether boss kills are published.</summary>
    public bool PublishBossKills { get; set; } = true;

    /// <summary>Gets or sets the configured boss monster numbers.</summary>
    public short[] BossMonsterNumbers { get; set; } = [];

    /// <summary>Gets or sets a value indicating whether level milestones are published.</summary>
    public bool PublishLevelMilestones { get; set; } = true;

    /// <summary>Gets or sets the regular level milestones.</summary>
    public int[] LevelMilestones { get; set; } = [400];

    /// <summary>Gets or sets the master level milestones.</summary>
    public int[] MasterLevelMilestones { get; set; } = [];

    /// <summary>Gets or sets a value indicating whether guild, alliance, and world chat messages are published.</summary>
    public bool PublishChatMessages { get; set; }
}

/// <summary>
/// Maps notification categories to <see cref="GameEventPublisherConfiguration"/> switch names for the admin panel.
/// </summary>
public static class DiscordPublisherOptions
{
    /// <summary>
    /// Returns the publisher configuration boolean flag names corresponding to <paramref name="category"/>.
    /// </summary>
    /// <param name="category">The Discord channel category.</param>
    /// <returns>The matching switch names.</returns>
    public static IReadOnlyList<string> GetSwitchNames(DiscordChannelCategory category) => category switch
    {
        DiscordChannelCategory.Events => [nameof(GameEventPublisherConfiguration.PublishMiniGameEvents), nameof(GameEventPublisherConfiguration.PublishInvasionEvents)],
        DiscordChannelCategory.CastleSiege => [nameof(GameEventPublisherConfiguration.PublishCastleSiegeEvents)],
        DiscordChannelCategory.Notices => [nameof(GameEventPublisherConfiguration.PublishGlobalNotices)],
        DiscordChannelCategory.WorldNews =>
        [
            nameof(GameEventPublisherConfiguration.PublishExcellentItemDrops),
            nameof(GameEventPublisherConfiguration.PublishAncientItemDrops),
            nameof(GameEventPublisherConfiguration.PublishBossKills),
            nameof(GameEventPublisherConfiguration.PublishLevelMilestones),
        ],
        DiscordChannelCategory.StaffAlerts => [],
        _ => [],
    };
}

/// <summary>
/// Contract GUID registry for companion Discord plug-ins outside this standalone library.
/// </summary>
public static class DiscordPlugInIds
{
    /// <summary>GUID of <c>DiscordIntegrationFeaturePlugIn</c>.</summary>
    public static Guid IntegrationFeature { get; } = new("26096524-5D7E-4D13-925C-04AAC0340B70");

    /// <summary>GUID of <c>GameEventPublisherPlugIn</c>.</summary>
    public static Guid GameEventPublisher { get; } = new("B951E351-B258-49E7-9783-9C4B8ADC7B19");

    /// <summary>GUID of <c>DiscordChatCommandPlugIn</c>.</summary>
    public static Guid ChatCommand { get; } = new("6694D50F-49B1-481D-8F65-B0D7DCCA77C3");

    /// <summary>GUID of <c>GuildChatBridgeNoticePlugIn</c>.</summary>
    public static Guid GuildChatBridgeNotice { get; } = new("7FE145F7-54D4-4295-A43A-E4A812EF5F29");

    /// <summary>GUID of <c>DiscordIntegrationViewPlugIn</c>.</summary>
    public static Guid View { get; } = new("D1CFC066-B31F-4FE9-8435-4AE4AEB92B5A");

    /// <summary>GUID of <c>DiscordIntegrationInfoRequestHandlerPlugIn</c> (C1 F5:02).</summary>
    public static Guid InfoRequestHandler { get; } = new("956C19CC-95CD-4EC0-8E38-63D62B47B127");

    /// <summary>GUID of <c>DiscordLinkCodeRequestHandlerPlugIn</c> (C1 F5:04).</summary>
    public static Guid LinkCodeRequestHandler { get; } = new("5D383E4B-82FC-448A-8AAB-B38682150657");

    /// <summary>GUID of <c>DiscordUnlinkRequestHandlerPlugIn</c> (C1 F5:06).</summary>
    public static Guid UnlinkRequestHandler { get; } = new("AE310CAA-1876-453A-B3B4-58137915CF50");

    /// <summary>GUID of neighbor <c>CommunityPlugIn</c> (out of scope).</summary>
    public static Guid CommunityNeighbor { get; } = new("8C2F4A71-6D3E-4B95-A1C8-5E7D2F9B0A36");

    /// <summary>GUID of neighbor <c>WorldBossesPlugIn</c> (out of scope).</summary>
    public static Guid WorldBossesNeighbor { get; } = new("D2C7A915-48E3-4B6F-9A1D-7E0B5C3F8A64");
}

/// <summary>
/// View plug-in contract for sending Discord integration packets to clients supporting 106.3+.
/// </summary>
public interface IDiscordIntegrationViewPlugIn
{
    /// <summary>Sends <c>C1 F5:03</c> <see cref="DiscordIntegrationInfo"/> to the client.</summary>
    /// <param name="info">The integration state snapshot.</param>
    ValueTask ShowDiscordIntegrationInfoAsync(DiscordIntegrationInfo info);

    /// <summary>Sends <c>C1 F5:05</c> <c>DiscordLinkCode</c> to the client.</summary>
    /// <param name="result">The code generation result.</param>
    /// <param name="linkCode">The generated code, if created.</param>
    /// <param name="validMinutes">Validity window in minutes (10).</param>
    ValueTask ShowDiscordLinkCodeAsync(DiscordLinkCodeResult result, string? linkCode, byte validMinutes);

    /// <summary>Sends <c>C2 F5:07</c> <c>ExternalChatMessage</c> to the client.</summary>
    /// <param name="source">The message source.</param>
    /// <param name="scope">The chat scope.</param>
    /// <param name="senderName">The sender name.</param>
    /// <param name="message">The message text.</param>
    ValueTask ShowExternalChatMessageAsync(ExternalChatSource source, ExternalChatScope scope, string senderName, string message);
}

/// <summary>
/// Filter plug-in contract invoked before forwarding an external chat message into the game.
/// Matches the stable GUID of <c>HNMO.GameLogic.PlugIns.IExternalChatMessageReceivedPlugIn</c>.
/// </summary>
[Guid("CC5DC7AF-9896-40DB-8BBA-1FAA935521AB")]
public interface IExternalChatMessageReceivedPlugIn
{
    /// <summary>Called when a chat message arrives from outside the game.</summary>
    /// <param name="senderName">The sender character name.</param>
    /// <param name="message">The sanitized message.</param>
    /// <param name="channel">The target game chat channel.</param>
    /// <param name="cancelEventArgs">Set <see cref="CancelEventArgs.Cancel"/> to reject the message.</param>
    void ExternalChatMessageReceived(string senderName, string message, GameChatChannel channel, CancelEventArgs cancelEventArgs);
}
