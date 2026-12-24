// <copyright file="SkillNamesUpdateTest.cs" company="HNMO">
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

/// <summary>
/// Tests the Vietnamese names of the skills, and the updates which bring them to existing databases of Season 6.3,
/// Season 9, the Arena (one key) and Classic (its own key).
/// </summary>
[TestFixture]
internal class SkillNamesUpdateTest
{
    private const string OldName = "Tên cũ do máy dịch";

    private static readonly CultureInfo Vietnamese = CultureInfo.GetCultureInfo("vi");

    /// <summary>English leftovers and the wrong meanings which a machine translation gave to abbreviations.</summary>
    private static readonly string[] WrongTexts =
    [
        " Inc", "PowUp", "Stren", "Succ", " Str", " Mas", "Tome", "Rate", "Life", "Attack", "Công ty", "quốc phòng",
        "Cột kiếm", "phổi", "tuổi thọ", "Tính phí", "Thuốc tăng", "Thuốc cường", "Chất tăng", "Bộ tăng", "Dụng cụ", "Ổ đĩa",
        "truyền động", "Máy chém", "sưng", "Sưng",
    ];

    /// <summary>No Vietnamese name has English leftovers or a wrong meaning, and every name starts with a capital.</summary>
    [Test]
    public void VietnameseNamesAreTranslated()
    {
        var names = GetVietnameseNames();
        Assert.Multiple(() =>
        {
            Assert.That(names, Is.Not.Empty);
            foreach (var (key, name) in names)
            {
                Assert.That(WrongTexts.Where(text => name.Contains(text, StringComparison.Ordinal)), Is.Empty, $"{key}: {name}");
                Assert.That(char.IsUpper(name[0]), Is.True, $"{key}: {name}");
            }
        });
    }

    /// <summary>The names of the strengtheners of a skill contain the name of the skill.</summary>
    /// <param name="skill">The key of the skill.</param>
    /// <param name="masterSkills">The keys of its master skills.</param>
    [TestCase("DeathStab", "DeathStabStrengthener", "DeathStabProficiency", "DeathStabMastery")]
    [TestCase("StrikeOfDestruction", "StrikeOfDestrStr", "StrikeOfDestructionProficiency", "StrikeOfDestructionMastery")]
    [TestCase("TwistingSlash", "TwistingSlashStreng", "TwistingSlashStren", "TwistingSlashMastery")]
    [TestCase("RagefulBlow", "RagefulBlowStreng", "RagefulBlowMastery")]
    [TestCase("SwellLife", "SwellLifeStrengt", "SwellLifeProficiency", "SwellLifeMastery")]
    [TestCase("SoulBarrier", "SoulBarrierStrength", "SoulBarrierProficie", "SoulBarrierMastery")]
    [TestCase("ExpansionOfWizardry", "ExpansionOfWizStreng", "ExpansionOfWizMas")]
    [TestCase("TripleShot", "TripleShotStrengthener", "TripleShotMastery")]
    [TestCase("MultiShot", "MultiShotStrengthener", "MultiShotMastery")]
    [TestCase("DrainLife", "DrainLifeStrengthener", "DrainLifeMastery")]
    [TestCase("Berserker", "BerserkerStrengthener", "BerserkerProficiency", "BerserkerMastery")]
    [TestCase("FireScream", "FireScreamStren", "FireScreamMastery")]
    [TestCase("FireBurst", "FireBurstStreng", "FireBurstMastery")]
    [TestCase("Earthshake", "EarthshakeStreng", "EarthshakeMastery")]
    [TestCase("ChainDrive", "ChainDriveStrengthener", "ChainDriveMastery")]
    [TestCase("DragonRoar", "DragonRoarStrengthener", "DragonRoarMastery")]
    [TestCase("KillingBlow", "KillingBlowStrengthener", "KillingBlowMastery")]
    [TestCase("BeastUppercut", "BeastUppercutStrengthener", "BeastUppercutMastery")]
    [TestCase("DragonSlasher", "DragonSlasherStrengthener", "DragonSlasherMastery")]
    [TestCase("FlameStrike", "FlameStrikeStrengthener", "FlameStrikeMastery")]
    [TestCase("IceStorm", "IceStormStrengthener", "IceStormMastery")]
    [TestCase("Innovation", "InnovationStrengthener")]
    [TestCase("Weakness", "WeaknessStrengthener")]
    [TestCase("ChainLightning", "ChainLightningStr")]
    [TestCase("InfinityArrow", "InfinityArrowStr")]
    [TestCase("FireSlash", "BloodAttackStrengthen", "FireSlashMastery")]
    [TestCase("Cometfall", "BlastStrengthener")]
    public void MasterSkillsAreNamedAfterTheirSkill(string skill, params string[] masterSkills)
    {
        var names = GetVietnameseNames();
        Assert.Multiple(() =>
        {
            foreach (var masterSkill in masterSkills)
            {
                Assert.That(names[masterSkill], Does.EndWith(names[skill]), masterSkill);
            }
        });
    }

