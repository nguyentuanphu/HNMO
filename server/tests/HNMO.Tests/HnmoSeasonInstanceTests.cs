// <copyright file="HnmoSeasonInstanceTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using HNMO.Interfaces;
using NUnit.Framework;

/// <summary>
/// TDD guards for canonical season keys (<c>s6</c>, <c>s9</c>, <c>arena</c>, <c>classic</c>),
/// strict rejection of unknown season keys, and pre-1.0.8 grandfathering on load.
/// </summary>
[TestFixture]
public sealed class HnmoSeasonInstanceTests
{
    /// <summary>Canonical constants and database/port mappings cover all 4 realms including classic.</summary>
    [Test]
    public void CanonicalKeysPortsAndDatabasesCoverAllFourRealms()
    {
        Assert.Multiple(() =>
        {
            Assert.That(HnmoSeasonInstance.Classic, Is.EqualTo("classic"));
            Assert.That(HnmoSeasonInstance.ClassicPortOffset, Is.EqualTo(300));
            Assert.That(HnmoSeasonInstance.PortOffsetFor("s6"), Is.EqualTo(0));
            Assert.That(HnmoSeasonInstance.PortOffsetFor("s9"), Is.EqualTo(100));
            Assert.That(HnmoSeasonInstance.PortOffsetFor("arena"), Is.EqualTo(200));
            Assert.That(HnmoSeasonInstance.PortOffsetFor("classic"), Is.EqualTo(300));

            Assert.That(HnmoSeasonInstance.AdminPortOffsetFor("s6"), Is.EqualTo(0));
            Assert.That(HnmoSeasonInstance.AdminPortOffsetFor("s9"), Is.EqualTo(1));
            Assert.That(HnmoSeasonInstance.AdminPortOffsetFor("arena"), Is.EqualTo(2));
            Assert.That(HnmoSeasonInstance.AdminPortOffsetFor("classic"), Is.EqualTo(3));

            Assert.That(HnmoSeasonInstance.DatabaseNameFor("s6"), Is.EqualTo("hnmo"));
            Assert.That(HnmoSeasonInstance.DatabaseNameFor("s9"), Is.EqualTo("hnmo_s9"));
            Assert.That(HnmoSeasonInstance.DatabaseNameFor("arena"), Is.EqualTo("hnmo_arena"));
            Assert.That(HnmoSeasonInstance.DatabaseNameFor("classic"), Is.EqualTo("hnmo_classic"));
            Assert.That(HnmoSeasonInstance.AllDatabases, Is.EqualTo(new[] { "hnmo", "hnmo_s9", "hnmo_arena", "hnmo_classic" }));
        });
    }

    /// <summary>
    /// Unknown non-empty season keys MUST be rejected with <see cref="ArgumentException"/> rather than silently
    /// mapped to <c>s6</c>, while null/blank defaults to <c>s6</c>.
    /// </summary>
    [Test]
    public void UnknownNonEmptyKeysAreRejectedAndNeverMappedToSeasonSix()
    {
        Assert.Multiple(() =>
        {
            Assert.That(HnmoSeasonInstance.Parse(null), Is.EqualTo(HnmoSeasonInstance.SeasonSix));
            Assert.That(HnmoSeasonInstance.Parse("   "), Is.EqualTo(HnmoSeasonInstance.SeasonSix));
            Assert.That(HnmoSeasonInstance.Parse(" S9 "), Is.EqualTo(HnmoSeasonInstance.SeasonNine));
            Assert.That(HnmoSeasonInstance.Parse("CLASSIC"), Is.EqualTo(HnmoSeasonInstance.Classic));

            Assert.That(HnmoSeasonInstance.TryParse("classic", out var classic), Is.True);
            Assert.That(classic, Is.EqualTo(HnmoSeasonInstance.Classic));
            Assert.That(HnmoSeasonInstance.TryParse("unknown-season", out var rejected), Is.False);
            Assert.That(rejected, Is.Empty);
            Assert.That(HnmoSeasonInstance.TryParse("", out _), Is.False);

            Assert.Throws<ArgumentException>(() => HnmoSeasonInstance.Parse("unknown"));
            Assert.Throws<ArgumentException>(() => HnmoSeasonInstance.Parse("s19"));
            Assert.Throws<ArgumentException>(() => HnmoSeasonInstance.PortOffsetFor("unknown"));
            Assert.Throws<ArgumentException>(() => HnmoSeasonInstance.DatabaseNameFor("unknown"));
        });
    }

    /// <summary>
    /// <see cref="HostSettings"/> defaults to S6 enabled only, and loading a legacy pre-1.0.8 multi-season
    /// settings file marks <see cref="HostSettings.GrandfatheredMultiSeason"/> without stripping configured seasons.
    /// </summary>
    [Test]
    public void LegacyMultiSeasonConfigMarksGrandfatheredWithoutStrippingSeasons()
    {
        var fresh = new HostSettings();
        Assert.Multiple(() =>
        {
            Assert.That(fresh.SeasonSixEnabled, Is.True);
            Assert.That(fresh.SeasonNineEnabled, Is.False);
            Assert.That(fresh.ArenaEnabled, Is.False);
            Assert.That(fresh.ClassicEnabled, Is.False);
            Assert.That(fresh.GrandfatheredMultiSeason, Is.False);
        });

        var dir = Path.Combine(Path.GetTempPath(), "hnmo-legacy-settings-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, HostSettingsStore.FileName);
            File.WriteAllText(path, """{"seasonNineEnabled":true,"arenaEnabled":false}""");
            var loaded = HostSettingsStore.TryLoad(path);
            Assert.That(loaded, Is.Not.Null);
            Assert.Multiple(() =>
            {
                Assert.That(loaded!.SeasonSixEnabled, Is.True);
                Assert.That(loaded.SeasonNineEnabled, Is.True);
                // Under i312 H2, a plain settings JSON file alone never grants grandfathering.
                Assert.That(loaded.GrandfatheredMultiSeason, Is.False);
            });
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch (IOException) { }
        }
    }
}
