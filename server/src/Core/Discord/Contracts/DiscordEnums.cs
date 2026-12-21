// <copyright file="DiscordEnums.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.Discord;

/// <summary>
/// Categories used to route game notifications to Discord channels or webhooks.
/// </summary>
public enum DiscordChannelCategory
{
    /// <summary>Mini-game, invasion, and world boss notifications.</summary>
    Events = 0,

    /// <summary>Castle Siege state notifications.</summary>
    CastleSiege = 1,

    /// <summary>Rare item drops, boss kills, level milestones, and community highlights.</summary>
    WorldNews = 2,

    /// <summary>Global administrator notices.</summary>
    Notices = 3,

    /// <summary>Game master command audit alerts.</summary>
    StaffAlerts = 4,
}

/// <summary>
/// Fatal problem state preventing the Discord bot from operating.
/// </summary>
public enum DiscordBotProblem
{
    /// <summary>No fatal problem detected.</summary>
    None = 0,

    /// <summary>The configured bot token was rejected by Discord (HTTP 401 or close code 4004).</summary>
    TokenRejected = 1,

    /// <summary>A required privileged gateway intent is not enabled (close code 4014).</summary>
    IntentNotEnabled = 2,

    /// <summary>Startup failed for another reason.</summary>
    StartFailed = 3,
}

/// <summary>
/// Assignability of a configured role relative to the bot's highest role.
/// </summary>
public enum DiscordRoleState
{
    /// <summary>The bot can assign and remove the role.</summary>
    Assignable = 0,

    /// <summary>The role does not exist on the Discord server.</summary>
    Missing = 1,

    /// <summary>The role is at or above the bot's highest role.</summary>
    AboveBot = 2,
}

/// <summary>
/// Outcome returned when sending an admin panel test notification.
/// </summary>
public enum DiscordTestOutcome
{
    /// <summary>Delivered through the Discord bot.</summary>
    SentByBot = 0,

    /// <summary>Delivered through the configured category webhook.</summary>
    SentByWebhook = 1,

    /// <summary>Neither a bot channel nor a webhook is configured for the category.</summary>
    NoChannel = 2,

    /// <summary>The resolved bot channel is unavailable.</summary>
    ChannelUnavailable = 3,

    /// <summary>The bot lacks permissions to send to the resolved channel.</summary>
    MissingPermissions = 4,

    /// <summary>The webhook returned HTTP 401, 403, or 404, or failed URL validation.</summary>
    WebhookInvalid = 5,

    /// <summary>Delivery failed due to a network error, timeout, or other HTTP status.</summary>
    Failed = 6,
}

/// <summary>
/// Controls which Discord servers may bind guild or alliance chats.
/// </summary>
public enum DiscordGuildChatBindingMode
{
    /// <summary>Allows both hosted channels on the game's Discord server and guild-owned servers.</summary>
    Both = 0,

    /// <summary>Allows only hosted channels on the game's Discord server.</summary>
    HostedOnly = 1,

    /// <summary>Allows only channels on guild-owned Discord servers.</summary>
    GuildOwnedOnly = 2,
}

/// <summary>
/// Result of binding, creating, or unbinding a guild or alliance chat channel.
/// </summary>
public enum DiscordChatBindResult
{
    /// <summary>The binding operation succeeded.</summary>
    Success = 0,

    /// <summary>The configured binding mode disallows this kind of binding.</summary>
    ModeNotAllowed = 1,

    /// <summary>The Discord server is not in the configured allowlist.</summary>
    ServerNotAllowed = 2,

    /// <summary>The caller's Discord user is not linked to a game account.</summary>
    NotLinked = 3,

    /// <summary>The caller's selected character is not the guild master.</summary>
    NotGuildMaster = 4,

    /// <summary>The caller's guild is not the master of a multi-guild alliance.</summary>
    NotAllianceMaster = 5,

    /// <summary>The Discord channel is already bound to another guild or alliance.</summary>
    ChannelInUse = 6,

    /// <summary>The Discord channel is not currently bound.</summary>
    NotBound = 7,

    /// <summary>The guild or alliance is already bound to another channel.</summary>
    AlreadyBound = 8,
}

/// <summary>
/// Result of processing a Discord-to-game chat message.
/// </summary>
public enum DiscordChatPostResult
{
    /// <summary>The message was forwarded to the game server.</summary>
    Sent = 0,

    /// <summary>The channel is not bound to any game chat.</summary>
    NotBridged = 1,

    /// <summary>The Discord user is not linked to a game account.</summary>
    NotLinked = 2,

    /// <summary>No owned character is selected on the account link.</summary>
    NoCharacter = 3,

    /// <summary>The selected character does not belong to the bound guild or alliance.</summary>
    NotMember = 4,

    /// <summary>The linked account is currently chat-banned.</summary>
    ChatBanned = 5,

    /// <summary>The user exceeded the chat bridge flood guard limit.</summary>
    TooFast = 6,

    /// <summary>An external chat message filter plugin rejected the message.</summary>
    Filtered = 7,

    /// <summary>The sanitized message was empty.</summary>
    Empty = 8,
}

/// <summary>
/// Channel permission flags used during layout provisioning.
/// </summary>
[Flags]
public enum DiscordChannelAccess
{
    /// <summary>No permissions specified.</summary>
    None = 0,

    /// <summary>View the channel.</summary>
    View = 1,

    /// <summary>Send messages in the channel.</summary>
    Send = 2,
}

/// <summary>
/// Result of requesting a one-time Discord account link code.
/// </summary>
public enum DiscordLinkCodeResult
{
    /// <summary>A new one-time code was created.</summary>
    Created = 0,

    /// <summary>Linking is currently unavailable.</summary>
    NotAvailable = 1,

    /// <summary>The player must wait for the 30-second cooldown before requesting another code.</summary>
    TooSoon = 2,
}

/// <summary>
/// Identifies the origin of an external chat message packet.
/// </summary>
public enum ExternalChatSource : byte
{
    /// <summary>Message originated from Discord.</summary>
    Discord = 0,
}

/// <summary>
/// Scope of an external chat message packet.
/// </summary>
public enum ExternalChatScope : byte
{
    /// <summary>Guild chat.</summary>
    Guild = 0,

    /// <summary>Alliance chat.</summary>
    Alliance = 1,

    /// <summary>World chat.</summary>
    World = 2,
}
