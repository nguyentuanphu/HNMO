// <copyright file="Batch59StoreSearchHandlerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests.MessageHandler;

using System.Text;
using System.Text.Json;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerShopCurrencies;
using HNMO.GameServer.MessageHandler.Originals;
using HNMO.GameServer.Tests.RemoteView;
using Model = HNMO.Persistence.BasicModel;

/// <summary>End-to-end F5:6A handler tests for live personal store search.</summary>
[TestFixture]
internal sealed class Batch59StoreSearchHandlerTests : HandlerTestBase
{
    /// <summary>F5:6A returns structured error for too-short query, matching entries for valid query, and cooldown error on immediate repeat.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task StoreSearchHandlerReturnsStructuredValidationMatchAndCooldownAsync()
    {
        this.World.Realm = RealmKind.SeasonSix;
        var swordDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 0, Number = 1, Name = "Short Sword||vi=Kiếm Ngắn", Width = 1, Height = 1, Durability = 20, IsActive = true };
        this.World.Configuration.Items.Add(swordDef);
        await this.EnterAsync(Extended).ConfigureAwait(false);
        this.World.Players.Add(this.Player);
        this.Player.Account!.LanguageIsoCode = "en";
        this.Player.SelectedCharacter!.StoreName = "My Store";
        this.Player.ShopStorage!.StoreOpen = true;

        var sword = this.Player.PersistenceContext.CreateNew<Model.Item>();
        sword.Definition = swordDef;
        sword.Level = 7;
        sword.Durability = 20;
        ShopPrice.Set(sword, new ShopPrice(1234));
        Assert.That(await this.Player.ShopStorage.AddItemAsync(sword).ConfigureAwait(false), Is.True);

        var handler = new HnmoStoreSearchRequestHandlerPlugIn();

        // 1) Too-short query returns ok=false, error="queryLength", items=[].
        using (var shortDoc = await this.SendSearchAsync(handler, "a").ConfigureAwait(false))
        {
            var root = shortDoc.RootElement;
            Assert.Multiple(() =>
            {
                Assert.That(root.GetProperty("ok").GetBoolean(), Is.False);
                Assert.That(root.GetProperty("error").GetString(), Is.EqualTo("queryLength"));
                Assert.That(root.GetProperty("items").GetArrayLength(), Is.Zero);
                Assert.That(root.GetProperty("entries").GetArrayLength(), Is.Zero);
            });
        }

        // 2) Valid query returns structured match with upgraded name, coordinates, sellerId, price, and currency.
        using (var okDoc = await this.SendSearchAsync(handler, "Kiếm").ConfigureAwait(false))
        {
            var root = okDoc.RootElement;
            Assert.Multiple(() =>
            {
                Assert.That(root.GetProperty("ok").GetBoolean(), Is.True);
                Assert.That(root.GetProperty("total").GetInt32(), Is.EqualTo(1));
                Assert.That(root.GetProperty("partial").GetBoolean(), Is.False);
                Assert.That(root.GetProperty("truncated").GetBoolean(), Is.False);
                var entry = root.GetProperty("entries")[0];
                Assert.That(entry.GetProperty("name").GetString(), Is.EqualTo("Short Sword +7"));
                Assert.That(entry.GetProperty("price").GetInt32(), Is.EqualTo(1234));
                Assert.That(entry.GetProperty("currency").GetString(), Is.EqualTo("Zen"));
                Assert.That(entry.GetProperty("sellerId").GetUInt16(), Is.EqualTo(this.Player.Id));
                Assert.That(entry.GetProperty("storeName").GetString(), Is.EqualTo("My Store"));
            });
        }

        // 3) Immediate repeat hits 2-second cooldown.
        using (var cdDoc = await this.SendSearchAsync(handler, "Sword").ConfigureAwait(false))
        {
            Assert.Multiple(() =>
            {
                Assert.That(cdDoc.RootElement.GetProperty("ok").GetBoolean(), Is.False);
                Assert.That(cdDoc.RootElement.GetProperty("error").GetString(), Is.EqualTo("cooldown"));
            });
        }
    }

    private async Task<JsonDocument> SendSearchAsync(HnmoStoreSearchRequestHandlerPlugIn handler, string query)
    {
        var queryBytes = Encoding.UTF8.GetBytes(query);
        var packet = new byte[4 + queryBytes.Length + 1];
        packet[0] = 0xC1;
        packet[1] = (byte)packet.Length;
        packet[2] = 0xF5;
        packet[3] = 0x6A;
        queryBytes.CopyTo(packet.AsSpan(4));

        this.Connection.TakePackets();
        await handler.HandlePacketAsync(this.Player, packet.AsMemory()).ConfigureAwait(false);
        var frame = this.Connection.TakePackets().First(f => f[3] == 0xF5 && f[4] == 0x6B);
        return JsonDocument.Parse(Encoding.UTF8.GetString(frame[5..]).TrimEnd('\0'));
    }
}
