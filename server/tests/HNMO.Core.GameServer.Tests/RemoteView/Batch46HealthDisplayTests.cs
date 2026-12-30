// <copyright file="Batch46HealthDisplayTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests.RemoteView;

using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using HNMO.AttributeSystem;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlayerActions.Duel;
using HNMO.GameLogic.Views.Character;
using HNMO.GameLogic.Views.Duel;
using HNMO.GameLogic.Views.Inventory;
using HNMO.GameLogic.Views.World;
using HNMO.GameServer.MessageHandler.Originals;
using HNMO.GameServer.RemoteView;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests Batch #46 fractional positive health display (0 &lt; hp &lt; 1 displays as 1, never 0) across wire packets.</summary>
[TestFixture]
internal sealed class Batch46HealthDisplayTests : ViewTestBase
{
    /// <summary>Verifies ToDisplayHealthShort and ToDisplayHealthInteger map 0 &lt; hp &lt; 1 to 1, 0/negative/NaN to 0, and truncate &gt;= 1.</summary>
    /// <param name="raw">Raw float health.</param>
    /// <param name="expectedInt">Expected uint display value.</param>
    /// <param name="expectedShort">Expected ushort display value.</param>
    [TestCase(0.1f, 1u, (ushort)1)]
    [TestCase(0.5f, 1u, (ushort)1)]
    [TestCase(0.99f, 1u, (ushort)1)]
    [TestCase(0f, 0u, (ushort)0)]
    [TestCase(-5f, 0u, (ushort)0)]
    [TestCase(float.NaN, 0u, (ushort)0)]
    [TestCase(12.9f, 12u, (ushort)12)]
    [TestCase(70000.5f, 70000u, (ushort)65535)]
    [TestCase(float.PositiveInfinity, uint.MaxValue, (ushort)65535)]
    public void DisplayHealthHelpersHandleFractionalAndNonFiniteValues(float raw, uint expectedInt, ushort expectedShort)
    {
        Assert.Multiple(() =>
        {
            Assert.That(raw.ToDisplayHealthInteger(), Is.EqualTo(expectedInt));
            Assert.That(raw.ToDisplayHealthShort(), Is.EqualTo(expectedShort));
        });
    }

