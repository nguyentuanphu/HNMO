// <copyright file="Batch8PentagramHandlerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests.MessageHandler;

using System.Text;
using System.Text.Json;
using HNMO.GameLogic;
using HNMO.GameLogic.Pentagram;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Views;
using HNMO.GameServer.MessageHandler.Originals;
using HNMO.GameServer.Tests.RemoteView;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Verifies F5:5B dispatches real Pentagram commands and emits live F5:5C snapshots on Season 9.</summary>
[TestFixture]
internal class Batch8PentagramHandlerTests : HandlerTestBase
{
    /// <summary>Refresh and Equip via C1 F5:5B emit enabled: true with populated pentagram arrays.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PentagramHandlerDispatchesRefreshAndEquipAsync()
    {
        this.World.Realm = RealmKind.SeasonNine;
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(new SeasonNineSystemsPlugIn
        {
            Configuration = new() { Enabled = true, SeasonNineOnly = true, PentagramEnabled = true },
        });
        await this.EnterAsync(Extended).ConfigureAwait(false);

        var slotType = new Model.ItemSlotType { Id = Guid.NewGuid() };
        slotType.ItemSlots.Add(EquipmentSlots.PentagramSlot);
        var pentDef = new Model.ItemDefinition
        {
            Id = Guid.NewGuid(),
            Group = 12,
            Number = 200,
            Width = 1,
            Height = 1,
            Durability = 10,
            ItemSlot = slotType,
        };
        var pentItem = ModelBuilder.Item(pentDef);
        pentItem.PentagramElement = (byte)PentagramElement.Fire;
        await this.Player.Inventory!.AddItemAsync(20, pentItem).ConfigureAwait(false);

        // Refresh (Action = 0)
        var refresh = await this.SendAsync("C1 F5 5B 00 00 00 00 00 00 00").ConfigureAwait(false);
        Assert.That(refresh, Has.Count.EqualTo(1));
        Assert.That((refresh[0][3], refresh[0][4]), Is.EqualTo(((byte)0xF5, (byte)0x5C)));
        using (var doc = JsonDocument.Parse(Encoding.UTF8.GetString(refresh[0][5..]).TrimEnd('\0')))
        {
            Assert.That(doc.RootElement.GetProperty("enabled").GetBoolean(), Is.True);
            Assert.That(doc.RootElement.GetProperty("pentagrams").GetArrayLength(), Is.EqualTo(1));
        }

        // Equip from slot 20 (Action = 1, Slot = 20 = 0x14)
        var equip = await this.SendAsync("C1 F5 5B 01 14 00 00 00 00 00").ConfigureAwait(false);
        Assert.That(equip, Has.Count.EqualTo(1));
        using (var doc = JsonDocument.Parse(Encoding.UTF8.GetString(equip[0][5..]).TrimEnd('\0')))
        {
            Assert.That(doc.RootElement.GetProperty("enabled").GetBoolean(), Is.True);
            Assert.That(doc.RootElement.GetProperty("ok").GetBoolean(), Is.True);
            Assert.That(doc.RootElement.GetProperty("equipped").GetArrayLength(), Is.EqualTo(1));
        }
    }
}
