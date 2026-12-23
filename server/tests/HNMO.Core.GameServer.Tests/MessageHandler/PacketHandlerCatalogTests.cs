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
        AnimationHandlerPlugIn 5CF7FA95-5CA2-4E14-BB08-4B64250A8EE8 18 - - C1
        BuyNpcItemHandlerPlugIn 7C7A0944-341B-4CDF-A9B2-010C0C95FA41 32 - - C3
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
        ChatMessageHandlerPlugIn EDECCEC6-9DC7-499F-8658-EAF94498BDEE 00 - - C1
        CloseNpcDialogHandlerPlugIn ECB920E3-ECA7-4F40-A453-BDEE67E1DABF 31 - - C1
        ConsumeItemHandlerPlugIn 53992288-0D11-49DF-98A3-2912B7616558 26 5.0.Invariant - C3
        ConsumeItemHandlerPlugIn075 04F05526-C88A-4E3A-A872-B9103524AD38 26 - - C1
        CraftingDialogCloseRequestHandlerPlugIn 1857513C-D09C-4E03-8BF4-F4EAD19EA60F 87 - - C1
        DropItemHandlerPlugIn B79BC453-74A0-4EEA-8BC3-014D737AAA88 23 - - C3
        GoldenArcherWindowExitHandlerPlugIn ED982BA5-39A0-449D-BB11-4BD31C77926A 97 0.90.Invariant - C1
        GoldenArcherWindowHandlerPlugIn F68AFB2B-CEE0-420E-89F2-30694045ED45 95 0.90.Invariant - C1
        HitHandlerPlugIn 698B8DB9-472A-42DD-BDFE-F6B4BA45595E 11 1.0.English - C1
        HitHandlerPlugIn075 8C904AEB-1A8C-456D-9BC1-8CE44B8E3794 15 - - C1
        ItemMoveExtendedHandlerPlugIn F68AFB2B-CEE0-420E-89F2-30694045ED46 24 106.3.Invariant - C3
        ItemMoveHandlerPlugIn C499C596-7711-4971-BC83-7ABD9E6B5553 24 - - C3
        ItemRepairHandlerPlugIn 85B4A195-C90C-47F8-BAE2-833B5D2EF398 34 1.0.Invariant - C3
        ItemRepairHandlerPlugIn075 A7F3C8E2-4B19-4D6E-9C01-2F5E8A3B7D41 34 0.75.Invariant - C1
        JewelMixHandlerPlugIn D6067475-A910-488D-8450-9310AE394C47 BC - - C1
        LogInHandlerPlugIn 4A816FE5-809B-4D42-AF9F-1929FABD3295 F1:01 - - C3
        LogInOutGroup 8590FE8B-2F75-4189-8972-ED8F63B8BF22 F1 - - C1
        LogOutByCheatDetectionHandlerPlugIn AE611B1E-3E3D-4189-B39C-79696D27BFBD F1:03 - - C3
        LogOutHandlerPlugIn 84108668-70A0-42F6-AA80-B43757F12836 F1:02 - - C3
        PickupItemHandlerPlugIn 8BCB9D85-95AE-4611-AE64-E9CC801EC647 22 0.97.Invariant - C3
        PickupItemHandlerPlugIn075 185512C3-F5B7-489F-A1C1-DF07146560A4 22 0.75.Invariant - C1
        PingHandlerPlugIn 5EC0FCA3-726B-45CA-A696-BB94FF7E7497 0E - - C3
        PingResponseHandlerPlugIn 27A54C91-5F47-4B83-8C40-29B9D4715E01 71 - - C1
        PlayerShopBuyRequestPacketHandlerPlugIn F5B72F91-9651-433D-AC23-5898B950A09B 3F:06 - - C3
        PlayerShopClosePacketHandlerPlugIn 3DD40F3A-37FA-4694-80FB-BF71B454D98E 3F:03 - - C3
        PlayerShopOpenPacketHandlerPlugIn 6997E1D3-B722-40AE-8F71-A65BB4377529 3F:02 - - C3
        PlayerShopRequestItemListPacketHandlerPlugIn 5A87AD36-1778-4CA4-AE08-B7BC12135C1B 3F:05 - - C3
        PlayerShopSetItemPriceExtendedPacketHandlerPlugIn E7528764-B648-43D1-A8B4-FD167CD3EF6F 3F:09 106.3.Invariant - C3
        PlayerShopSetItemPricePacketHandlerPlugIn 0E78ADBD-4B3D-4D3E-B5B1-34FA66BFC854 3F:01 - - C3
        RemoveVaultPinPlugIn 55ED4BC4-516F-490E-A065-B0150F2BD939 83:02 - - C1
        SellItemToNpcHandlerPlugIn 8BBF8737-8731-4975-BAA8-E14F77451B85 33 - - C3
        SetVaultPinPlugIn A4C4CD69-6E28-4088-B533-CD63589D3CCA 83:01 - - C1
        StoreHandlerGroupPlugIn 8C6DBAB0-FED6-4F4C-9924-6243FEB4E1F2 3F - - C1
        TalkNpcHandlerPlugIn B196FD5E-706D-41A2-BA07-72A3B184151D 30 1.0.Invariant - C3
        TalkNpcHandlerPlugIn075 61732821-5881-41C1-931D-88CFE2A075FE 30 - 0.99.Invariant C1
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
