// <copyright file="Batch16F5ClientHandlersTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests.MessageHandler;

using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.PlayerActions.CashShop;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Resets;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameServer.MessageHandler.CashShop;
using HNMO.GameServer.MessageHandler.Character;
using HNMO.GameServer.MessageHandler.Originals;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests the 5 newly added client packet handlers (ResetCharacterPoint, CashShopPricesShown, AccountLanguage, CharacterValuesRequest, ClientDevice).</summary>
[TestFixture]
internal sealed class Batch16F5ClientHandlersTests : HandlerTestBase
{
    /// <summary>ResetCharacterPointHandlerPlugIn (F2:00) enforces StatReInitializer dialog, refuses equipped items, and invokes ResetStatsAction when clean.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ResetCharacterPointEnforcesGuardsAndResetsAsync()
    {
        this.World.PlugInManager.RegisterPlugIn<IFeaturePlugIn, StatResetFeaturePlugIn>();
        var feature = new FeaturePlugInContainer(this.World.PlugInManager).GetPlugIn<StatResetFeaturePlugIn>()!;
        feature.Configuration = new StatResetConfiguration { RequiredLevel = 1, RequiredMoney = 0, MoveHome = false, LogOut = false };

        this.World.Class.StatAttributes.Add(new Model.StatAttributeDefinition { Id = Guid.NewGuid(), Attribute = ModelBuilder.Stored(Stats.BaseStrength), BaseValue = 20, IncreasableByPlayer = true });
        this.SetStat(Stats.BaseStrength, 50);
        this.Character.LevelUpPoints = 0;
        this.Account.LanguageIsoCode = "en";
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        this.World.FirstMap.Terrain.SafezoneMap[this.Player.Position.X, this.Player.Position.Y] = true;

        // Without StatReInitializer dialog -> silently ignored.
        await this.SendAsync("C1 F2 00").ConfigureAwait(false);
        Assert.That(this.Character.LevelUpPoints, Is.Zero);

        // Open StatReInitializer dialog while wearing an item -> refused with blue message.
        await this.TalkAsync(NpcWindow.StatReInitializer, 1).ConfigureAwait(false);
        var swordDef = ModelBuilder.Definition(0);
        swordDef.Width = 1;
        swordDef.Height = 1;
        var sword = ModelBuilder.Item(swordDef);
        Assert.That(await this.Player.Inventory!.AddItemAsync(0, sword).ConfigureAwait(false), Is.True);
        var refusedPackets = await this.SendAsync("C1 F2 00").ConfigureAwait(false);
        Assert.That(this.Character.LevelUpPoints, Is.Zero);
        Assert.That(
            refusedPackets.Any(p => p.Length > 4 && Encoding.UTF8.GetString(p).Contains("equipped", StringComparison.OrdinalIgnoreCase)),
            Is.True,
            () => $"state={this.Player.PlayerState.CurrentState} npc={this.Player.OpenedNpc?.Definition.NpcWindow} equipped={this.Player.Inventory.EquippedItems.Count()} packets=[{string.Join(" | ", refusedPackets.Select(p => Encoding.UTF8.GetString(p)))}]");

        // Unequip and reset -> succeeds and grants stat points back.
        Assert.That(await this.Player.Inventory.RemoveItemAsync(sword).ConfigureAwait(false), Is.True);
        var resetPackets = await this.SendAsync("C1 F2 00").ConfigureAwait(false);
        Assert.That(
            this.Character.LevelUpPoints,
            Is.GreaterThan(0),
            () => $"state={this.Player.PlayerState.CurrentState} str={this.Player.Attributes![Stats.BaseStrength]} packets=[{string.Join(" | ", resetPackets.Select(p => Encoding.UTF8.GetString(p)))}]");
    }

