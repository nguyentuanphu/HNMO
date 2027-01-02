// <copyright file="SpectatorPacketAllowlist.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer;

using System.Collections.Generic;

/// <summary>
/// Scope of a spectator stream evaluated by <see cref="SpectatorPacketAllowlist"/>.
/// </summary>
public enum SpectatorRoomScope
{
    /// <summary>Personal watch-live stream of a player's own character (allows <c>0x27</c> Mana).</summary>
    CharacterPrivate,

    /// <summary>Public live event room stream (drops <c>0x27</c> Mana and any private character state).</summary>
    EventPublic,
}

/// <summary>
/// Direction of a binary packet frame evaluated by <see cref="SpectatorPacketAllowlist"/>.
/// </summary>
public enum SpectatorPacketDirection
{
    /// <summary>Server-to-client frame (eligible if code is allowlisted).</summary>
    ServerToClient,

    /// <summary>Client-to-server frame (always blocked for read-only spectators).</summary>
    ClientToServer,
}

/// <summary>
/// Strict packet-code allowlist for the virtual <c>SpectatorWorldObserver</c> 3D watch-live stream.
/// Allows only world/map/appearance/movement/animation/HP-MP/drop-view/effect ServerToClient frames;
/// explicitly refuses inventory contents, warehouse, trade, shop, chat of other players, auth/login/token
/// packets, and every ClientToServer packet.
/// </summary>
public static class SpectatorPacketAllowlist
{
    /// <summary>
    /// Explicitly allowlisted ServerToClient primary packet codes (standard observer frames).
    /// </summary>
    private static readonly HashSet<byte> AllowedServerToClientCodes =
    [
        0x07, // MagicEffectStatus (effects seen on characters and monsters)
        0x0F, // WeatherStatusUpdate
        0x10, // ObjectWalked075 (Classic 0.75/0.97d walk)
        0x11, // ObjectHit / Damage animation & HP feedback
        0x12, // AddCharactersToScope
        0x13, // AddNpcsToScope / AddMonstersToScope
        0x14, // MapObjectOutOfScope
        0x15, // ObjectMoved / Walk / Run
        0x17, // ObjectGotKilled
        0x18, // ObjectAnimation
        0x19, // MagicEffect / SkillAnimation
        0x1C, // MapChanged / Teleport position
        0x1E, // AreaSkillAnimation
        0x1F, // AddSummonedMonsterToScope
        0x20, // AddItemsToScope (ground drops visible in world)
        0x21, // ItemOutOfScope (ground drop removed)
        0x25, // AppearanceChanged
        0x26, // Health/Shield update (subcodes 0xFE max and 0xFF current only; 0xFD blocked)
        0x27, // UpdateCurrentMana / MaxMana (self-observed target only)
        0x2F, // MoneyDroppedExtended (zen on the ground)
        0x45, // AddTransformationsToScope
        0x48, // ShowEffect (e.g. a level up seen by others)
        0x4A, // RageAttack
        0x4B, // RageAttackRange
        0xA8, // Attack of a Dark Raven
        0xBF, // Chain lightning (subcode 0x0A only)
        0xD4, // ObjectWalked (Season 6+)
        0xD7, // ObjectWalked (Korean/Thai instant-move/walk variant)
    ];

    /// <summary>Allowed subcodes for <c>0x26</c> (Health/Shield); excludes <c>0xFD</c> (ItemConsumptionFailed).</summary>
    private static readonly HashSet<byte> AllowedHealthSubCodes =
    [
        0xFE, // MaximumHealthAndShield / MaximumStatsExtended
        0xFF, // CurrentHealthAndShield / CurrentStatsExtended
    ];

    /// <summary>The only allowed subcode of <c>0xBF</c>: the targets of chain lightning. The others belong to events and own states.</summary>
    private const byte ChainLightningSubCode = 0x0A;

