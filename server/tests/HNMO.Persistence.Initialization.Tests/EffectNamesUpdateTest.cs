// <copyright file="EffectNamesUpdateTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using System.Collections;
using System.Globalization;
using System.Resources;
using HNMO.DataModel.Configuration;
using HNMO.Interfaces;
using HNMO.Persistence.InMemory;
using HNMO.Persistence.Initialization.Properties;
using HNMO.Persistence.Initialization.Updates;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>Tests for the Vietnamese names of the magic effects and the update which brings them to existing databases.</summary>
[TestFixture]
internal class EffectNamesUpdateTest
{
    private const string OldName = "Tên cũ do máy dịch";

    private static readonly CultureInfo Vietnamese = CultureInfo.GetCultureInfo("vi");

    /// <summary>An effect is named like the skill which causes it, and every name starts with a capital.</summary>
    [Test]
    public void EffectsAreNamedAfterTheirSkill()
    {
        var names = Read(MagicEffectNames.ResourceManager);
        var skills = Read(SkillNames.ResourceManager);
        Assert.Multiple(() =>
        {
            foreach (var (effect, skill) in new[]
                     {
                         ("SoulBarrier", "SoulBarrier"), ("IronGuardEffect", "IronGuard"), ("ManaShieldEffect", "ManaShield"), ("ForestBlessingEffect", "ForestBlessing"),
                         ("TwinPowerEffect", "TwinPower"), ("WarCommandEffect", "WarCommand"), ("IronBodyEffect", "IronBody"), ("WeakeningCurseEffect", "WeakeningCurse"),
                         ("IronDefenseEffect", "IronDefense"), ("BlessEffect", "Bless"), ("BlindEffect", "Blind"), ("BloodHowlingEffect", "BloodHowling"),
                         ("InfinityArrowSkillEffect", "InfinityArrow"), ("LifeSwellSkillEffect", "SwellLife"), ("WizEnhanceSkillEffect", "ExpansionOfWizardry"),
                         ("BerserkerBuffSkillEffect", "Berserker"), ("InnovationEffect", "Innovation"), ("SleepEffect", "Sleep"), ("RequiemEffect", "Requiem"),
                         ("ExplosionEffect", "Explosion"), ("ReflectionEffect", "DamageReflection"), ("GreaterDefenseBuffSkillEffect", "GreaterDefense"),
                         ("GreaterDamageBuffSkillEffect", "GreaterDamage"), ("CriticalDamageIncreaseSkillEffect", "IncreaseCriticalDamage"),
                         ("IncreaseBlockSkillEffect", "IncreaseBlock"), ("IncreaseHealthSkillEffect", "IncreaseHealth"), ("IgnoreDefenseSkillEffect", "IgnoreDefense"),
                     })
            {
                Assert.That(names[effect], Does.EndWith(skills[skill]), effect);
            }

            Assert.That(names.Where(n => !char.IsUpper(n.Value[0])).Select(n => n.Key), Is.Empty);
        });
    }

    /// <summary>The update replaces the old names and keeps the ones the host changed; a new database has them already.</summary>
    /// <param name="isClassic">Whether it's a Classic database.</param>
    /// <returns>A task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task TheUpdateReplacesOnlyUnchangedNamesAsync(bool isClassic)
    {
        var (context, gameConfiguration) = await CreateAsync(isClassic).ConfigureAwait(false);
        var linked = gameConfiguration.MagicEffects.Where(effect => effect.Name.SourceKey?.StartsWith("MagicEffectNames/", StringComparison.Ordinal) is true).ToList();
        Assert.That(linked, Has.Count.GreaterThan(10));
        var names = Read(MagicEffectNames.ResourceManager);
        AssertNames(linked);

        foreach (var effect in linked)
        {
            effect.Name = effect.Name.WithTranslation(Vietnamese, OldName).WithSourceStamp();
        }

        linked[0].Name = linked[0].Name.WithTranslation(Vietnamese, "Tên của chủ máy");
        UpdatePlugInBase update = isClassic ? new EffectNamesUpdatePlugIn097d() : new EffectNamesUpdatePlugInSeason6();
        await update.ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);

        Assert.That(linked[0].Name.GetTranslation(Vietnamese), Is.EqualTo("Tên của chủ máy"));
        AssertNames(linked.Skip(1));

        void AssertNames(IEnumerable<MagicEffectDefinition> effects) => Assert.Multiple(() =>
        {
            foreach (var effect in effects)
            {
                var key = effect.Name.SourceKey!["MagicEffectNames/".Length..];
                Assert.That(effect.Name.GetTranslation(Vietnamese), Is.EqualTo(names[key]), key);
                Assert.That(effect.Name.IsUnchangedSinceSourceStamp, Is.True, key);
            }
        });
    }

    private static Dictionary<string, string> Read(System.Resources.ResourceManager resources)
        => resources.GetResourceSet(Vietnamese, true, false)!.Cast<DictionaryEntry>().ToDictionary(entry => (string)entry.Key, entry => (string)entry.Value!);

    private static async Task<(IContext Context, GameConfiguration GameConfiguration)> CreateAsync(bool isClassic)
    {
        if (!isClassic)
        {
            return await TestGameConfiguration.CreateSeason6Async().ConfigureAwait(false);
        }

        var contextProvider = new InMemoryPersistenceContextProvider();
        await new Version097d.DataInitialization(contextProvider, new NullLoggerFactory()).CreateInitialDataAsync(1, true).ConfigureAwait(false);
        var context = contextProvider.CreateNewContext();
        return (context, (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).First());
    }
}