    /// <summary>Verifies UpdateStats, UpdateStatsExtended, RequestedItemConsumptionFailed, RespawnAfterDeath, ShowHitExtended, DuelHealth, and F5:6F display 1 for tiny positive HP.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task WirePacketsDisplayFractionalPositiveHealthAsOneAsync()
    {
        this.World.Configuration.DuelConfiguration = new Model.DuelConfiguration { Id = Guid.NewGuid(), MaximumScore = 3, MaximumSpectatorsPerDuelRoom = 10 };
        this.World.Configuration.DuelConfiguration.DuelAreas.Add(new Model.DuelArea { Id = Guid.NewGuid(), Index = 2 });
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        var other = await this.EnterOtherAsync("Other", 0x0102).ConfigureAwait(false);
        this.Player.Attributes!.AddElement(new SimpleElement(10_000f, AggregateType.AddRaw), Stats.MaximumHealth);
        await new DuelActions().HandleDuelRequestAsync(other, this.Player).ConfigureAwait(false);
        var room = this.Player.DuelRoom!;
        this.Player.Attributes[Stats.CurrentHealth] = 0.5f;

        // Standard UpdateStats (debounced 16 ms; emits 0x26 FF -> ushort BE at bytes 4..6).
        this.Connection.TakePackets();
        await this.Player.ViewPlugIns.GetPlugIn<IUpdateStatsPlugIn>()!.UpdateStatsAsync(Stats.CurrentHealth, 0.5f).ConfigureAwait(false);
        await this.WaitAsync().ConfigureAwait(false);
        var statsPkt = this.Connection.TakePackets().First(p => p.Length >= 6 && p[2] == 0x26 && p[3] == 0xFF);
        var statsHp = BinaryPrimitives.ReadUInt16BigEndian(statsPkt.AsSpan(4, 2));

        // Standard RequestedItemConsumptionFailed (0x26 FD -> ushort BE at bytes 4..6).
        var failPkt = await this.ShowOneAsync<IRequestedItemConsumptionFailedPlugIn>(x => x.RequestedItemConsumptionFailedAsync()).ConfigureAwait(false);
        var failHp = BinaryPrimitives.ReadUInt16BigEndian(failPkt.AsSpan(4, 2));

        // Standard RespawnAfterDeath (0xF3 0x04 -> ushort LE at bytes 8..10).
        var respawnPkt = await this.ShowOneAsync<IRespawnAfterDeathPlugIn>(x => x.RespawnAsync()).ConfigureAwait(false);
        var respawnHp = BinaryPrimitives.ReadUInt16LittleEndian(respawnPkt.AsSpan(8, 2));

        // Extended client packets (debounced 16 ms; uint LE) + ShowHitExtended status byte (never 0 for tiny positive HP).
        this.Player.ClientVersion = Extended;
        this.Player.Attributes[Stats.CurrentHealth] = 0.1f;
        this.Connection.TakePackets();
        await this.Player.ViewPlugIns.GetPlugIn<IUpdateStatsPlugIn>()!.UpdateStatsAsync(Stats.CurrentHealth, 0.1f).ConfigureAwait(false);
        await this.WaitAsync().ConfigureAwait(false);
        var extStatsPkt = this.Connection.TakePackets().First(p => p.Length >= 8 && p[2] == 0x26 && p[3] == 0xFF);
        var extStatsHp = BinaryPrimitives.ReadUInt32LittleEndian(extStatsPkt.AsSpan(4, 4));
        var extFailPkt = await this.ShowOneAsync<IRequestedItemConsumptionFailedPlugIn>(x => x.RequestedItemConsumptionFailedAsync()).ConfigureAwait(false);
        var extFailHp = BinaryPrimitives.ReadUInt32LittleEndian(extFailPkt.AsSpan(4, 4));
        var hitPkt = await this.ShowOneAsync<IShowHitPlugIn>(x => x.ShowHitAsync(this.Player, new HitInfo(1, 0, DamageAttributes.Undefined))).ConfigureAwait(false);
        var hitStatus = hitPkt[6];

        // Duel health update never emits 0% for tiny positive HP.
        this.Connection.TakePackets();
        var duelPkt = await this.ShowOneAsync<IDuelHealthUpdatePlugIn>(x => x.UpdateHealthAsync(room)).ConfigureAwait(false);
        var duelHpPct = duelPkt[9];

        // F5:6F HnmoCharacterValuesRequestHandlerPlugIn JSON snapshot reports health = 1.
        this.Connection.TakePackets();
        await new HnmoCharacterValuesRequestHandlerPlugIn().HandlePacketAsync(this.Player, new byte[] { 0xC1, 0x04, 0xF5, 0x6F }).ConfigureAwait(false);
        var msgPkt = this.Connection.TakePackets().Single();
        var jsonStart = Array.IndexOf(msgPkt, (byte)'{');
        using var doc = JsonDocument.Parse(Encoding.UTF8.GetString(msgPkt[jsonStart..]).TrimEnd('\0'));
        var f5Hp = doc.RootElement.GetProperty("health").GetInt32();

        await other.DisposeAsync().ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(statsHp, Is.EqualTo((ushort)1));
            Assert.That(failHp, Is.EqualTo((ushort)1));
            Assert.That(respawnHp, Is.EqualTo((ushort)1));
            Assert.That(hitStatus, Is.EqualTo((byte)1));
            Assert.That(extStatsHp, Is.EqualTo(1u));
            Assert.That(extFailHp, Is.EqualTo(1u));
            Assert.That(duelHpPct, Is.EqualTo((byte)1));
            Assert.That(f5Hp, Is.EqualTo(1));
        });
    }

    private async Task<Player> EnterOtherAsync(string name, ushort id)
    {
        var character = this.World.Character(130, 140);
        character.Name = name;
        var (other, _) = await this.World.EnterAsync(character).ConfigureAwait(false);
        other.Id = id;
        return other;
    }
}