    /// <summary>
    /// Explicitly blocked sensitive ServerToClient packet codes (defense-in-depth double guard).
    /// </summary>
    private static readonly HashSet<byte> ExplicitlyBlockedCodes =
    [
        0x00, // Public chat (may leak other players' messages)
        0x02, // Whisper chat
        0x0D, // Server/system/GM notices
        0x30, // NPC dialogue
        0x31, // NPC shop / Vault inventory contents
        0x36, // Trade request
        0x37, // Trade response / items
        0x3F, // Personal shop contents
        0x41, // Party chat
        0x51, // Guild chat
        0xF1, // Login / Auth / Disconnect / Token
        0xF3, // Character list / Full inventory / Self-only private state
        0xF4, // ConnectServer / Server list / Auth
    ];

    /// <summary>
    /// Returns <see langword="true"/> only when the frame is a ServerToClient packet present in
    /// <see cref="AllowedServerToClientCodes"/> and not in <see cref="ExplicitlyBlockedCodes"/>.
    /// </summary>
    /// <param name="direction">Packet direction.</param>
    /// <param name="packetCode">Primary opcode byte (frame byte after header size/type).</param>
    /// <returns><see langword="true"/> if safe to forward to a 3D spectator.</returns>
    public static bool IsAllowed(SpectatorPacketDirection direction, byte packetCode)
    {
        if (direction != SpectatorPacketDirection.ServerToClient)
        {
            return false;
        }

        if (ExplicitlyBlockedCodes.Contains(packetCode))
        {
            return false;
        }

        return AllowedServerToClientCodes.Contains(packetCode);
    }

    /// <summary>
    /// Returns <see langword="true"/> only when the frame is a ServerToClient packet allowed by
    /// <see cref="AllowedServerToClientCodes"/> and passes subcode filtering (for <c>0x26</c>, only
    /// <c>0xFE</c> and <c>0xFF</c> are allowed, for <c>0xBF</c> only <c>0x0A</c>; missing subcodes are refused).
    /// </summary>
    /// <param name="direction">Packet direction.</param>
    /// <param name="packetCode">Primary opcode byte.</param>
    /// <param name="subCode">Optional subcode byte immediately following <paramref name="packetCode"/>.</param>
    /// <returns><see langword="true"/> if safe to forward to a 3D spectator.</returns>
    public static bool IsAllowed(SpectatorPacketDirection direction, byte packetCode, byte? subCode)
    {
        if (!IsAllowed(direction, packetCode))
        {
            return false;
        }

        if (packetCode == 0x26)
        {
            return subCode is { } sc && AllowedHealthSubCodes.Contains(sc);
        }

        if (packetCode == 0xBF)
        {
            return subCode == ChainLightningSubCode;
        }

        return true;
    }

    /// <summary>
    /// Evaluates whether a packet frame is allowed for the specified <paramref name="scope"/>.
    /// In <see cref="SpectatorRoomScope.EventPublic"/>, <c>0x27</c> (Mana) is always blocked, and
    /// when <paramref name="hideHealth"/> is <see langword="true"/> (competitive PvP), <c>0x26</c> (Health/SD) is also blocked.
    /// </summary>
    /// <param name="scope">The spectator room scope.</param>
    /// <param name="direction">Packet direction.</param>
    /// <param name="packetCode">Primary opcode byte.</param>
    /// <param name="subCode">Optional subcode byte immediately following <paramref name="packetCode"/>.</param>
    /// <param name="hideHealth">Whether to drop <c>0x26</c> health/shield updates (competitive PvP anti-ghosting).</param>
    /// <returns><see langword="true"/> if safe to forward to spectators in <paramref name="scope"/>.</returns>
    public static bool IsAllowed(
        SpectatorRoomScope scope,
        SpectatorPacketDirection direction,
        byte packetCode,
        byte? subCode,
        bool hideHealth = false)
    {
        if (scope == SpectatorRoomScope.EventPublic)
        {
            if (packetCode == 0x27)
            {
                return false;
            }

            if (hideHealth && packetCode == 0x26)
            {
                return false;
            }
        }

        return IsAllowed(direction, packetCode, subCode);
    }

    /// <summary>Returns the read-only set of allowlisted ServerToClient packet codes.</summary>
    public static IReadOnlyCollection<byte> AllowedCodes => AllowedServerToClientCodes;
}
