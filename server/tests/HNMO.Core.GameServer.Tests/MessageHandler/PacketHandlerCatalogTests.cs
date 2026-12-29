// <copyright file="PacketHandlerCatalogTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests.MessageHandler;

using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameServer.RemoteView;

/// <summary>Compares all packet handlers with the catalog of the specification.</summary>
[TestFixture]
internal class PacketHandlerCatalogTests
{
    /// <summary>The name, the id, the code, the first and the last version of the client, and the kind of the packet.</summary>
    private const string Catalog = """
        ActiveQuestListRequestHandlerPlugIn 521ED931-BDB0-422E-8E8A-3CCB1BEB639C F6:1A - - C1
        AddFriendHandlerPlugIn 302870DB-59CC-4CF8-B5ED-B0EFA9F6CCBC C1 - - C1
        AllianceGroupHandlerPlugIn C4D5E6F7-A8B9-4C0D-1E2F-3A4B5C6D7E8F EB - - C1
        AllianceListRequestHandlerPlugIn B3C4D5E6-F7A8-4B9C-0D1E-2F3A4B5C6D7E E9 - - C1
        AnimationHandlerPlugIn 5CF7FA95-5CA2-4E14-BB08-4B64250A8EE8 18 - - C1
        AreaSkillAttackHandlerPlugIn 9681BED4-70E8-4017-B27C-5EEE164DD7B0 1E 1.0.Invariant - C3
        AreaSkillAttackHandlerPlugIn075 A03821B8-2A8E-4A1D-A45D-C92C7621DC8A 1E - - C1
        AreaSkillAttackHandlerPlugIn095 2C293304-713C-4D43-9C24-6A308DD9686C 1E 0.95.Invariant - C3
        AreaSkillHitHandlerPlugIn 2F5848FD-A1BD-488B-84B3-FD88BDEF5AC8 DB 1.0.Invariant - C3
        AreaSkillHitHandlerPlugIn075 D08CA02F-C413-4527-B79C-87F3C4641B60 1D - - C1
        AreaSkillHitHandlerPlugIn095 71C2E116-D1B2-4F07-9A3B-41CEA1975108 1D 0.95.Invariant - C3
        AvailableQuestsRequestHandlerPlugIn 12722085-06FE-4D03-848E-89180C017CDB F6:30 - - C1
        BloodCastleEnterHandlerPlugIn 999D6CC6-7B5C-4D0A-89E5-DFC1A1E482FA 9A - - C1
        BuffRequestHandlerPlugIn 98F31A99-33CE-46FF-98BF-B66EF509C277 F6:31 - - C1
        BuyNpcItemHandlerPlugIn 7C7A0944-341B-4CDF-A9B2-010C0C95FA41 32 - - C3
        CancelGuildCreationHandlerPlugIn CDB87F7F-24FC-42E1-B375-9EAAEAAC0F8C 57 - - C1
        ChangeOnlineStateHandlerPlugIn FF1D0B4E-4748-4EE0-B68E-F42B700C0F63 C4 - - C1
        ChaosCastleEnterHandlerPlugIn D4F0076F-86D2-4712-B9FD-6B1C58B71969 AF - - C1
        ChaosMixHandlerPlugIn 0693E102-0ADC-41E4-B0D4-CE22687B6DBB 86 - - C1
        CharacterAddMasterPointPacketHandlerPlugIn 9F39C1FB-26F7-460F-A21B-C4DFEA234E66 F3:52 - - C1
        CharacterClientReadyPacketHandlerPlugIn 8FB0AD6B-B3A6-4BF7-865B-EB4DF3C2A52F F3:12 - - C1
        CharacterCreatePacketHandlerPlugIn A26831DE-4D67-44CD-9434-12BDC4B07F47 F3:01 - - C1
        CharacterDeletePacketHandlerPlugIn 5391D003-E244-42E8-AF30-33CB0654B66A F3:02 - - C1
        CharacterFocusPacketHandlerPlugIn 8687C77F-E26C-4510-AD85-E5F51305DE2A F3:15 - - C1
        CharacterGroupHandlerPlugIn DCE31462-C8A6-4D9A-A8B8-54A50CF16AFF F3 - - C1
        CharacterKeyConfigurationPacketHandlerPlugIn 91A6A9A8-5885-498E-A6BE-625F55A811A4 F3:30 - - C1
        CharacterListRequestPacketHandlerPlugIn EBB70865-EF6B-4178-A84A-F94015900812 F3:00 - - C1
        CharacterMoveHandlerPlugIn D3B04177-131F-4BF5-A228-1F10D22D54F2 15 0.97.English - C1
        CharacterMoveHandlerPlugIn075 C1F633E1-3A15-45C6-9235-7B78520D3CC5 11 0.75.Invariant 0.89.Invariant C1
        CharacterSelectPacketHandlerPlugIn 82638A51-6C8E-46DF-9B4D-BF976D49A4A6 F3:03 - - C1
        CharacterStatIncreasePacketHandlerPlugIn 5DC06689-B2DD-4CA2-8F93-97FB1198BA70 F3:06 - - C1
        CharacterWalkHandlerPlugIn 19056DEB-4321-4D25-8615-EE49A453DF03 D4 1.0.Invariant - C1
        CharacterWalkHandlerPlugIn075 9FD41038-39D9-4D3D-A1DD-A87DB6388248 10 0.75.Invariant - C1
        ChatCommandGroupHandlerPlugIn 2F1B5B26-2E22-4E7D-9C8B-1C6E5B7A9D40 F5 0.97.Invariant - C1
        ChatCommandListRequestHandlerPlugIn B1E3C0F5-5D6A-4E52-9A73-8C0F1D2B4A66 F5:00 106.3.Invariant - C1
        ChatMessageHandlerPlugIn EDECCEC6-9DC7-499F-8658-EAF94498BDEE 00 - - C1
        ChatRequestHandlerPlugIn ACF9263F-BA71-4D84-B8F8-84E494EB4462 CA - - C1
        ChatRoomInvitationRequestPlugIn FC779867-7D2D-4409-83B4-B6616BB9234E CB - - C1
        CloseNpcDialogHandlerPlugIn ECB920E3-ECA7-4F40-A453-BDEE67E1DABF 31 - - C1
        ConsumeItemHandlerPlugIn 53992288-0D11-49DF-98A3-2912B7616558 26 5.0.Invariant - C3
        ConsumeItemHandlerPlugIn075 04F05526-C88A-4E3A-A872-B9103524AD38 26 - - C1
        CraftingDialogCloseRequestHandlerPlugIn 1857513C-D09C-4E03-8BF4-F4EAD19EA60F 87 - - C1
        DeleteFriendHandlerPlugIn 82D21573-64BD-439E-9368-8FC227475942 C3 - - C1
        DevilSquareEnterHandlerPlugIn 550FFF1B-E31C-44BA-8CC9-100D5649CC87 90 - - C1
        DiscordIntegrationInfoRequestHandlerPlugIn 956C19CC-95CD-4EC0-8E38-63D62B47B127 F5:02 106.3.Invariant - C1
        DiscordLinkCodeRequestHandlerPlugIn 5D383E4B-82FC-448A-8AAB-B38682150657 F5:04 106.3.Invariant - C1
        DiscordUnlinkRequestHandlerPlugIn AE310CAA-1876-453A-B3B4-58137915CF50 F5:06 106.3.Invariant - C1
        DoppelgangerEnterRequestHandlerPlugIn B21E6F93-4C7A-4D18-8E5B-9A30C2D7F615 BF:0E - - C1
        DropItemHandlerPlugIn B79BC453-74A0-4EEA-8BC3-014D737AAA88 23 - - C3
        DuelChannelJoinRequestHandlerPlugIn 6A4DB859-A06E-4AA9-9E85-AAC712265492 AA:07 4.0.Invariant - C3
        DuelChannelQuitRequestHandlerPlugIn 47E7FBBD-F5FE-41D1-8086-934D4DE86828 AA:09 4.0.Invariant - C3
        DuelGroupHandlerPlugIn 88A8E1DB-C3EC-45A0-98F9-E9DA6F17373C AA 4.0.Invariant - C1
        DuelStartRequestHandlerPlugIn 300D44EF-3AFD-43C3-9817-AE9B023C25CC AA:01 4.0.Invariant - C3
        DuelStartResponseHandlerPlugIn C2A7FD08-3F93-467E-AE8B-13F97B7F7888 AA:02 4.0.Invariant - C3
        DuelStopResponseHandlerPlugIn 98787A41-4729-4DC8-A00F-B06CC7207598 AA:03 4.0.Invariant - C3
        EnterMarketPlaceHandlerPlugIn 5E028DCF-A5AF-40A0-B958-2DEB38AAE4BC BF:17 - - C1
        EnterOnGatekeeperHandlerPlugIn 9133CB87-6776-48B8-987B-93806531B60C D0:08 3.0.Invariant - C1
        EnterOnWerewolfHandlerPlugIn 3ECA37DE-2D8E-4617-8A44-B1A616B7C74C D0:07 3.0.Invariant - C1
        EventQuestStateRequestHandlerPlugIn 907FFFF8-0CF2-4DCD-931F-8AA17FE2EF3D F6:21 - - C1
        FriendAddResponseHandlerPlugIn 171B8F75-3927-4325-B694-54130365E4A2 C2 - - C1
        GensGroupHandlerPlugIn 4D8B2E61-A3F7-4C09-B5D1-7E2A9C6F3B80 F8 6.0.Invariant - C1
        GensJoinRequestHandlerPlugIn 7A1C5E93-2B64-4D8F-A0E7-C3B9F5D21A46 F8:01 6.0.Invariant - C1
        GensLeaveRequestHandlerPlugIn C58E3B17-9D42-4A6E-8F31-B2D7A4E90C65 F8:03 6.0.Invariant - C1
        GensRankingRequestHandlerPlugIn 2E9F6A34-C1B8-4D57-9A03-F8D4B6C1E297 F8:0B 6.0.Invariant - C1
        GensRewardRequestHandlerPlugIn 9B3D7F52-E6A1-4C08-B74F-1A5C8E2D9036 F8:09 6.0.Invariant - C1
        GoldenArcherWindowExitHandlerPlugIn ED982BA5-39A0-449D-BB11-4BD31C77926A 97 0.90.Invariant - C1
        GoldenArcherWindowHandlerPlugIn F68AFB2B-CEE0-420E-89F2-30694045ED45 95 0.90.Invariant - C1
        GuildCreateHandlerPlugIn 0AAE71C1-72DF-47D6-AF88-CDDC5D5C7311 55 1.0.Invariant - C1
        GuildCreateHandlerPlugIn075 6605E425-F1D5-44AA-864D-EA42B25BB17F 55 - - C1
        GuildInfoRequestHandlerPlugIn CFEA6FCB-0CF4-4C11-8730-3D25EC08B6B0 66 - - C1
        GuildKickPlayerHandlerPlugIn DDC7E221-C3A9-47C3-881E-DC59BEECC03E 53 - - C1
        GuildListRequestHandlerPlugIn CF021A55-8AC7-45E4-A1C2-B61EADEA9099 52 - - C1
        GuildMasterAnswerHandlerPlugIn 3715C03E-9C77-4E43-9F6B-C1DB3A2C3233 54 - - C1
        GuildRelationshipChangeHandlerPlugIn F1C3E1D2-7A4B-4E5C-9F6D-2A8B3C4D5E6F E5 - - C1
        GuildRelationshipChangeResponseHandlerPlugIn A2B3C4D5-E6F7-4A8B-9C0D-1E2F3A4B5C6D E6 - - C1
        GuildRequestAnswerHandlerPlugIn 30828257-EC3A-4B99-981D-EC105FC5E82E 51 - - C1
        GuildRequestHandlerPlugIn 733B8B1D-7E39-4C5A-B134-D1AAC2E33216 50 - - C1
        GuildRoleAssignHandlerPlugIn 76191DD2-AFC3-4FFF-8CB0-BB8DD1641B15 E1 - - C1
        GuildWarResponseHandlerPlugIn 50A96257-CD60-420F-A051-9022804241C0 61 - - C1
        HitHandlerPlugIn 698B8DB9-472A-42DD-BDFE-F6B4BA45595E 11 1.0.English - C1
        HitHandlerPlugIn075 8C904AEB-1A8C-456D-9BC1-8CE44B8E3794 15 - - C1
        IllusionTempleEnterHandlerPlugIn D4F0076F-86D2-4712-B9FD-6B1C58B11969 BF:00 - - C1
        IllusionTempleRewardRequestHandlerPlugIn 8B4E6C2A-9A3D-4E7F-8C1B-2D5A6F9E0B3C BF:05 - - C1
        IllusionTempleSkillRequestHandlerPlugIn 3E9B2F7D-6C1A-4E3D-9A2E-5D8B1C7F0A6E BF:02 - - C1
        ImperialGuardianEnterRequestHandlerPlugIn C83F2A6D-91E4-4B57-A0D6-2E7B5F48C913 F7:01 - - C1
        ImperialGuardianGroupHandlerPlugIn 5A91D3E7-4C28-4B6F-8E03-B7D2F19C6A54 F7 - - C1
        ItemMoveExtendedHandlerPlugIn F68AFB2B-CEE0-420E-89F2-30694045ED46 24 106.3.Invariant - C3
        ItemMoveHandlerPlugIn C499C596-7711-4971-BC83-7ABD9E6B5553 24 - - C3
        ItemRepairHandlerPlugIn 85B4A195-C90C-47F8-BAE2-833B5D2EF398 34 1.0.Invariant - C3
        ItemRepairHandlerPlugIn075 A7F3C8E2-4B19-4D6E-9C01-2F5E8A3B7D41 34 0.75.Invariant - C1
        JewelMixHandlerPlugIn D6067475-A910-488D-8450-9310AE394C47 BC - - C1
        KanturuEnterRequestHandlerPlugIn E6A3C9B2-5D84-4F10-9B42-8C7A0F3D5E19 D1:01 - - C1
        KanturuInfoRequestHandlerPlugIn D5F2B8A1-4C73-4E09-8A31-7B6F9E2C4D08 D1:00 - - C1
        LetterDeleteHandlerPlugIn 3334483B-2DE2-47FF-8D74-7407D3DDF15F C8 - - C1
        LetterReadRequestHandlerPlugIn 056FFD3B-567B-4787-9D07-2C9D8A5A7175 C7 - - C1
        LetterSendHandlerPlugIn 6D10D34D-BD20-4DCF-99EB-569D38EF1C1B C5 - - C3
        LogInHandlerPlugIn 4A816FE5-809B-4D42-AF9F-1929FABD3295 F1:01 - - C3
        LogInOutGroup 8590FE8B-2F75-4189-8972-ED8F63B8BF22 F1 - - C1
        LogOutByCheatDetectionHandlerPlugIn AE611B1E-3E3D-4189-B39C-79696D27BFBD F1:03 - - C3
        LogOutHandlerPlugIn 84108668-70A0-42F6-AA80-B43757F12836 F1:02 - - C3
        MagicEffectCancelHandlerPlugIn 3F25C9A1-4B8D-4E7F-9A2B-1C3D4E5F6A7B 1B 1.0.Invariant - C1
        MiniGameOpeningStateRequestHandlerPlugIn 15BAE3E6-4654-425A-8809-FA53A4C54D09 91 - - C1
        MuHelperGroupHandler F92D5B35-02C9-4C95-9A29-B4E4323B63A2 BF - - C1
        MuHelperSaveDataRequestHandlerPlugin 493B12F2-5115-4587-B0CF-B1E4F9B77249 AE - - C1
        MuHelperStatusChangeRequestHandlerPlugIn 91B5040E-44B6-41FC-A0AB-A881770B2A16 BF:51 - - C1
        NpcActionGroupHandlerPlugIn 519874CB-734D-4061-9FCF-96B833250436 D0 - - C1
        PartyKickHandlerPlugIn 26D0FEF9-8171-4098-87AE-030054163509 43 - - C1
        PartyListRequestHandlerPlugIn 2650E346-69EF-4A9E-82BA-5F0B9591A548 42 - - C1
        PartyRequestHandlerPlugIn 759D5B1A-A2F9-4DE8-A03E-023A4810111D 40 - - C1
        PartyResponseHandlerPlugIn BD1E7C33-A80E-439F-B8E2-B2C22A68126B 41 - - C1
        PetCommandRequestHandlerPlugIn 9C084343-72D2-4517-9267-4A270CB53146 A7 0.97.Invariant - C1
        PetInfoRequestHandlerPlugIn DA535FF5-A23D-4C36-877F-73D1D811F146 A9 0.97.Invariant - C1
        PickupItemHandlerPlugIn 8BCB9D85-95AE-4611-AE64-E9CC801EC647 22 0.97.Invariant - C3
        PickupItemHandlerPlugIn075 185512C3-F5B7-489F-A1C1-DF07146560A4 22 0.75.Invariant - C1
        PingHandlerPlugIn 5EC0FCA3-726B-45CA-A696-BB94FF7E7497 0E - - C3
        PingResponseHandlerPlugIn 27A54C91-5F47-4B83-8C40-29B9D4715E01 71 - - C1
        PlayerShopBuyRequestPacketHandlerPlugIn F5B72F91-9651-433D-AC23-5898B950A09B 3F:06 - - C3
        KanturuGroupHandlerPlugIn C4E8A1F2-7B93-4D06-9E45-2A1F8B3C7D02 D1 - - C1
        PlayerShopClosePacketHandlerPlugIn 3DD40F3A-37FA-4694-80FB-BF71B454D98E 3F:03 - - C3
        PlayerShopOpenPacketHandlerPlugIn 6997E1D3-B722-40AE-8F71-A65BB4377529 3F:02 - - C3
        PlayerShopRequestItemListPacketHandlerPlugIn 5A87AD36-1778-4CA4-AE08-B7BC12135C1B 3F:05 - - C3
        PlayerShopSetItemPriceExtendedPacketHandlerPlugIn E7528764-B648-43D1-A8B4-FD167CD3EF6F 3F:09 106.3.Invariant - C3
        PlayerShopSetItemPricePacketHandlerPlugIn 0E78ADBD-4B3D-4D3E-B5B1-34FA66BFC854 3F:01 - - C3
        QuestCancelRequestHandlerPlugIn 996E33ED-14B7-4165-9E6C-AE583974D0B7 F6:0F - - C1
        QuestClientActionHandlerPlugIn 02F632AB-17E4-4B73-90DA-92FD5310B3CF F6:10 - - C1
        QuestCompletionRequestHandlerPlugIn CB8A33FA-0060-43E2-92F7-BE4BC23FE0B8 F6:0D - - C1
        CashShopGroupHandlerPlugIn 9FDA2830-43CA-46F6-A6E8-BA6FEDF6AF74 D2 - - C1
        CashShopPointInfoRequestHandlerPlugIn B287730A-7743-43EE-82CD-9EC468BF65F2 D2:01 - - C1
        CashShopOpenStateHandlerPlugIn A2F0468D-EE44-4EE4-AD47-19A4792F65DB D2:02 - - C1
        CashShopItemBuyRequestHandlerPlugIn 89EB6F90-0CB9-4F27-957A-B6D158D01660 D2:03 - - C1
        CashShopItemGiftRequestHandlerPlugIn 7C363101-6708-4787-9762-9FECF78D7710 D2:04 - - C1
        CashShopStorageListRequestHandlerPlugIn F4068073-8FA2-4F02-B80C-2FFF76B384FA D2:05 - - C1
        CashShopStorageItemConsumeRequestHandlerPlugIn 2D189ACC-EA7D-4816-83CD-9B5C04E45D67 D2:0B - - C1
        CastleSiegeGroupHandlerPlugIn 2438FBA6-4962-4BC7-8784-69F89AB53D8F B2 - - C1
        CastleSiegeStatusHandlerPlugIn 3E5E1A6A-A064-4F3E-8E96-B52860931601 B2:00 - - C1
        CastleSiegeRegistrationHandlerPlugIn 7315C1FD-EE79-490E-B9ED-E0ECC6E87F37 B2:01 - - C1
        CastleSiegeUnregisterHandlerPlugIn F8DFF1B0-1DDA-4988-AAC4-65004A7FF087 B2:02 - - C1
        CastleSiegeRegistrationStateHandlerPlugIn 94E8D09A-7DBC-41B0-8A85-CA31F032B0FF B2:03 - - C1
        CastleSiegeMarkRegistrationHandlerPlugIn 676913C3-502D-409D-84FA-6BA283ACF349 B2:04 - - C1
        CastleSiegeDefenseBuyHandlerPlugIn 1FCBF012-63CA-4B76-971F-F5848D2281CF B2:05 - - C1
        CastleSiegeDefenseRepairHandlerPlugIn 2FDCA492-97D6-4972-B094-D94A71871717 B2:06 - - C1
        CastleSiegeDefenseUpgradeHandlerPlugIn 6522CF58-6103-47D7-9ECF-B326EF2C9D88 B2:07 - - C1
        CastleSiegeTaxInfoHandlerPlugIn 190A4CCF-F15E-483D-886A-7E960E7750D6 B2:08 - - C1
        CastleSiegeTaxChangeHandlerPlugIn 52F0F2F3-643A-433A-9A1A-7F70B827E18D B2:09 - - C1
        CastleSiegeTributeWithdrawHandlerPlugIn 79B23122-5450-4CEB-AA6F-9FD879BCCB0C B2:10 - - C1
        CastleSiegeGateOperateHandlerPlugIn 8B4ADE95-4BA9-4425-99AA-B2DBA03ACD88 B2:12 - - C1
        CastleSiegeCommandHandlerPlugIn DF41BA2B-8C50-4783-8332-8AC58ABF1FFD B2:1D - - C1
        CastleSiegeHuntZoneToggleHandlerPlugIn A97C3953-BE03-4C03-AB5A-C4FED16A629E B2:1F - - C1
        CastleSiegeNpcGroupHandlerPlugIn F40FD671-43DE-46B4-9527-F17B9A8A5A0D B3 - - C1
        CastleSiegeGateListHandlerPlugIn 904BE911-B46C-4C7A-BBC2-C5B845592C65 B3:01 - - C1
        CastleSiegeStatueListHandlerPlugIn BC11A3E4-A72F-4484-8388-5A252B448B62 B3:02 - - C1
        CastleSiegeRegisteredGuildListHandlerPlugIn 1AA08B91-FD60-41EE-A927-C3A82793221D B4 - - C1
        CastleSiegeGuildListHandlerPlugIn 34BBD48A-1992-4F24-8A9E-6742D18E8C24 B5 - - C1
        CastleSiegeMachineGroupHandlerPlugIn C517DA3B-C4EB-4807-9D7C-AED3CB396A38 B7 - - C1
        CastleSiegeMachineUseHandlerPlugIn A65E70D4-4BF9-4A03-A640-7B329FC1582D B7:01 - - C1
        CastleSiegeWeaponExplosionHandlerPlugIn 22FD0175-4E27-4286-9BED-2C08CE99FD2A B7:04 - - C1
        CastleSiegeHuntZoneGroupHandlerPlugIn 87916020-23B1-494A-AC41-58AF2BB19DE1 B9 - - C1
        CastleSiegeOwnerLogoHandlerPlugIn 1B6F3EBB-D858-4785-8AE0-921659B9E748 B9:02 - - C1
        CastleSiegeHuntZoneEnterHandlerPlugIn 9D8A4C2C-44E2-4FA3-9991-DA9FA8DED2AD B9:05 - - C1
        CrywolfGroupHandlerPlugIn 5D2C8E14-6A9B-4F37-8C1E-9B4A7D2F6E03 BD - - C1
        CrywolfInfoRequestHandlerPlugIn A8C3F517-2B6D-4E90-9F4A-1D7E3C5B8A26 BD:00 - - C1
        CrywolfContractRequestHandlerPlugIn 6F1B9A28-4D7C-4E53-B8A2-3C9E5F1D7B48 BD:03 - - C1
        CrywolfChaosRateBenefitRequestHandlerPlugIn B4E7D2C9-8A15-4F6B-9D3E-7C2A1F5B9E61 BD:09 - - C1
        RaklionStateInfoRequestHandlerPlugIn 8F4D2A63-7C19-4B5E-A0D8-3E6C1B9F7A24 D1:10 - - C1
        QuestGroupHandlerPlugIn 2641F83A-42D3-42B0-BD2F-63AD0E3A380F F6 - - C1
        QuestProceedRequestHandlerPlugIn D3773016-F156-4481-B080-A8C087444B78 F6:0B - - C1
        QuestSelectRequestHandlerPlugIn EF771EB5-9BC6-4DF3-BB0E-EADAB4295292 F6:0A - - C1
        QuestStateListLegacyRequestHandlerPlugIn C886C499-2DF4-48CE-BE8D-C1D6484C7C3D A0 0.90.Invariant - C1
        QuestStateRequestHandlerPlugIn AEA553A5-06A7-43D6-9A59-7C64AAC768C7 F6:1B - - C1
        QuestStateSetLegacyRequestHandlerPlugIn 3D8D1510-E92C-4D0E-9282-1A932B1B8195 A2 - - C1
        RageSkillAttackHandlerPlugIn D09ED5FB-DB6F-4707-A740-144CF2BA5D92 4A 6.0.Invariant - C3
        RageSkillAttackRequestHandlerPlugIn A88920A7-BADA-40C0-ADF1-C1ACFE4345B3 4B 6.0.Invariant - C1
        RemoveAllianceGuildHandlerPlugIn D5E6F7A8-B9C0-4D1E-2F3A-4B5C6D7E8F9A EB:01 - - C1
        RemoveVaultPinPlugIn 55ED4BC4-516F-490E-A065-B0150F2BD939 83:02 - - C1
        SellItemToNpcHandlerPlugIn 8BBF8737-8731-4975-BAA8-E14F77451B85 33 - - C3
        SetVaultPinPlugIn A4C4CD69-6E28-4088-B533-CD63589D3CCA 83:01 - - C1
        StoreHandlerGroupPlugIn 8C6DBAB0-FED6-4F4C-9924-6243FEB4E1F2 3F - - C1
        TalkNpcHandlerPlugIn B196FD5E-706D-41A2-BA07-72A3B184151D 30 1.0.Invariant - C3
        TalkNpcHandlerPlugIn075 61732821-5881-41C1-931D-88CFE2A075FE 30 - 0.99.Invariant C1
        TargetedSkillHandlerPlugIn 5B07D03C-509C-4AEC-972C-A99DB77561F2 19 3.0.Invariant - C3
        TargetedSkillHandlerPlugIn075 83D2ABC0-6491-409A-8525-941794C54660 19 - - C1
        TargetedSkillHandlerPlugIn095 B879F514-D8CF-4ADB-BC43-405B806A856A 19 0.95.Invariant - C3
        TeleportTargetHandlerPlugIn 279881F9-0AE9-4EDA-8EB1-34D99D3243CC B0 - - C3
        TradeAcceptHandlerPlugIn 79014C54-17A3-4E5E-85BE-3E9C6051DBEF 37 - - C1
        TradeButtonHandlerPlugIn 4E70BDEC-C890-4E7D-93A9-1801F821F322 3C - - C1
        TradeCancelHandlerPlugIn 13C7BA03-0EC2-4F41-BC0A-30FB9A035240 3D - - C1
        TradeMoneyHandlerPlugIn 3C18F0CA-4AD8-4E07-A111-0ACBE81256CA 3A - - C1
        TradeRequestHandlerPlugIn F2B8C4C0-2E9D-4F1F-8C42-76B0312E4021 36 - - C3
        UnlockVaultPlugIn B035454B-8858-4F30-94CC-EFAAF868FEFE 83:00 - - C1
        VaultCloseHandlerPlugIn 7859931F-3341-4BD7-91AD-1B0B03F11198 82 - - C1
        VaultLockGroupPlugIn 751B3608-D9D9-45F1-BEF1-7B42AE851ABB 83 - - C1
        VaultMoneyHandlerPlugIn E365F3F2-55C8-4890-9F6B-26FD39822B71 81 - - C1
        WarpGateHandler075PlugIn 264CFC8C-30D1-4536-97FD-6811A9544997 1C - - C3
        WarpGateHandlerPlugIn D8F56DA4-774B-42AF-96AC-12A10EA0187B 1C 1.0.Invariant - C3
        WarpHandlerPlugIn 3D261A26-4357-4367-B999-703EA936F4E9 8E - - C1
        WhisperedChatMessageHandlerPlugIn A81C652C-4DAE-477F-A7D0-328924B8A3FC 02 - - C1
        HnmoAccountSafetyActionHandlerPlugIn 77FCA130-51FA-444D-A918-C9D960204033 F5:22 106.3.Invariant - C1
        HnmoAccountSafetyRequestHandlerPlugIn D2307E81-4E04-3C42-B917-2C6E35B638C0 F5:20 106.3.Invariant - C1
        HnmoArenaTravelRequestHandlerPlugIn 34D38DD4-C1D1-1448-88C5-059511BF56C7 F5:52 106.3.Invariant - C1
        HnmoBugReportCommandHandlerPlugIn 33CD0EEA-D442-834B-9D4C-D5FE34D3561B F5:54 106.3.Invariant - C1
        HnmoCatchupCapRequestHandlerPlugIn FA30759B-AC41-E34E-AFC9-5492CF19410F F5:3C 106.3.Invariant - C1
        HnmoCommunityActionHandlerPlugIn 33831C02-86E8-874A-8083-E80F81393A51 F5:16 106.3.Invariant - C1
        HnmoCommunityRequestHandlerPlugIn C8AE6310-9629-144E-B7D1-297C948B2D9B F5:14 106.3.Invariant - C1
        HnmoCustomRanksCommandHandlerPlugIn C7108381-A22C-5A49-8EA1-A90BE9DCB4BC F5:48 106.3.Invariant - C1
        HnmoEscrowCommandHandlerPlugIn C9F34FB9-1D57-C84F-AF3C-41123D8C465C F5:4C 106.3.Invariant - C1
        HnmoGiftBoxRequestHandlerPlugIn 41839FDE-7E8F-7A43-AD52-A89021C71EC5 F5:27 106.3.Invariant - C1
        HnmoGiftCodeRedeemExtendedHandlerPlugIn 7564A017-C817-1F40-8D5F-8B031820D4B0 F5:23 106.3.Invariant - C1
        HnmoGiftCodesActionHandlerPlugIn DE0733AE-2A8D-F94C-BA94-E65983A84502 F5:1C 106.3.Invariant - C1
        HnmoGiftCodesRequestHandlerPlugIn 440F50DF-DDCE-E746-9765-940D610B8A3C F5:1A 106.3.Invariant - C1
        HnmoGuildsActionHandlerPlugIn B881B153-D959-B949-BCC1-E73094BE5BC5 F5:13 106.3.Invariant - C1
        HnmoGuildsRequestHandlerPlugIn 5A21F241-85F2-9342-AB85-7641BE615788 F5:11 106.3.Invariant - C1
        HnmoItemStackCommandHandlerPlugIn BD36AA6C-CFEA-CC49-B192-7322103B8928 F5:50 106.3.Invariant - C1
        HnmoJewelBankCommandHandlerPlugIn DB462DCD-C2CA-9846-8805-DBABB34D88B6 F5:3A 106.3.Invariant - C1
        HnmoLeftoversCommandHandlerPlugIn 71CD340F-2E22-7144-949B-08013EB9ECE4 F5:40 106.3.Invariant - C1
        HnmoLuckyNumberCommandHandlerPlugIn 75A7D8D4-675C-7C44-8648-3E79622C185E F5:34 106.3.Invariant - C1
        HnmoMarketCommandHandlerPlugIn 418B3C24-F2E0-724A-B69C-79ABFD466677 F5:38 106.3.Invariant - C1
        HnmoMarriageCommandHandlerPlugIn 76940EAC-8186-1540-B707-86C69455A64B F5:36 106.3.Invariant - C1
        HnmoMissionsActionHandlerPlugIn 36C5135E-1E2A-A540-A084-9382336FDB83 F5:0A 106.3.Invariant - C1
        HnmoMissionsRequestHandlerPlugIn 601637DF-64EB-CE4F-A49B-8CDDCB384A5B F5:08 106.3.Invariant - C1
        HnmoMountChainCommandHandlerPlugIn 2CE7890B-8431-9841-B473-E8DD22EC07D4 F5:42 106.3.Invariant - C1
        HnmoWorldBossesRequestHandlerPlugIn F5B00002-0000-4000-8000-000000000001 F5:0B - - C1
        HnmoWorldBossesActionHandlerPlugIn F5B00002-0000-4000-8000-000000000002 F5:0D - - C1
        HnmoOnboardingRequestHandlerPlugIn F5B00002-0000-4000-8000-000000000003 F5:0E - - C1
        HnmoOnboardingActionHandlerPlugIn F5B00002-0000-4000-8000-000000000004 F5:10 - - C1
        HnmoTopRacesRequestHandlerPlugIn F5B00002-0000-4000-8000-000000000005 F5:17 - - C1
        HnmoTopRacesActionHandlerPlugIn F5B00002-0000-4000-8000-000000000006 F5:19 - - C1
        HnmoResetsRequestHandlerPlugIn F5B00002-0000-4000-8000-000000000007 F5:1D - - C1
        HnmoResetsActionHandlerPlugIn F5B00002-0000-4000-8000-000000000008 F5:1F - - C1
        HnmoTicketLoginHandlerPlugIn F5B00002-0000-4000-8000-000000000009 F5:24 - - C1
        HnmoVipRequestHandlerPlugIn F5B00002-0000-4000-8000-00000000000A F5:25 - - C1
        HnmoMuunCommandHandlerPlugIn F5B00002-0000-4000-8000-00000000000B F5:2B - - C1
        HnmoTopUpMilestonesCommandHandlerPlugIn F5B00002-0000-4000-8000-00000000000C F5:30 - - C1
        HnmoTimetableCommandHandlerPlugIn F5B00002-0000-4000-8000-00000000000D F5:32 - - C1
        HnmoSeasonPlanRequestHandlerPlugIn F5B00002-0000-4000-8000-00000000000E F5:3E - - C1
        HnmoPartyOptionsCommandHandlerPlugIn F5B00002-0000-4000-8000-00000000000F F5:44 - - C1
        HnmoRankingCommandHandlerPlugIn F5B00002-0000-4000-8000-000000000010 F5:46 - - C1
        HnmoTeleportNpcCommandHandlerPlugIn F5B00002-0000-4000-8000-000000000011 F5:4A - - C1
        HnmoVaultPageCommandHandlerPlugIn F5B00002-0000-4000-8000-000000000012 F5:4E - - C1
        HnmoUltimateAutoPlayRequestHandlerPlugIn F5B00002-0000-4000-8000-000000000013 F5:56 - - C1
        HnmoSeasonNineClientRequestHandlerPlugIn F5B00002-0000-4000-8000-000000000014 F5:58 - - C1
        HnmoPentagramCommandHandlerPlugIn F5B00002-0000-4000-8000-000000000015 F5:5B - - C1
        HnmoAutoErrorReportHandlerPlugIn F5B00002-0000-4000-8000-000000000016 F5:60 - - C1
        HnmoGremoryCaseRequestHandlerPlugIn F5B00002-0000-4000-8000-000000000017 F5:61 - - C1
        HnmoGremoryCaseClaimHandlerPlugIn F5B00002-0000-4000-8000-000000000018 F5:63 - - C1
        HnmoMatchingCommandHandlerPlugIn F5B00002-0000-4000-8000-000000000019 F5:67 - - C1
        HnmoStoreSearchRequestHandlerPlugIn F5B00002-0000-4000-8000-00000000001A F5:6A - - C1
        CashShopPricesShownHandlerPlugIn F5B00003-0000-4000-8000-000000000001 D2:0E - - C1
        HnmoAccountLanguageHandlerPlugIn F5B00003-0000-4000-8000-000000000002 F5:6E - - C1
        HnmoCharacterValuesRequestHandlerPlugIn F5B00003-0000-4000-8000-000000000003 F5:6F - - C1
        HnmoClientDeviceHandlerPlugIn F5B00003-0000-4000-8000-000000000004 F5:70 - - C1
        ResetCharacterPointHandlerPlugIn 9F3A7B12-4C81-4E5D-9A20-6B1D8C4E5F02 F2 - - C1
        HnmoMuRummyCommandHandlerPlugIn F5B00002-0000-4000-8000-00000000001B F5:6C - - C1
        """;

