// <copyright file="WebServerCoverage106To119Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HNMO.Network.Packets.ServerToClient;
using HNMO.Web.AdminPanel.Services.BotAccounts;

/// <summary>Behavioral tests for server coverage audit row 107 in <c>HNMO.Web.Tests</c>.</summary>
[TestFixture]
public class WebServerCoverage106To119Tests
{
    private static readonly MethodInfo ReadLongMethod = typeof(BotAccountClient)
        .GetMethod("ReadLong", BindingFlags.Instance | BindingFlags.NonPublic)!;

    /// <summary>Row 107: <see cref="BotAccountClient"/> <c>ReadLong</c> updates inventory list count and store item count.</summary>
    [Test]
    public void Row107_BotAccountClient_ReadLong_UpdatesInventoryAndStoreCounts()
    {
        var client = (BotAccountClient)RuntimeHelpers.GetUninitializedObject(typeof(BotAccountClient));
        var storagesField = typeof(BotAccountClient).GetField("_storages", BindingFlags.Instance | BindingFlags.NonPublic)!;
        storagesField.SetValue(client, Activator.CreateInstance(storagesField.FieldType));

        // 0xF3 CharacterInventory with 0 items -> increments _inventoryLists
        ReadLongMethod.Invoke(client, [new byte[] { 0xC2, 0x00, 0x06, 0xF3, CharacterInventory.SubCode, 0x00 }, (byte)0xF3]);
        var invLists = (int)typeof(BotAccountClient).GetField("_inventoryLists", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(client)!;
        Assert.That(invLists, Is.EqualTo(1));

        // 0x3F PlayerShopItemListExtended with 3 items -> sets _storeItems = 3
        var shopPacket = new byte[55];
        shopPacket[0] = 0xC2;
        shopPacket[1] = 0x00;
        shopPacket[2] = 55;
        shopPacket[3] = 0x3F;
        shopPacket[4] = PlayerShopItemListExtended.SubCode;
        shopPacket[54] = 3;
        ReadLongMethod.Invoke(client, [shopPacket, (byte)0x3F]);
        var storeItems = (int)typeof(BotAccountClient).GetField("_storeItems", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(client)!;
        Assert.That(storeItems, Is.EqualTo(3));
    }
}
