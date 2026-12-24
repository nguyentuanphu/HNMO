// <copyright file="PlugInPointIdTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.PlugIns;

using HNMO.Core.PlugIns;
using HNMO.GameLogic.Administration;
using HNMO.GameLogic.PlayerActions.Items.ItemRegistration;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.AnimationCounters;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.PlugIns.PeriodicTasks;

/// <summary>Tests that the plug-in points have the ids of the contract.</summary>
[TestFixture]
internal class PlugInPointIdTests
{
    private static readonly Dictionary<Type, string> Ids = new()
    {
        [typeof(ICashShopPackageBoughtPlugIn)] = "F6F3ABA9-30BC-488A-A65B-8F5E4AB0BA04",
        [typeof(ICashShopPackageBuyingPlugIn)] = "9A049232-237A-440F-A624-DB5198B0EA12",
        [typeof(ICashShopProductDeliveryPlugIn)] = "20903A72-1358-4AB7-A338-DB44E79EB656",
        [typeof(IMovementStateResetPlugIn)] = "B8ED165D-4A63-4D24-864B-738673D82A95",
        [typeof(ISpeedHackCheatCheckPlugIn)] = "F01BEF4A-32EE-4D56-BEB0-BE503B748DC7",
        [typeof(IWalkRequestValidationPlugIn)] = "90D91C0D-5E7D-4908-A9C6-D18A4C4EEA04",
        [typeof(IMiniGameEntranceOpenedPlugIn)] = "52AC710D-905B-497C-B820-1C9D022AAE3D",
        [typeof(IMiniGameStartedPlugIn)] = "38D44383-179F-4271-932B-3B83CA3ABCB8",
        [typeof(IInvasionStartedPlugIn)] = "027BE944-C349-4538-9FE7-7097337CE878",
        [typeof(IInvasionEndedPlugIn)] = "34D3F779-A173-4DCE-A3EA-58AC72274C7E",
        [typeof(IMiniGameEndedPlugIn)] = "FFB2B5E3-DF02-43FB-A713-7FAB7EDFEE0A",
        [typeof(IAttackableGotHitPlugIn)] = "4FD59298-0424-4F93-83E5-290C8E7EB5E5",
        [typeof(IAttackableGotKilledPlugIn)] = "89CC1180-8FB4-4194-B895-D1F8D88124F9",
        [typeof(IAttackableMovedPlugIn)] = "ABD191BC-AEA2-4308-8EAA-CAF0A0D6B46B",
        [typeof(IPlayerStateChangingPlugIn)] = "DF9A11EE-6494-48BD-9B04-9413A24DF0D7",
        [typeof(IPlayerKillPenaltyExemptionPlugIn)] = "5E2B8C41-7D93-4A06-B1F8-3C6A9E0D4B72",
        [typeof(ICharacterLevelUpPlugIn)] = "049D9A94-504B-4BED-9DC9-13793F8AC7E4",
        [typeof(ICharacterMasterLevelUpPlugIn)] = "4F63B5A9-2E4E-4F0F-8A6B-19B7A9E1D4C3",
        [typeof(IChatMessageReceivedPlugIn)] = "026BF30C-6602-444E-862C-FAE19308E5EA",
        [typeof(IWhisperMessageReceivedPlugIn)] = "A4BA9FA4-AEDA-49D2-800C-139639C3D901",
        [typeof(IChatMessageSentPlugIn)] = "2CD21C08-8C0E-4534-A6C4-730FE77A9427",
        [typeof(IChatCommandPlugIn)] = "6CABB847-AE91-4F2B-9FD2-296990950EA3",
        [typeof(IExperienceCalculationPlugIn)] = "35B0F1F6-EE79-4C0E-9C5C-6A9E0F8DCB70",
        [typeof(IPlayerGainedExperiencePlugIn)] = "D5A0F2F1-3C1E-4E60-9E8B-59A6EF8A0C21",
        [typeof(IMonsterItemDroppedPlugIn)] = "0AA658CC-0716-455E-800F-7275EEAD6752",
        [typeof(IGuildCreatingPlugIn)] = "2D7F5B19-E863-4C21-8A4D-9F0C3E6B7D58",
        [typeof(IGuildJoinRequestingPlugIn)] = "8E4A1D63-2C95-4B07-A3F8-6D2B9E5C1A70",
        [typeof(IGuildRelationshipChangingPlugIn)] = "C61E8A4F-5D30-4B92-B7E5-1A9D4C2F8E06",
        [typeof(IPartyRequestingPlugIn)] = "5B9E2C81-4A37-4F60-9D12-8C3E7A1B6F24",
        [typeof(IMonsterItemDropPlugIn)] = "2E90D8A9-96BD-41FF-82B9-7A9D97CE817E",
        [typeof(IMonsterMoneyDroppedPlugIn)] = "6F2B8C1D-5E4A-4F9B-A3D7-0C1E2B3A4D5F",
        [typeof(IPlayerSpawnGateSelectionPlugIn)] = "9E5A0B4C-6D71-4E28-9F2A-1D3B7C8E0A56",
        [typeof(IPeriodicTaskPlugIn)] = "A890CEB1-6EA7-49A1-8099-6FF52D33DC64",
        [typeof(IObjectAddedToMapPlugIn)] = "8EE3E80E-C8FD-4857-B8C6-C7CFFC8DA702",
        [typeof(IObjectRemovedFromMapPlugIn)] = "400CF19E-8EC2-49F0-80A1-F6E89ADD26DC",
        [typeof(IFeaturePlugIn)] = "D786314A-4168-4FCF-93F8-A350AD0E752E",
        [typeof(IItemMovingPlugIn)] = "B652F4DF-6BE9-430E-BD83-DD5FBB1228D2",
        [typeof(IItemMovedPlugIn)] = "DA6AD004-9343-423A-A669-F4DC2CCE3CA1",
        [typeof(IItemStackedPlugIn)] = "FCDE60E9-6183-4833-BF59-CE907F9EECCD",
        [typeof(IItemSoldToMerchantPlugIn)] = "42107B17-0C86-4163-A80F-88CEE929CE3F",
        [typeof(IItemSoldToOtherPlayerPlugIn)] = "5899A530-FC78-4A6E-82EB-7267A95107D6",
        [typeof(IItemConsumeHandlerPlugIn)] = "420FB26E-CE78-4942-8589-3A416EF4E31F",
        [typeof(IItemRegistrationStrategy)] = "182FC652-3277-4CDB-8BA8-DE70311E67C0",
        [typeof(IPlayerAttackRestrictionPlugIn)] = "9130ECFA-9916-4074-92DC-5AEA17BC4F1A",
        [typeof(IWarpGateEnteringPlugIn)] = "3F6C2B1E-9A47-4D8B-B5E2-7C0D1A9E4F36",
        [typeof(IPingCheckPlugIn)] = "B3A4C5D6-E7F8-4A9B-8C0D-1E2F3A4B5C6D",
        [typeof(ICharacterCreatedPlugIn)] = "B5588572-A324-4A94-9644-4DC3C8FEA4A4",
        [typeof(ICharacterDeletedPlugIn)] = "566F8E98-D4A3-40AD-B2EF-1B8359259B7A",
        [typeof(IItemDropPlugIn)] = "EDB62A52-96BA-4ACA-9355-244834D53437",
        [typeof(INpcTalkStartedPlugIn)] = "3F7C2A90-6B1E-4D58-9A24-E81C05B7D3F6",
        [typeof(IPlayerTalkToNpcPlugIn)] = "95E5446D-10D9-4399-BF98-D32808D2BBD1",
        [typeof(ITargetedSkillPlugin)] = "744CD623-1811-46EE-ABB2-2E9C016F0102",
        [typeof(ISkillAnimationCounterStrategy)] = "09DE8B97-7398-4AC6-8981-5E3D9AB77C9E",
        [typeof(IAreaSkillPlugIn)] = "BAE1E31E-08EA-4B77-BE0E-89DECD9EAA29",
        [typeof(IPeriodicMiniGameStartPlugIn)] = "D88FFCCF-5C57-49E0-8E05-1C75A95A9AF2",
        [typeof(IWalkStepPlugIn)] = "E89F3D6D-5C1D-4B3C-8E5B-2C1D9A7F4A61",
        [typeof(IAttackSpeedCheckPlugIn)] = "6E2D7A1B-5C3F-4F0E-9B7A-1D2C3E4F5A6B",
        [typeof(IPlayerStateChangedPlugIn)] = "7AB20179-753F-423C-94F7-16DB03D4D046",
        [typeof(IItemConsumingPlugIn)] = "73BB132C-F5E1-4A38-9FD8-370ABD4CD856",
        [typeof(IItemConsumedPlugIn)] = "C6407782-58C7-460D-B01D-CA6D15C742E1",
        [typeof(IItemDestroyedPlugIn)] = "C001640F-4630-45E2-9EA3-C574B62E7738",
        [typeof(IItemBoughtFromMerchantPlugIn)] = "57AB1E67-5330-441C-8B9F-F9F3AF65E5BA",
        [typeof(INpcItemPurchasePlugIn)] = "8C3F5A27-6E1D-4B90-A4C2-7D9E0B1F3A65",
        [typeof(IExternalChatMessageReceivedPlugIn)] = "CC5DC7AF-9896-40DB-8BBA-1FAA935521AB",
        [typeof(IItemCraftedPlugIn)] = "5E2B7C41-8A93-4D6F-B1E0-3C7A9F24D815",
        [typeof(IMoneyPickedUpPlugIn)] = "9C4D1E73-2F58-4B0A-A6E9-7D3B5C81F042",
        [typeof(IAreaSkillTargetFilter)] = "CD813E47-A926-48E1-A63F-9A80121CDBE9",
        [typeof(IItemTradedToOtherPlayerPlugIn)] = "30DC381B-3A32-4824-8A47-A24B985C3C62",
        [typeof(IPlayerTeleportRestrictionPlugIn)] = "54B6C467-417E-48A4-A3F2-C2345E8BCA29",
        [typeof(IAdminOperationPlugIn)] = "66D17990-86E4-4665-B91A-39905F54F168",
        [typeof(ICastleSiegeStateChangedPlugIn)] = "FD8B1313-F26E-4D12-9A7D-71DAFBB30880",
    };

    /// <summary>Every plug-in point has its id.</summary>
    [Test]
    public void Ids_AreFixed()
    {
        var points = typeof(IWalkStepPlugIn).Assembly.GetTypes().Where(x => x.IsDefined(typeof(PlugInPointAttribute), false));
        Assert.That(points.ToDictionary(x => x, x => x.GUID), Is.EquivalentTo(Ids.ToDictionary(x => x.Key, x => Guid.Parse(x.Value))));
    }
}