    /// <summary>Everything which decides whether a handler gets a packet, and the id under which its settings are stored.</summary>
    [Test]
    public void Handlers()
    {
        var types = typeof(RemotePlayer).Assembly.GetTypes()
            .Where(x => !x.IsAbstract && x.IsAssignableTo(typeof(IPacketHandlerPlugInBase)) && x.GetCustomAttribute<PlugInAttribute>() is not null)
            .Select(Describe).Order(StringComparer.Ordinal);
        Assert.That(types, Is.EqualTo(Catalog.Split('\n').Select(x => x.Trim()).Order(StringComparer.Ordinal)));
    }

    private static string Describe(Type type)
    {
        var handler = (IPacketHandlerPlugInBase)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(type);
        var group = type.GetCustomAttribute<BelongsToGroupAttribute>(false)?.GroupKey;
        Assert.That(handler is ISubPacketHandlerPlugIn, Is.EqualTo(group is not null), type.Name);
        return string.Join(
            ' ',
            type.Name,
            type.GetCustomAttribute<GuidAttribute>()!.Value.ToUpperInvariant(),
            (group is null ? string.Empty : $"{group:X2}:") + handler.Key.ToString("X2", CultureInfo.InvariantCulture),
            Describe(type.GetCustomAttribute<MinimumClientAttribute>(false)?.Client),
            Describe(type.GetCustomAttribute<MaximumClientAttribute>(false)?.Client),
            handler.IsEncryptionExpected ? "C3" : "C1");
    }

    private static string Describe(ClientVersion? version) => version is { } client ? $"{client.Season}.{client.Episode}.{client.Language}" : "-";
}
