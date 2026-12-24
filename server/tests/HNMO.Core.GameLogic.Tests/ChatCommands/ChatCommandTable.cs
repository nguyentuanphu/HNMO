// <copyright file="ChatCommandTable.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.ChatCommands;

/// <summary>The commands of the specification which exist already.</summary>
internal static class ChatCommandTable
{
    /// <summary>Gets for each command its key, type, identifier, lowest status, and whether it works by default.</summary>
    public static IReadOnlyList<string> Lines { get; } =
    [
        "/add AddStatChatCommandPlugIn 042EC5C6-27C8-4E00-A48B-C5458EDEA0BC Normal on",
        "/addagi AddAgilityStatChatCommandPlugIn 43156A52-03EE-42C0-88BF-CA9665DC8E1E Normal off",
        "/addcmd AddCommandStatChatCommandPlugIn EFE421FB-BE79-4656-AF39-D22A105D1455 Normal off",
        "/addene AddEnergyStatChatCommandPlugIn A597B6E7-9395-4CF4-8439-A1D60134B63E Normal off",
        "/addstr AddStrengthStatChatCommandPlugIn 21B15D95-BA2F-40A3-AB7D-8BD886FAEAE5 Normal off",
        "/addvit AddVitalityStatChatCommandPlugIn 370CE86C-E382-4E0F-93F4-AD75FA079129 Normal off",
        "/banacc BanAccChatCommandPlugIn EF869270-847E-48D5-9012-F5D111D9C8EB GameMaster on",
        "/banchar BanCharChatCommandPlugIn 7AD1E5F4-4B07-4165-B9A4-188614F00F7C GameMaster on",
        "/battlesoccer GuildBattleSoccerChatCommandPlugIn A456F032-CE7D-4EA5-8EB2-96C2B04C70D1 Normal on",
        "/charinfo CharInfoChatCommandPlugIn 0C7162BC-C74E-4A65-82E3-12811E4BE170 GameMaster on",
        "/chatban ChatBanCharChatCommandPlugIn 287AE9A6-E434-4E52-A791-8AAD267A8E05 GameMaster on",
        "/chatunban ChatUnbanCharChatCommandPlugIn 82E74664-7700-433B-9428-90C17CC71350 GameMaster on",
        "/createmonster CreateMonsterChatCommand BF4DA282-8CFE-4110-B1C5-A01D3F224FAB GameMaster on",
        "/disconnect DisconnectChatCommandPlugIn B5E0F108-9E55-48F6-A7A8-220BFAEF2F3E GameMaster on",
        "/fireworks ShowFireworksEffectChatCommandPlugIn 658F7F9D-B8FF-4D52-A835-5B3D658B6B9F GameMaster on",
        "/get GetStatChatCommandPlugIn F8CACA47-D486-45AE-814F-C6218AD87652 GameMaster off",
        "/getlevel GetLevelChatCommandPlugIn 9D5C8FFE-EC32-48AC-8B6F-BB361AD184E5 GameMaster off",
        "/getleveluppoints GetLevelUpPointsChatCommandPlugIn E4D65354-CCD2-4960-BDCA-D4582A57BBCB GameMaster off",
        "/getmasterlevel GetMasterLevelChatCommandPlugIn 4CED4BF8-9D91-47F9-82DE-51E2646F77C8 GameMaster off",
        "/getmasterleveluppoints GetMasterLevelUpPointsChatCommandPlugIn 8ACCF267-F5F3-4003-B4C3-536ACCB5181D GameMaster off",
        "/getmoney GetMoneyChatCommandPlugIn 207F5872-33AB-4764-B67F-95AB7C6313E3 GameMaster off",
        "/goldnotice NoticeChatCommandPlugIn 2BFC9464-4B76-4D76-8CE1-69B712B65E6C GameMaster on",
        "/goto GoToPlayerChatCommandPlugIn C6083F44-AE46-4DB1-A1BD-6AF03751C403 GameMaster on",
        "/guilddisconnect GuildDisconnectChatCommandPlugIn F23262E6-0D7C-4B9C-8CD5-7E44AF4EE469 GameMaster on",
        "/guildmove GuildMoveChatCommandPlugIn 9163C3EA-6722-4E55-A109-20C163C05266 GameMaster on",
        "/help HelpCommand EFE9399A-9A14-4B94-BBC1-20718584C4C2 Normal on",
        "/hide HideChatCommandPlugIn 7CE1CA66-C6B1-4840-9997-EF15C49FAB49 GameMaster on",
        "/kick KickChatCommandPlugIn B5F72E33-9D35-4CA0-90AC-59EF2640B302 GameMaster on",
        "/killall KillAllMonstersChatCommandPlugIn EFFFEE34-BA59-49F1-A8A3-174CFACEA13C GameMaster on",
        "/language ChangeLanguageChatCommandPlugIn 06870B25-3240-49CF-ADD4-F3060EA1FA7D Normal on",
        "/list ListCommand A5B0A3E5-BB2A-4287-821A-CD97714FE209 Normal on",
        "/move MoveChatCommandPlugIn 4564AE2B-4819-4155-B5B2-FE2ED0CF7A7F Normal on",
        "/movemonster MoveMonsterChatCommand B3DE58F3-B604-4F59-9122-E686AD90BE7B GameMaster on",
        "/mute MuteChatCommandPlugIn A4E61D22-8C24-4B9E-8F9B-48DF1539A201 GameMaster on",
        "/online OnlineChatCommandPlugIn 6693ABA3-7B35-4800-815B-096F3420E998 GameMaster on",
        "/pk PkChatCommandPlugIn 30B7EFF0-33EE-4136-BEB0-BE503B748DC6 GameMaster on",
        "/pkclear PkClearChatCommandPlugIn EB97A8F6-F6BD-460A-BCBE-253BF679361A Normal on",
        "/post PostChatCommandPlugIn ED2523C1-F66D-4B53-814E-D2FC0C1F46C0 Normal on",
        "/removenpc RemoveNpcChatCommand 34FAAD0A-FCA4-42E2-8F37-CEF48783BD78 GameMaster on",
        "/set SetStatChatCommandPlugIn D074E8AB-9D6E-49A4-956F-1F4818188AF1 GameMaster off",
        "/setlevel SetLevelChatCommandPlugIn 4BE779C9-E6B6-47F2-BC23-2E71D82A6C1D GameMaster off",
        "/setleveluppoints SetLevelUpPointsChatCommandPlugIn 50EF670A-DF7A-4FEE-8E42-7C7A18A68941 GameMaster off",
        "/setmasterlevel SetMasterLevelChatCommandPlugIn E401CA16-7827-495B-9DD0-EABDFF39901E GameMaster off",
        "/setmasterleveluppoints SetMasterLevelUpPointsChatCommandPlugIn 69AC0B9E-1063-448E-ABD6-C5837A1E8A4B GameMaster off",
        "/setmoney SetMoneyChatCommandPlugIn 00AA4F0E-911D-49FE-8D88-114C7496D383 GameMaster off",
        "/showids ShowNpcIdsChatCommand 498D0205-388F-410A-A7C7-49069A64D3A9 GameMaster on",
        "/skin SkinChatCommandPlugIn 4735CC2C-9E5D-457A-92CB-9D765F74FDFB GameMaster on",
        "/slidenotice SlideNoticeChatCommandPlugIn 6F0B8F37-3C1D-4E5A-9B7E-2D4C8A1F5E93 GameMaster on",
        "/spawn SpawnMonsterChatCommandPlugIn E82A5166-C068-4FD3-C3DF-8C125973E605 GameMaster on",
        "/summon SummonPlayerChatCommandPlugIn D7194055-BF57-4EC2-B2CE-7B014862D504 GameMaster on",
        "/teleport TeleportChatCommandPlugIn ABFE2440-E765-4F17-A588-BD9AE3799886 GameMaster on",
        "/trace TraceChatCommandPlugIn F22C989B-A2A1-4991-B6C2-658337CC19CE GameMaster on",
        "/track TrackChatCommandPlugIn 7F12326A-9B84-4A56-A013-8C485D7B2EF6 GameMaster on",
        "/unbanacc UnBanAccChatCommandPlugIn FCBC9CC0-3C8F-45E2-96DF-9C55BE30C5D9 GameMaster on",
        "/unbanchar UnBanCharChatCommandPlugIn 2830B01B-57A4-4925-AB6B-242C242B96C9 GameMaster on",
        "/unhide UnHideChatCommandPlugIn 0F0ADAC6-88C7-4EC0-94A2-A289173DEDA7 GameMaster on",
        "/walkmonster WalkMonsterChatCommand 1852FED5-8184-431E-8C5F-5131356D348F GameMaster on",
        "/war GuildWarChatCommandPlugIn 12A6E159-0D5E-44DE-8CF8-012A7278D42C Normal on",
        "/world WorldChatChatCommandPlugIn 9529E0ED-9C80-4C00-9328-40D2E147B118 Normal on",
        "/xmasfireworks ShowXmasFireworksEffectChatCommandPlugIn 0E23E4CE-6E7B-4F29-92D8-04A1335EC722 GameMaster on",
    ];
}
