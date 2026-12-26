// <copyright file="LocalizedUpdatePlugInNameTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using System.Globalization;
using HNMO.Persistence.Initialization.Updates;

/// <summary>
/// Tests that the names and descriptions of update plugins, which the updates page of the admin panel
/// shows, are localized in the language of the user interface.
/// </summary>
[TestFixture]
public class LocalizedUpdatePlugInNameTest
{
    /// <summary>
    /// Tests the name and description of the update which adds the crafting bonus attribute.
    /// </summary>
    /// <param name="culture">The culture of the user interface.</param>
    /// <param name="expectedName">The expected name.</param>
    [TestCase("en", "Add crafting bonus percentage attribute")]
    [TestCase("de", "Attribut für den Bonus der Erfolgsrate beim Kombinieren hinzufügen")]
    [TestCase("zh-CN", "添加合成成功率加成属性")]
    public void CraftingBonusUpdateIsLocalized(string culture, string expectedName)
    {
        AssertLocalized(new AddCraftingBonusPercentageAttributePlugInSeason6(), culture, expectedName);
    }

    /// <summary>
    /// Tests the name and description of the update which fixes the maximum item level of seed spheres.
    /// </summary>
    /// <param name="culture">The culture of the user interface.</param>
    /// <param name="expectedName">The expected name.</param>
    [TestCase("en", "Fix maximum item level of seed spheres")]
    [TestCase("de", "Maximale Gegenstandsstufe der Seed Spheres korrigieren")]
    [TestCase("zh-CN", "修正种子球的最大物品等级")]
    public void SeedSphereUpdateIsLocalized(string culture, string expectedName)
    {
        AssertLocalized(new FixSeedSphereMaximumItemLevelUpdatePlugIn(), culture, expectedName);
    }

    /// <summary>
    /// Tests the name and description of the update which restricts Horn of Fenrir to second class and up.
    /// </summary>
    /// <param name="culture">The culture of the user interface.</param>
    /// <param name="expectedName">The expected name.</param>
    [TestCase("en", "Horn of Fenrir: second class and up")]
    [TestCase("vi", "Sừng Sói Tinh: từ lớp nhân vật cấp 2 trở lên")]
    [TestCase("de", "Horn of Fenrir: ab der zweiten Klasse")]
    [TestCase("zh-CN", "炎狼兽之角：二转及以上职业可用")]
    public void FenrirSecondClassUpdateIsLocalized(string culture, string expectedName)
    {
        AssertLocalized(new FenrirSecondClassUpdatePlugIn(), culture, expectedName);
    }

    /// <summary>
    /// Tests the name and description of the update which adds the Lord's Mix.
    /// </summary>
    /// <param name="culture">The culture of the user interface.</param>
    /// <param name="expectedName">The expected name.</param>
    [TestCase("en", "Lord's Mix")]
    [TestCase("vi", "Lord's Mix")]
    [TestCase("de", "Lord's Mix")]
    [TestCase("zh-CN", "领主合成")]
    public void LordsMixUpdateIsLocalized(string culture, string expectedName)
    {
        AssertLocalized(new AddLordsMixUpdatePlugIn(), culture, expectedName);
    }

    /// <summary>
    /// Tests the name and description of the update which adds the fruit level table to Classic.
    /// </summary>
    /// <param name="culture">The culture of the user interface.</param>
    /// <param name="expectedName">The expected name.</param>
    [TestCase("en", "Classic 0.97d: fruit level table")]
    [TestCase("vi", "Classic 0.97d: bảng cấp trái cây")]
    [TestCase("de", "Classic 0.97d: Tabelle der Fruchtstufen")]
    [TestCase("zh-CN", "Classic 0.97d：果实等级表")]
    public void ClassicFruitUpdateIsLocalized(string culture, string expectedName)
    {
        AssertLocalized(new ClassicFruitLevelTableUpdatePlugIn(), culture, expectedName);
    }

    private static void AssertLocalized(UpdatePlugInBase updatePlugIn, string culture, string expectedName)
    {
        var previousCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
            var englishDescription = updatePlugIn.Description;
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);

            Assert.That(updatePlugIn.Name, Is.EqualTo(expectedName));
            Assert.That(updatePlugIn.Description, culture == "en" ? Is.EqualTo(englishDescription) : Is.Not.EqualTo(englishDescription));
        }
        finally
        {
            CultureInfo.CurrentUICulture = previousCulture;
        }
    }
}
