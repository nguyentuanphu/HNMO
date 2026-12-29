// <copyright file="Batch8MuunHandlerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests.MessageHandler;

using System.IO;
using System.Text;
using System.Text.Json;
using HNMO.GameLogic;
using HNMO.GameLogic.Muun;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Bridge;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Verifies F5:2B Muun packet dispatch to gameplay actions and F5:2C JSON payloads.</summary>
[TestFixture]
internal class Batch8MuunHandlerTests : HandlerTestBase
{
    private string _tempDir = null!;
    private SeasonNineSystemsPlugIn _plugIn = null!;

    /// <summary>Sets up a Season 9 realm with active Muun plug-in and isolated state file.</summary>
    [SetUp]
    public void SetUpMuunHandler()
    {
        this._tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-muun-gs-{Guid.NewGuid():N}");
        Directory.CreateDirectory(this._tempDir);
        this.World.Realm = RealmKind.SeasonNine;
        this._plugIn = new SeasonNineSystemsPlugIn
        {
            StateStore = new HnmoStateStore("s9"),
            StateFileName = Path.Combine(this._tempDir, "hnmo-state.json"),
            Configuration = new()
            {
                Enabled = true,
                SeasonNineOnly = true,
                MuunEnabled = true,
                MuunExchangeEnabled = true,
                MuunExchangeEvolutionStones = 1,
            },
        };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(this._plugIn);
    }

    /// <summary>Removes temporary state directory.</summary>
    [TearDown]
    public void TearDownMuunHandler()
    {
        if (Directory.Exists(this._tempDir))
        {
            Directory.Delete(this._tempDir, recursive: true);
        }
    }

    /// <summary>Sends State, Equip, Convert, Unequip, and Action 8 ExchangeWithIntent packets and verifies F5:2C responses.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MuunHandlerDispatchesCommandsAndEmitsEnabledJsonAsync()
    {
        await this.EnterAsync(Extended).ConfigureAwait(false);

        var muunDef = ModelBuilder.Definition();
        muunDef.Group = MuunConstants.DefaultMuunItemGroup;
        muunDef.Number = 5;
        muunDef.Width = 1;
        muunDef.Height = 1;
        muunDef.Name = "Griffin";
        this.World.Configuration.Items.Add(muunDef);

        await this.Player.Inventory!.AddItemAsync(12, ModelBuilder.Item(muunDef)).ConfigureAwait(false);
        await this.Player.Inventory.AddItemAsync(13, ModelBuilder.Item(muunDef)).ConfigureAwait(false);

        // Action 0: State
        var statePackets = await this.SendAsync("C1 F5 2B 00 00").ConfigureAwait(false);
        using (var doc = ParseLastMuunJson(statePackets))
        {
            Assert.That(doc.RootElement.GetProperty("enabled").GetBoolean(), Is.True);
            Assert.That(doc.RootElement.GetProperty("inventory").GetArrayLength(), Is.EqualTo(2));
            Assert.That(doc.RootElement.GetProperty("equipped").GetArrayLength(), Is.EqualTo(0));
            Assert.That(doc.RootElement.GetProperty("items").ValueKind, Is.EqualTo(JsonValueKind.Array));
            Assert.That(doc.RootElement.GetProperty("pets").ValueKind, Is.EqualTo(JsonValueKind.Array));
        }

        // Action 1: Equip slot 12
        var equipPackets = await this.SendAsync("C1 F5 2B 01 0C").ConfigureAwait(false);
        using (var doc = ParseLastMuunJson(equipPackets))
        {
            Assert.That(doc.RootElement.GetProperty("ok").GetBoolean(), Is.True);
            Assert.That(doc.RootElement.GetProperty("equipped").GetArrayLength(), Is.EqualTo(1));
        }

        // Action 4: Convert slot 13
        var convertPackets = await this.SendAsync("C1 F5 2B 04 0D").ConfigureAwait(false);
        using (var doc = ParseLastMuunJson(convertPackets))
        {
            Assert.That(doc.RootElement.GetProperty("ok").GetBoolean(), Is.True);
            Assert.That(doc.RootElement.GetProperty("energy").GetInt32(), Is.EqualTo(MuunConstants.BaseConvertEnergy));
        }

        // Action 2: Unequip active slot 0
        var unequipPackets = await this.SendAsync("C1 F5 2B 02 00").ConfigureAwait(false);
        using (var doc = ParseLastMuunJson(unequipPackets))
        {
            Assert.That(doc.RootElement.GetProperty("ok").GetBoolean(), Is.True);
            Assert.That(doc.RootElement.GetProperty("equipped").GetArrayLength(), Is.EqualTo(0));
        }

        // Action 8: ExchangeWithIntent (22B packet with 16-byte Guid)
        var intent = Guid.NewGuid();
        var intentHex = Convert.ToHexString(intent.ToByteArray());
        var exchangePackets = await this.SendAsync($"C1 F5 2B 08 0C {intentHex}").ConfigureAwait(false);
        using (var doc = ParseLastMuunJson(exchangePackets))
        {
            Assert.That(doc.RootElement.GetProperty("ok").GetBoolean(), Is.True);
            Assert.That(doc.RootElement.GetProperty("evolutionStones").GetInt32(), Is.EqualTo(1));
        }
    }

    private static JsonDocument ParseLastMuunJson(List<byte[]> packets)
    {
        var frame = packets.Last(p => p.Length >= 5 && p[3] == 0xF5 && p[4] == 0x2C);
        return JsonDocument.Parse(Encoding.UTF8.GetString(frame[5..]).TrimEnd('\0'));
    }
}
