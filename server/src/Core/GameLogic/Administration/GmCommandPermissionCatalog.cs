// <copyright file="GmCommandPermissionCatalog.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Administration;

/// <summary>Maps GM chat command keys (including OQ-01 short aliases) to <see cref="GmPermission"/>.</summary>
public static class GmCommandPermissionCatalog
{
    private static readonly Dictionary<string, GmPermission> Map = new(StringComparer.OrdinalIgnoreCase)
    {
        ["/item"] = GmPermission.EditCharacter,
        ["/set"] = GmPermission.EditCharacter,
        ["/setstat"] = GmPermission.EditCharacter,
        ["/setlevel"] = GmPermission.EditCharacter,
        ["/setleveluppoints"] = GmPermission.EditCharacter,
        ["/setmasterlevel"] = GmPermission.EditCharacter,
        ["/setmasterleveluppoints"] = GmPermission.EditCharacter,
        ["/setmoney"] = GmPermission.EditCharacter,
        ["/setresets"] = GmPermission.EditCharacter,
        ["/clearinv"] = GmPermission.EditCharacter,
        ["/pkclear"] = GmPermission.EditCharacter,
        ["/pk"] = GmPermission.EditCharacter,
        ["/skin"] = GmPermission.EditCharacter,
        ["/hide"] = GmPermission.MoveSummonGoto,
        ["/unhide"] = GmPermission.MoveSummonGoto,
        ["/move"] = GmPermission.MoveSummonGoto,
        ["/goto"] = GmPermission.MoveSummonGoto,
        ["/summon"] = GmPermission.MoveSummonGoto,
        ["/guildmove"] = GmPermission.MoveSummonGoto,
        ["/teleport"] = GmPermission.MoveSummonGoto,
        ["/trace"] = GmPermission.MoveSummonGoto,
        ["/track"] = GmPermission.MoveSummonGoto,
        ["/npc"] = GmPermission.SpawnMonsterBoss,
        ["/spawn"] = GmPermission.SpawnMonsterBoss,
        ["/createmonster"] = GmPermission.SpawnMonsterBoss,
        ["/movemonster"] = GmPermission.SpawnMonsterBoss,
        ["/walkmonster"] = GmPermission.SpawnMonsterBoss,
        ["/removenpc"] = GmPermission.SpawnMonsterBoss,
        ["/killall"] = GmPermission.SpawnMonsterBoss,
        ["/killallmonsters"] = GmPermission.SpawnMonsterBoss,
        ["/showids"] = GmPermission.SpawnMonsterBoss,
        ["/shownpcids"] = GmPermission.SpawnMonsterBoss,
        ["/startevent"] = GmPermission.StartEvent,
        ["/startbc"] = GmPermission.StartEvent,
        ["/startcc"] = GmPermission.StartEvent,
        ["/startds"] = GmPermission.StartEvent,
        ["/startit"] = GmPermission.StartEvent,
        ["/startkanturu"] = GmPermission.StartEvent,
        ["/startacheron"] = GmPermission.StartEvent,
        ["/startarcabattle"] = GmPermission.StartEvent,
        ["/startccs"] = GmPermission.StartEvent,
        ["/startcrywolf"] = GmPermission.StartEvent,
        ["/crywolf"] = GmPermission.StartEvent,
        ["/startroyale"] = GmPermission.StartEvent,
        ["/lms"] = GmPermission.StartEvent,
        ["/loren"] = GmPermission.StartEvent,
        ["/starttormentedsquare"] = GmPermission.StartEvent,
        ["/startguildwar"] = GmPermission.StartEvent,
        ["/skipwait"] = GmPermission.StartEvent,
        ["/skipminigamewait"] = GmPermission.StartEvent,
        ["/get"] = GmPermission.InspectInventory,
        ["/getstat"] = GmPermission.InspectInventory,
        ["/getlevel"] = GmPermission.InspectInventory,
        ["/getleveluppoints"] = GmPermission.InspectInventory,
        ["/getmasterlevel"] = GmPermission.InspectInventory,
        ["/getmasterleveluppoints"] = GmPermission.InspectInventory,
        ["/getmoney"] = GmPermission.InspectInventory,
        ["/getresets"] = GmPermission.InspectInventory,
        ["/inspectinv"] = GmPermission.InspectInventory,
        ["/charinfo"] = GmPermission.InspectInventory,
        ["/online"] = GmPermission.InspectInventory,
        ["/kick"] = GmPermission.KickMuteBan,
        ["/disconnect"] = GmPermission.KickMuteBan,
        ["/guilddisconnect"] = GmPermission.KickMuteBan,
        ["/mute"] = GmPermission.KickMuteBan,
        ["/chatban"] = GmPermission.KickMuteBan,
        ["/chatunban"] = GmPermission.KickMuteBan,
        ["/banacc"] = GmPermission.KickMuteBan,
        ["/banchar"] = GmPermission.KickMuteBan,
        ["/unbanacc"] = GmPermission.KickMuteBan,
        ["/unbanchar"] = GmPermission.KickMuteBan,
        ["/notice"] = GmPermission.NoticeBroadcast,
        ["/slidenotice"] = GmPermission.NoticeBroadcast,
        ["/fireworks"] = GmPermission.NoticeBroadcast,
        ["/xmasfireworks"] = GmPermission.NoticeBroadcast,
    };

    /// <summary>Resolves the required <see cref="GmPermission"/> for <paramref name="commandKey"/>.</summary>
    /// <param name="commandKey">The slash command key.</param>
    /// <returns>The resolved permission, defaulting to <see cref="GmPermission.EditCharacter"/>.</returns>
    public static GmPermission Resolve(string commandKey)
        => !string.IsNullOrWhiteSpace(commandKey) && Map.TryGetValue(commandKey.Trim(), out var permission)
            ? permission
            : GmPermission.EditCharacter;
}
