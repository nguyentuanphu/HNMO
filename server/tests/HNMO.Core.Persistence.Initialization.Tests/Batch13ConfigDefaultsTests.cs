// <copyright file="Batch13ConfigDefaultsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using HNMO.Persistence.BasicModel;
using NUnit.Framework;

/// <summary>Tests default Season 9 Dark Elf (412) 3h respawn configuration parity.</summary>
[TestFixture]
internal sealed class Batch13ConfigDefaultsTests
{
    /// <summary>Verifies ApplySeasonNine sets Dark Elf 412 respawn to 3h from unset or S6 10s default without touching Crywolf 340 or other monsters.</summary>
    [Test]
    public void ApplySeasonNineSetsDarkElf412RespawnToThreeHours()
    {
        var config = new GameConfiguration();
        var darkElfDefault = new MonsterDefinition { Id = Guid.NewGuid(), Number = 412, Designation = "Dark Elf", RespawnDelay = TimeSpan.FromSeconds(10) };
        var crywolfLeader = new MonsterDefinition { Id = Guid.NewGuid(), Number = 340, Designation = "Crywolf Dark Elf", RespawnDelay = TimeSpan.FromSeconds(10) };
        var other = new MonsterDefinition { Id = Guid.NewGuid(), Number = 1, Designation = "Bull Fighter", RespawnDelay = TimeSpan.FromSeconds(5) };
        config.Monsters.Add(darkElfDefault);
        config.Monsters.Add(crywolfLeader);
        config.Monsters.Add(other);

        GlobalSettings.Apply(config);
        Assert.That(darkElfDefault.RespawnDelay, Is.EqualTo(TimeSpan.FromSeconds(10)));

        GlobalSettings.ApplySeasonNine(config);
        Assert.Multiple(() =>
        {
            Assert.That(config.MaximumMasterLevel, Is.EqualTo(330));
            Assert.That(darkElfDefault.RespawnDelay, Is.EqualTo(TimeSpan.FromHours(3)));
            Assert.That(crywolfLeader.RespawnDelay, Is.EqualTo(TimeSpan.FromSeconds(10)));
            Assert.That(other.RespawnDelay, Is.EqualTo(TimeSpan.FromSeconds(5)));
        });

        // Unset (Zero) also receives the 3h S9 default.
        var darkElfZero = new MonsterDefinition { Id = Guid.NewGuid(), Number = 412, RespawnDelay = TimeSpan.Zero };
        config.Monsters.Add(darkElfZero);
        GlobalSettings.ApplySeasonNine(config);
        Assert.That(darkElfZero.RespawnDelay, Is.EqualTo(TimeSpan.FromHours(3)));
    }

    /// <summary>Verifies custom configured respawn overrides for monster 412 and Classic/S6.3 profiles are preserved.</summary>
    [Test]
    public void ApplySeasonNinePreservesCustomOverrideAndClassicUnchanged()
    {
        var s9Config = new GameConfiguration();
        var customDarkElf = new MonsterDefinition { Id = Guid.NewGuid(), Number = 412, RespawnDelay = TimeSpan.FromMinutes(45) };
        s9Config.Monsters.Add(customDarkElf);
        GlobalSettings.ApplySeasonNine(s9Config);
        Assert.That(customDarkElf.RespawnDelay, Is.EqualTo(TimeSpan.FromMinutes(45)));

        var classicConfig = new GameConfiguration();
        var classicDarkElf = new MonsterDefinition { Id = Guid.NewGuid(), Number = 412, RespawnDelay = TimeSpan.FromSeconds(10) };
        classicConfig.Monsters.Add(classicDarkElf);
        GlobalSettings.Apply(classicConfig);
        GlobalSettings.ApplyClassic(classicConfig);
        Assert.Multiple(() =>
        {
            Assert.That(classicConfig.MaximumMasterLevel, Is.Zero);
            Assert.That(classicDarkElf.RespawnDelay, Is.EqualTo(TimeSpan.FromSeconds(10)));
        });
    }
}