    /// <summary>The update replaces the old names and keeps the ones the host changed.</summary>
    /// <param name="isClassic">Whether it's a Classic database.</param>
    [TestCase(false)]
    [TestCase(true)]
    public async Task TheUpdateReplacesOnlyUnchangedNamesAsync(bool isClassic)
    {
        var (context, gameConfiguration) = await CreateAsync(isClassic).ConfigureAwait(false);
        var linked = gameConfiguration.Skills.Where(skill => skill.Name.SourceKey?.StartsWith("SkillNames/", StringComparison.Ordinal) is true).ToList();
        Assert.That(linked, Has.Count.GreaterThan(20));
        foreach (var skill in linked)
        {
            skill.Name = skill.Name.WithTranslation(Vietnamese, OldName).WithSourceStamp();
        }

        var vietnameseOfTheHost = linked[0];
        vietnameseOfTheHost.Name = vietnameseOfTheHost.Name.WithTranslation(Vietnamese, "Tên của chủ máy");
        var englishOfTheHost = linked[1];
        englishOfTheHost.Name = englishOfTheHost.Name.WithTranslation(CultureInfo.GetCultureInfo(LocalizedString.NeutralLanguageCode), "Name of the host");
        var withoutSource = linked[2];
        withoutSource.Name = new LocalizedString("A skill of the host");

        await CreateUpdate(isClassic).ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);

        var names = GetVietnameseNames();
        Assert.Multiple(() =>
        {
            Assert.That(vietnameseOfTheHost.Name.GetTranslation(Vietnamese), Is.EqualTo("Tên của chủ máy"));
            Assert.That(englishOfTheHost.Name.ValueInNeutralLanguage, Is.EqualTo("Name of the host"));
            Assert.That(withoutSource.Name, Is.EqualTo(new LocalizedString("A skill of the host")));
            foreach (var skill in linked.Skip(3))
            {
                var key = skill.Name.SourceKey!["SkillNames/".Length..];
                Assert.That(skill.Name.GetTranslation(Vietnamese), Is.EqualTo(names[key]), key);
                Assert.That(skill.Name.IsUnchangedSinceSourceStamp, Is.True, key);
            }
        });
    }

    /// <summary>The update changes nothing in a new database.</summary>
    /// <param name="isClassic">Whether it's a Classic database.</param>
    [TestCase(false)]
    [TestCase(true)]
    public async Task ANewDatabaseHasTheNamesAsync(bool isClassic)
    {
        var (context, gameConfiguration) = await CreateAsync(isClassic).ConfigureAwait(false);
        var before = gameConfiguration.Skills.Select(skill => skill.Name).ToList();

        await CreateUpdate(isClassic).ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);

        Assert.That(gameConfiguration.Skills.Select(skill => skill.Name), Is.EqualTo(before));
    }

    private static UpdatePlugInBase CreateUpdate(bool isClassic)
        => isClassic ? new SkillNamesUpdatePlugIn097d() : new SkillNamesUpdatePlugInSeason6();

    private static Dictionary<string, string> GetVietnameseNames()
        => SkillNames.ResourceManager.GetResourceSet(Vietnamese, true, false)!
            .Cast<DictionaryEntry>()
            .ToDictionary(entry => (string)entry.Key, entry => (string)entry.Value!);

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
