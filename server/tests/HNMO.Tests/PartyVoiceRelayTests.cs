// <copyright file="PartyVoiceRelayTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Text.Json;
using HNMO.GameLogic.PlugIns.PartyVoice;
using NUnit.Framework;

[TestFixture]
public sealed class PartyVoiceRelayTests
{
    [Test]
    public void HostSettings_DefaultOffAndStripTurnUrls()
    {
        var settings = new PartyVoiceHostSettings();
        Assert.That(settings.Enabled, Is.False);
        Assert.That(settings.StunUrls, Is.Empty);

        settings.StunUrls.Add("stun:stun.l.google.com:19302");
        settings.StunUrls.Add("turn:paid.example.com:3478");
        settings.StunUrls.Add("turns:paid.example.com:5349");
        settings.StunUrls.Add("stun:stun.l.google.com:19302");

        Assert.That(settings.GetSanitizedStunUrls(), Is.EqualTo(new[] { "stun:stun.l.google.com:19302" }));
        Assert.That(PartyVoiceHostSettings.ClientSignalSubCode, Is.EqualTo(0x82));
        Assert.That(PartyVoiceHostSettings.ServerSignalSubCode, Is.EqualTo(0x83));
    }

    [Test]
    public void Relay_OverwritesSpoofedFrom_AndForwardsOnlyToSameParty()
    {
        var relay = new PartyVoiceServerRelay();
        var party = new[] { "Alice", "Bob" };

        // Disabled host switch drops everything
        Assert.That(relay.TryValidateAndRewrite("Alice", false, party, """{"kind":"join","from":"Admin"}""", 1000), Is.Null);

        // Enabled: spoofed "from" is overwritten with "Alice"
        var fwd = relay.TryValidateAndRewrite("Alice", true, party, """{"kind":"offer","from":"Mallory","to":"Bob","sdp":"v=0"}""", 1000);
        Assert.That(fwd, Is.Not.Null);
        Assert.That(fwd!.Recipients, Is.EqualTo(new[] { "Bob" }));
        using var doc = JsonDocument.Parse(fwd.RewrittenJson);
        Assert.That(doc.RootElement.GetProperty("from").GetString(), Is.EqualTo("Alice"));

        // Stranger target outside party is dropped
        Assert.That(relay.TryValidateAndRewrite("Alice", true, party, """{"kind":"offer","to":"Stranger","sdp":"v=0"}""", 1050), Is.Null);

        // Empty / solo party is dropped
        Assert.That(relay.TryValidateAndRewrite("Alice", true, ["Alice"], """{"kind":"join"}""", 1100), Is.Null);
    }

    [Test]
    public void Relay_EnforcesSizeLimitAndBurstRateLimit_AndClearsOnLeave()
    {
        var relay = new PartyVoiceServerRelay(refillPerSecond: 20, burst: 3);
        var party = new[] { "Alice", "Bob" };

        // Oversized payload rejected
        var big = $$"""{"kind":"offer","sdp":"{{new string('x', PartyVoiceHostSettings.MaxSignalBytes + 10)}}"}""";
        Assert.That(relay.TryValidateAndRewrite("Alice", true, party, big, 1000), Is.Null);

        // Burst of 3 succeeds, 4th dropped, refills after 50ms
        Assert.That(relay.TryValidateAndRewrite("Alice", true, party, """{"kind":"ice"}""", 1000), Is.Not.Null);
        Assert.That(relay.TryValidateAndRewrite("Alice", true, party, """{"kind":"ice"}""", 1000), Is.Not.Null);
        Assert.That(relay.TryValidateAndRewrite("Alice", true, party, """{"kind":"ice"}""", 1000), Is.Not.Null);
        Assert.That(relay.TryValidateAndRewrite("Alice", true, party, """{"kind":"ice"}""", 1000), Is.Null);
        Assert.That(relay.TryValidateAndRewrite("Alice", true, party, """{"kind":"ice"}""", 1050), Is.Not.Null);

        // Leaving clears bucket
        relay.OnMemberLeft("Alice");
        Assert.That(relay.TryValidateAndRewrite("Alice", true, party, """{"kind":"ice"}""", 1050), Is.Not.Null);
    }

    [Test]
    public void Relay_RefusesMalformedKindToAndDuplicateKeysWithoutThrowing()
    {
        var relay = new PartyVoiceServerRelay();
        var party = new[] { "Alice", "Bob" };

        Assert.That(relay.TryValidateAndRewrite("Alice", true, party, """{"kind":123}""", 1000), Is.Null);
        Assert.That(relay.TryValidateAndRewrite("Alice", true, party, """{"kind":{}}""", 1000), Is.Null);
        Assert.That(relay.TryValidateAndRewrite("Alice", true, party, """{"kind":"join","to":42}""", 1000), Is.Null);
        Assert.That(relay.TryValidateAndRewrite("Alice", true, party, """{"kind":"join","kind":"ice"}""", 1000), Is.Null);
        Assert.That(relay.TryValidateAndRewrite("Alice", true, party, """[]""", 1000), Is.Null);
    }

    [Test]
    public void Relay_RateLimitsConfigRequests_AndClearsOnLeave()
    {
        var relay = new PartyVoiceServerRelay();
        for (var i = 0; i < 5; i++)
        {
            Assert.That(relay.TryAllowConfigRequest("Alice", 1000), Is.True);
        }

        Assert.That(relay.TryAllowConfigRequest("Alice", 1000), Is.False);
        Assert.That(relay.TryAllowConfigRequest("Alice", 2000), Is.True);
        relay.OnMemberLeft("Alice");
        Assert.That(relay.TryAllowConfigRequest("Alice", 2000), Is.True);
    }
}
