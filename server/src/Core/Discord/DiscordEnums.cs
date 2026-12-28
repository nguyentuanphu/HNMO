// <copyright file="DiscordEnums.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Discord;

/// <summary>Notification categories routed to Discord channels or webhooks (§3.1).</summary>
public enum DiscordChannelCategory
{
    /// <summary>Mini-games and invasions.</summary>
    Events = 0,

    /// <summary>Castle Siege state changes.</summary>
    CastleSiege = 1,

    /// <summary>Boss kills, rare drops, and level milestones.</summary>
    WorldNews = 2,

    /// <summary>Global in-game notices and GM announcements.</summary>
    Notices = 3,

    /// <summary>GM command audit alerts.</summary>
    StaffAlerts = 4,
}

/// <summary>Fatal or startup problem reported by <see cref="DiscordBot"/> (§3.1).</summary>
public enum DiscordBotProblem
{
    /// <summary>No problem.</summary>
    None = 0,

    /// <summary>HTTP 401 or Gateway close 4004.</summary>
    TokenRejected = 1,

    /// <summary>Gateway close 4014 (missing privileged intent).</summary>
    IntentNotEnabled = 2,

    /// <summary>Bot failed to start.</summary>
    StartFailed = 3,
}

/// <summary>Whether the bot can assign a Discord role (§3.1).</summary>
public enum DiscordRoleState
{
    /// <summary>At least one bot role is higher in the hierarchy.</summary>
    Assignable = 0,

    /// <summary>The role does not exist.</summary>
    Missing = 1,

    /// <summary>The role is above all bot roles.</summary>
    AboveBot = 2,
}

/// <summary>Outcome of <see cref="DiscordIntegration.SendTestMessageAsync"/> (§3.1).</summary>
public enum DiscordTestOutcome
{
    /// <summary>Sent via the Discord bot.</summary>
    SentByBot = 0,

    /// <summary>Sent via a category webhook.</summary>
    SentByWebhook = 1,

    /// <summary>No channel or webhook configured for the category.</summary>
    NoChannel = 2,

    /// <summary>Configured channel could not be resolved.</summary>
    ChannelUnavailable = 3,

    /// <summary>Bot lacks required channel permissions.</summary>
    MissingPermissions = 4,

    /// <summary>Webhook returned 401/403/404 or failed URL allowlist.</summary>
    WebhookInvalid = 5,

    /// <summary>Delivery failed.</summary>
    Failed = 6,
}

/// <summary>Allowed Discord guild-chat binding modes (§3.1).</summary>
public enum DiscordGuildChatBindingMode
{
    /// <summary>Allow both hosted channels and guild-owned channels.</summary>
    Both = 0,

    /// <summary>Allow only hosted channels on the routing guild.</summary>
    HostedOnly = 1,

    /// <summary>Allow only channels on player-owned Discord servers.</summary>
    GuildOwnedOnly = 2,
}

/// <summary>Result of binding or unbinding a Discord chat channel (§3.1).</summary>
public enum DiscordChatBindResult
{
    /// <summary>Succeeded.</summary>
    Success = 0,

    /// <summary>Rejected by <see cref="DiscordGuildChatBindingMode"/>.</summary>
    ModeNotAllowed = 1,

    /// <summary>Discord server not in allowlist.</summary>
    ServerNotAllowed = 2,

    /// <summary>Caller is not linked.</summary>
    NotLinked = 3,

    /// <summary>Caller's selected character is not a guild master.</summary>
    NotGuildMaster = 4,

    /// <summary>Caller's guild is not an alliance master with allies.</summary>
    NotAllianceMaster = 5,

    /// <summary>Channel is already bound to another guild or alliance.</summary>
    ChannelInUse = 6,

    /// <summary>Channel is not bound.</summary>
    NotBound = 7,

    /// <summary>Guild or alliance is already bound to another channel.</summary>
    AlreadyBound = 8,
}

/// <summary>Result of posting a Discord chat message into the game (§3.1).</summary>
public enum DiscordChatPostResult
{
    /// <summary>Delivered to the game.</summary>
    Sent = 0,

    /// <summary>Channel is not bridged.</summary>
    NotBridged = 1,

    /// <summary>Discord user is not linked.</summary>
    NotLinked = 2,

    /// <summary>Linked account has no valid owned character selected.</summary>
    NoCharacter = 3,

    /// <summary>Character is not a member of the bound guild/alliance.</summary>
    NotMember = 4,

    /// <summary>Account is chat-banned.</summary>
    ChatBanned = 5,

    /// <summary>Flood guard triggered.</summary>
    TooFast = 6,

    /// <summary>Cancelled by <see cref="HNMO.PlugIns.IExternalChatMessageReceivedPlugIn"/>.</summary>
    Filtered = 7,

    /// <summary>Converted message was empty.</summary>
    Empty = 8,
}

/// <summary>Channel permission flags for layout provisioning (§3.1).</summary>
[Flags]
public enum DiscordChannelAccess
{
    /// <summary>No access.</summary>
    None = 0,

    /// <summary>View channel.</summary>
    View = 1,

    /// <summary>Send messages.</summary>
    Send = 2,
}

/// <summary>Game chat channels mirrored by the Discord chat bridge (§3.1).</summary>
public enum GameChatChannel
{
    /// <summary>Guild chat.</summary>
    Guild = 0,

    /// <summary>Alliance chat.</summary>
    Alliance = 1,

    /// <summary>World chat.</summary>
    World = 2,
}
