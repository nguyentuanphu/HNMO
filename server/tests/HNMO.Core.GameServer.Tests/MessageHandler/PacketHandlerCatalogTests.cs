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
        HitHandlerPlugIn 698B8DB9-472A-42DD-BDFE-F6B4BA45595E 11 1.0.English - C1
        HitHandlerPlugIn075 8C904AEB-1A8C-456D-9BC1-8CE44B8E3794 15 - - C1
        LogInHandlerPlugIn 4A816FE5-809B-4D42-AF9F-1929FABD3295 F1:01 - - C3
        LogInOutGroup 8590FE8B-2F75-4189-8972-ED8F63B8BF22 F1 - - C1
        LogOutByCheatDetectionHandlerPlugIn AE611B1E-3E3D-4189-B39C-79696D27BFBD F1:03 - - C3
        LogOutHandlerPlugIn 84108668-70A0-42F6-AA80-B43757F12836 F1:02 - - C3
        PingHandlerPlugIn 5EC0FCA3-726B-45CA-A696-BB94FF7E7497 0E - - C3
        PingResponseHandlerPlugIn 27A54C91-5F47-4B83-8C40-29B9D4715E01 71 - - C1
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