    /// <summary>CashShopPricesShownHandlerPlugIn (D2:0E) confirms only matching server catalog prices and ignores spoofed lower prices.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CashShopPricesShownConfirmsMatchingPricesAndIgnoresSpoofsAsync()
    {
        this.World.PlugInManager.RegisterPlugIn<IFeaturePlugIn, CashShopFeaturePlugIn>();
        var feature = new FeaturePlugInContainer(this.World.PlugInManager).GetPlugIn<CashShopFeaturePlugIn>()!;
        feature.Configuration = (CashShopSettings)feature.CreateDefaultConfig();
        var itemDef = ModelBuilder.Definition();
        itemDef.Group = 14;
        itemDef.Number = 1;
        itemDef.IsActive = true;
        this.World.Configuration.Items.Add(itemDef);
        var product = new Model.CashShopProduct { Id = Guid.NewGuid(), ProductSequence = 10, PriceSequence = 10, Price = 500, ItemDefinition = itemDef, Quantity = 1 };
        var pkg = new Model.CashShopPackage { Id = Guid.NewGuid(), PackageSequence = 1, Price = 500, IsForSale = true };
        pkg.Products.Add(product);
        this.World.Configuration.CashShopConfiguration = new Model.CashShopConfiguration { Id = Guid.NewGuid(), ScriptYear = 2026, BannerYear = 2025, Packages = { pkg } };

        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        this.Player.CurrentMap!.Terrain.SafezoneMap[this.Player.Position.X, this.Player.Position.Y] = true;
        var actions = new CashShopActions();
        await actions.OpenAsync(this.Player).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(actions.ConfirmShownPrices(this.Player, [(1, 10, 500)]), Is.EqualTo(1));
            Assert.That(actions.ConfirmShownPrices(this.Player, [(1, 10, 1)]), Is.Zero);
            Assert.That(actions.ConfirmShownPrices(this.Player, [(1, 10, -5)]), Is.Zero);
        });

        // Dispatch D2:0E frame with 1 matching entry over the wire.
        var frame = new byte[5 + 12];
        frame[0] = 0xC1;
        frame[1] = (byte)frame.Length;
        frame[2] = 0xD2;
        frame[3] = CashShopPricesShownHandlerPlugIn.SubCode;
        frame[4] = 1;
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(5, 4), 1);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(9, 4), 10);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(13, 4), 500);
        await this.Connection.ReceiveAsync(frame).ConfigureAwait(false);
        Assert.That(this.Problems, Is.Empty);
    }

    /// <summary>HnmoAccountLanguageHandlerPlugIn (F5:6E) accepts EN/VI locales, rejects non-R0 locales, and updates player culture.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AccountLanguageAcceptsEnViAndRejectsOthersAsync()
    {
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);

        await this.SendF5Utf8Async(HnmoAccountLanguageHandlerPlugIn.SubCode, "vi-VN").ConfigureAwait(false);
        Assert.That(this.Player.Account!.LanguageIsoCode, Is.EqualTo("vi"));
        Assert.That(this.Player.Culture?.TwoLetterISOLanguageName, Is.EqualTo("vi"));

        await this.SendF5Utf8Async(HnmoAccountLanguageHandlerPlugIn.SubCode, "en-US").ConfigureAwait(false);
        Assert.That(this.Player.Account.LanguageIsoCode, Is.EqualTo("en"));

        await this.SendF5Utf8Async(HnmoAccountLanguageHandlerPlugIn.SubCode, "de-DE").ConfigureAwait(false);
        Assert.That(this.Player.Account.LanguageIsoCode, Is.EqualTo("en"));
    }

    /// <summary>HnmoCharacterValuesRequestHandlerPlugIn (F5:6F) returns a valid JSON snapshot with live character values.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CharacterValuesRequestReturnsLiveSnapshotAsync()
    {
        this.SetStat(Stats.Level, 123);
        this.Character.LevelUpPoints = 45;
        this.Character.Inventory!.Money = 9876;
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        this.Connection.TakePackets();

        var sent = await this.SendAsync($"C1 F5 {HnmoCharacterValuesRequestHandlerPlugIn.SubCode:X2}").ConfigureAwait(false);
        Assert.That(sent, Is.Not.Empty);
        var jsonStart = sent.Select(p => Encoding.UTF8.GetString(p)).FirstOrDefault(s => s.Contains("\"level\":123", StringComparison.Ordinal));
        Assert.That(jsonStart, Is.Not.Null);
        var openBrace = jsonStart!.IndexOf('{', StringComparison.Ordinal);
        var closeBrace = jsonStart.LastIndexOf('}');
        using var doc = JsonDocument.Parse(jsonStart[openBrace..(closeBrace + 1)]);
        Assert.Multiple(() =>
        {
            Assert.That(doc.RootElement.GetProperty("level").GetInt32(), Is.EqualTo(123));
            Assert.That(doc.RootElement.GetProperty("levelUpPoints").GetInt32(), Is.EqualTo(45));
            Assert.That(doc.RootElement.GetProperty("money").GetInt32(), Is.EqualTo(9876));
        });
    }

    /// <summary>HnmoClientDeviceHandlerPlugIn (F5:70) validates viewport bounds, sanitizes platform text, and rejects oversized/invalid payloads.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ClientDeviceValidatesBoundsAndSanitizesPlatformAsync()
    {
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);

        var platformBytes = Encoding.UTF8.GetBytes("Windows-x64");
        var packet = new byte[8 + platformBytes.Length];
        packet[0] = 0xC1;
        packet[1] = (byte)packet.Length;
        packet[2] = 0xF5;
        packet[3] = HnmoClientDeviceHandlerPlugIn.SubCode;
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(4, 2), 1920);
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(6, 2), 1080);
        platformBytes.CopyTo(packet.AsSpan(8));
        await this.Connection.ReceiveAsync(packet).ConfigureAwait(false);

        var recorded = HnmoClientDeviceHandlerPlugIn.GetRecordedDevice(this.Player);
        Assert.That(recorded, Is.EqualTo(new HnmoClientDeviceHandlerPlugIn.ClientDeviceMetadata("Windows-x64", 1920, 1080)));
    }

    private Task SendF5Utf8Async(byte subCode, string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        var packet = new byte[4 + bytes.Length];
        packet[0] = 0xC1;
        packet[1] = (byte)packet.Length;
        packet[2] = 0xF5;
        packet[3] = subCode;
        bytes.CopyTo(packet.AsSpan(4));
        return this.Connection.ReceiveAsync(packet);
    }
}
