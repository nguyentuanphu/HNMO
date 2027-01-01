// <copyright file="Batch65PartyVoiceTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Text.Json;
using HNMO.GameLogic.Parties;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Actions;

/// <summary>Tests for Topic 3 of Batch #65: peer-to-peer party voice signaling relay.</summary>
[TestFixture]
internal sealed class Batch65PartyVoiceTests : ActionTestBase
{
    /// <summary>Defaults off, strips TURN URLs, deduplicates STUN URLs, and rate-limits config lookups (burst 5, 1/s) even when disabled or solo.</summary>
    [Test]
    public void ConfigLookupWorksDisabledAndSoloStripsTurnAndRateLimits()
    {
        var store = new MemoryStateStore();
        var service = new PartyVoiceRelayService(store, "voice.json");
        var now = this.World.Clock.UtcNow;

        store.Update<PartyVoiceSettings>("voice.json", PartyVoiceRelayService.SectionKey, _ => new PartyVoiceSettings
        {
            Enabled = false,
            StunUrls = ["stun:a.example:3478", "STUN:a.example:3478", "turn:relay.example:3478", "turns:relay2.example:5349", "stun:b.example:3478"],
        });

        PartyVoiceConfigResponse? first = null;
        for (var i = 0; i < 5; i++)
        {
            var res = service.TryHandleConfigRequest(this.Player, now);
            Assert.That(res, Is.Not.Null);
            first ??= res;
        }

        Assert.Multiple(() =>
        {
            Assert.That(first!.Enabled, Is.False);
            Assert.That(first.StunUrls, Is.EqualTo(new[] { "stun:a.example:3478", "stun:b.example:3478" }));
            Assert.That(service.TryHandleConfigRequest(this.Player, now), Is.Null);
            Assert.That(service.TryHandleConfigRequest(this.Player, now.AddSeconds(1)), Is.Not.Null);
        });
    }

    /// <summary>Overwrites sender, restricts delivery to same-server party members, drops invalid/duplicate-key/oversized/self/non-party payloads, and clears rate limits on leave.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RelayValidatesOverwritesSenderAndClearsStateOnLeaveAsync()
    {
        var store = new MemoryStateStore();
        var service = new PartyVoiceRelayService(store, "voice.json");
        PartyVoiceRelayService.ConfigureForContext(this.World, service);
        var now = this.World.Clock.UtcNow;
        service.SaveSettings(new PartyVoiceSettings { Enabled = true, StunUrls = ["stun:s.example:3478"] }, now);

        var (ally1, _) = await this.EnterAsync("AllyOne").ConfigureAwait(false);
        var (ally2, _) = await this.EnterAsync("AllyTwo").ConfigureAwait(false);
        var (outsider, _) = await this.EnterAsync("Outsider").ConfigureAwait(false);
        await using var _ = ally1.ConfigureAwait(false);
        await using var __ = ally2.ConfigureAwait(false);
        await using var ___ = outsider.ConfigureAwait(false);

        this.World.Configuration.MaximumPartySize = 5;
        var party = this.World.PartyManager.CreateParty(this.Player, ally1)!;
        Assert.That(party.Add(ally2), Is.True);

        var delivered = new List<(string To, string Payload)>();
        void Deliver(Player p, string payload) => delivered.Add((p.SelectedCharacter?.Name ?? p.Name, payload));

        // Broadcast overwrites spoofed sender and never delivers to self.
        var count = service.TryRelaySignal(this.Player, """{"type":"offer","from":"Spoofed","sdp":"abc"}""", now, Deliver);
        Assert.Multiple(() =>
        {
            Assert.That(count, Is.EqualTo(2));
            Assert.That(delivered.Select(d => d.To), Is.EquivalentTo(new[] { "AllyOne", "AllyTwo" }));
            Assert.That(delivered.All(d => d.Payload.Contains($"\"from\":\"{this.Player.SelectedCharacter!.Name}\"", StringComparison.Ordinal)), Is.True);
        });

        // Duplicate keys, non-object, unknown kind, self, non-party, and oversized (>8192 bytes) are silently dropped.
        var big = new string('x', 9000);
        Assert.Multiple(() =>
        {
            Assert.That(service.TryRelaySignal(this.Player, """{"type":"offer","type":"answer"}""", now, Deliver), Is.Zero);
            Assert.That(service.TryRelaySignal(this.Player, """["not-an-object"]""", now, Deliver), Is.Zero);
            Assert.That(service.TryRelaySignal(this.Player, """{"type":"bogus"}""", now, Deliver), Is.Zero);
            Assert.That(service.TryRelaySignal(this.Player, $"{{\"type\":\"offer\",\"to\":\"{this.Player.SelectedCharacter!.Name}\"}}", now, Deliver), Is.Zero);
            Assert.That(service.TryRelaySignal(this.Player, """{"type":"offer","to":"Outsider"}""", now, Deliver), Is.Zero);
            Assert.That(service.TryRelaySignal(this.Player, $"{{\"type\":\"offer\",\"sdp\":\"{big}\"}}", now, Deliver), Is.Zero);
        });

        // Exhaust burst (60 total), verify dropped, then leave clears rate-limit state.
        var sent = 0;
        for (var i = 0; i < 65; i++)
        {
            if (service.TryRelaySignal(this.Player, """{"type":"candidate","to":"AllyOne","c":"1"}""", now, Deliver) > 0)
            {
                sent++;
            }
        }

        Assert.That(sent, Is.LessThan(65));
        party.Remove(this.Player);
        Assert.That(party.Add(this.Player), Is.True);
        Assert.That(service.TryRelaySignal(this.Player, """{"type":"join","to":"AllyOne"}""", now, Deliver), Is.EqualTo(1));
    }

    private sealed class MemoryStateStore : IHnmoStateStore
    {
        private readonly Dictionary<string, string> _sections = new(StringComparer.OrdinalIgnoreCase);

        public T? Read<T>(string? fileName, string sectionKey)
            where T : class
            => this._sections.TryGetValue($"{fileName}|{sectionKey}", out var json) ? JsonSerializer.Deserialize<T>(json) : null;

        public T Update<T>(string? fileName, string sectionKey, Func<T?, T> update)
            where T : class
        {
            var next = update(this.Read<T>(fileName, sectionKey));
            this._sections[$"{fileName}|{sectionKey}"] = JsonSerializer.Serialize(next);
            return next;
        }
    }
}
