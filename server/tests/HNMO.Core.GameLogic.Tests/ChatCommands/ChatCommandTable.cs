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
        "/get GetStatChatCommandPlugIn F8CACA47-D486-45AE-814F-C6218AD87652 GameMaster off",
        "/getlevel GetLevelChatCommandPlugIn 9D5C8FFE-EC32-48AC-8B6F-BB361AD184E5 GameMaster off",
        "/getleveluppoints GetLevelUpPointsChatCommandPlugIn E4D65354-CCD2-4960-BDCA-D4582A57BBCB GameMaster off",
        "/getmasterlevel GetMasterLevelChatCommandPlugIn 4CED4BF8-9D91-47F9-82DE-51E2646F77C8 GameMaster off",
        "/getmasterleveluppoints GetMasterLevelUpPointsChatCommandPlugIn 8ACCF267-F5F3-4003-B4C3-536ACCB5181D GameMaster off",
        "/getmoney GetMoneyChatCommandPlugIn 207F5872-33AB-4764-B67F-95AB7C6313E3 GameMaster off",
        "/set SetStatChatCommandPlugIn D074E8AB-9D6E-49A4-956F-1F4818188AF1 GameMaster off",
        "/setlevel SetLevelChatCommandPlugIn 4BE779C9-E6B6-47F2-BC23-2E71D82A6C1D GameMaster off",
        "/setleveluppoints SetLevelUpPointsChatCommandPlugIn 50EF670A-DF7A-4FEE-8E42-7C7A18A68941 GameMaster off",
        "/setmasterlevel SetMasterLevelChatCommandPlugIn E401CA16-7827-495B-9DD0-EABDFF39901E GameMaster off",
        "/setmasterleveluppoints SetMasterLevelUpPointsChatCommandPlugIn 69AC0B9E-1063-448E-ABD6-C5837A1E8A4B GameMaster off",
        "/setmoney SetMoneyChatCommandPlugIn 00AA4F0E-911D-49FE-8D88-114C7496D383 GameMaster off",
    ];
}
