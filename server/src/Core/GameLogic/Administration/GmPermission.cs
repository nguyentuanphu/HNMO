// <copyright file="GmPermission.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Administration;

/// <summary>Delegated Game Master permission categories.</summary>
public enum GmPermission
{
    /// <summary>Create items or edit character stats/state.</summary>
    EditCharacter,

    /// <summary>Move, summon, or go to players.</summary>
    MoveSummonGoto,

    /// <summary>Spawn or remove monsters and NPCs.</summary>
    SpawnMonsterBoss,

    /// <summary>Start or skip mini-games and invasions.</summary>
    StartEvent,

    /// <summary>Inspect characters, inventories, or server counts.</summary>
    InspectInventory,

    /// <summary>Kick, mute, or ban accounts/characters.</summary>
    KickMuteBan,

    /// <summary>Send global notices or slide announcements.</summary>
    NoticeBroadcast,
}
