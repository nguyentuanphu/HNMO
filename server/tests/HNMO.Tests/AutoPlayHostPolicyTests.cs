// <copyright file="AutoPlayHostPolicyTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Tests;

using HNMO.Interfaces;
using NUnit.Framework;

/// <summary>
/// Unit tests for <see cref="AutoPlayHostPolicy"/> (<c>HVR-110-AUTOPLAY-HOST-POLICY</c>).
/// </summary>
[TestFixture]
public sealed class AutoPlayHostPolicyTests
{
    /// <summary>Verifies default-safe policy, boundary clamping, tier/VIP/Off-Attack checks, and JSON round-trip.</summary>
    [Test]
    public void Policy_HandlesDefaultsClampingGuardrailsAndJsonRoundTrip()
    {
        // 1. Default-safe policy
        var def = AutoPlayHostPolicy.CreateDefaultSafe();
        Assert.That(def.Mode, Is.EqualTo(AutoPlayTierMode.Standard));
        Assert.That(def.OffAttack.Enabled, Is.False);
        Assert.That(def.CanUseAutoPlay(characterLevel: 200, isVip: false), Is.True);
        Assert.That(def.CanUseAutoPlay(characterLevel: 401, isVip: false), Is.False);
        Assert.That(def.CanUseOffAttack(mapId: 0, usedHoursToday: 0, characterLevel: 200, isVip: false), Is.False);

        // 2. Classic mode or Classic 0.97d realmKey locks AutoPlay + Off-Attack OFF
        var classic = def with { Mode = AutoPlayTierMode.Classic };
        Assert.That(classic.CanUseAutoPlay(characterLevel: 10, isVip: true), Is.False);

        var classicRealm = (def with
        {
            RealmKey = "classic",
            Mode = AutoPlayTierMode.Ultimate,
            Enabled = true,
            OffAttack = new OffAttackGuardrails(Enabled: true, MaxHoursPerDay: 12, AllowedMapIds: new[] { 0 }),
        }).Normalize();
        Assert.That(classicRealm.ClassicAutoPlayLockedOff, Is.True);
        Assert.That(classicRealm.Enabled, Is.False);
        Assert.That(classicRealm.Mode, Is.EqualTo(AutoPlayTierMode.Classic));
        Assert.That(classicRealm.OffAttack.Enabled, Is.False);
        Assert.That(classicRealm.CanUseAutoPlay(characterLevel: 10, isVip: true), Is.False);
        Assert.That(classicRealm.CanUseOffAttack(mapId: 0, usedHoursToday: 0, characterLevel: 10, isVip: true), Is.False);

        // 3. Boundary clamping + JSON round-trip
        var raw = new AutoPlayHostPolicy(
            AutoPlayTierMode.Ultimate,
            FreeTierLevelCap: 9999,
            ZenPerMinuteSink: -50,
            RequireVipForUltimate: true,
            new OffAttackGuardrails(Enabled: true, MaxHoursPerDay: 48, AllowedMapIds: new[] { 2, -1, 0, 2 }));

        var normalized = AutoPlayHostPolicy.FromJsonOrDefault(raw.ToJson());
        Assert.That(normalized.FreeTierLevelCap, Is.EqualTo(1000));
        Assert.That(normalized.ZenPerMinuteSink, Is.EqualTo(0));
        Assert.That(normalized.OffAttack.MaxHoursPerDay, Is.EqualTo(24));
        Assert.That(normalized.OffAttack.AllowedMapIds, Is.EqualTo(new[] { 0, 2 }));
        Assert.That(normalized.CanUseAutoPlay(characterLevel: 100, isVip: false), Is.False);
        Assert.That(normalized.CanUseAutoPlay(characterLevel: 100, isVip: true), Is.True);
        Assert.That(normalized.CanUseOffAttack(mapId: 2, usedHoursToday: 4, characterLevel: 100, isVip: true), Is.True);
        Assert.That(normalized.CanUseOffAttack(mapId: 7, usedHoursToday: 4, characterLevel: 100, isVip: true), Is.False);

        // 4. Corrupt JSON falls back to default-safe
        var corrupt = AutoPlayHostPolicy.FromJsonOrDefault("{not-valid-json");
        Assert.That(corrupt, Is.EqualTo(def));
    }
}
