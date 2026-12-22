// <copyright file="TextTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Tests;

using System.Collections;
using System.Globalization;
using System.Resources;
using System.Text.RegularExpressions;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Properties;

/// <summary>
/// Compares all texts of the project with the list of texts.
/// </summary>
[TestFixture]
internal partial class TextTests
{
    private static readonly CultureInfo Vietnamese = new("vi");

    private static readonly IReadOnlyDictionary<string, Text[]> Texts = ContractTests.ReadCatalog("texts.contract").ToDictionary(x => x.Key, x => x.Value.Select(Parse).ToArray());

    private static IEnumerable<string> Files => Texts.Keys;

    private static IEnumerable<string> TextProperties => typeof(Resources).GetProperties().Where(x => x.PropertyType == typeof(string)).Select(x => x.Name);

    [TearDown]
    public void ResetCulture() => Resources.Culture = null;

    /// <summary>Every text of both languages is listed, and every listed text exists.</summary>
    /// <param name="file">The name of the resources.</param>
    [TestCaseSource(nameof(Files))]
    public void TextsMatchTheList(string file)
    {
        Assert.That(ReadTexts(file, CultureInfo.InvariantCulture), Is.EquivalentTo(Texts[file].Select(x => (x.Key, x.English))));
        Assert.That(ReadTexts(file, Vietnamese), Is.EquivalentTo(Texts[file].Select(x => (x.Key, x.Vietnamese))));
    }

    /// <summary>Both languages use exactly the arguments from zero to the listed number.</summary>
    /// <param name="file">The name of the resources.</param>
    [TestCaseSource(nameof(Files))]
    public void TextsHaveTheListedArguments(string file)
    {
        foreach (var culture in new[] { CultureInfo.InvariantCulture, Vietnamese })
        {
            var texts = ReadTexts(file, culture).ToDictionary(x => x.Key, x => x.Text);
            foreach (var text in Texts[file])
            {
                Assert.That(FindArguments(texts[text.Key]), Is.EquivalentTo(Enumerable.Range(0, text.ArgumentCount).Select(x => $"{x}")), text.Key);
            }
        }
    }

    [Test]
    public void ListIsComplete()
    {
        Assert.That(Texts.Select(x => (x.Key, x.Value.Length)), Is.EqualTo(new[] { ("Properties.Resources", 30), ("Properties.ModelResources", 53) }));
        Assert.That(typeof(Resources).Assembly.GetManifestResourceNames(), Is.EquivalentTo(Files.Select(x => $"HNMO.DataModel.{x}.resources")));
        Assert.That(CultureHelper.GetAvailableCultures<Resources>().Select(x => x.Name), Is.EqualTo(new[] { "en", "vi" }));
    }

    /// <summary>The names of the days have no properties.</summary>
    [Test]
    public void PropertiesReturnTheTexts()
    {
        var days = Enum.GetNames<DayOfWeek>().Select(x => $"DayOfWeek_{x}");
        Assert.That(TextProperties.Concat(days), Is.EquivalentTo(Texts["Properties.Resources"].Select(x => x.Key)));

        foreach (var name in TextProperties)
        {
            var text = Texts["Properties.Resources"].Single(x => x.Key == name);
            var property = typeof(Resources).GetProperty(name)!;
            Resources.Culture = Vietnamese;
            Assert.That(property.GetValue(null), Is.EqualTo(text.Vietnamese), name);
            Resources.Culture = new("en");
            Assert.That(property.GetValue(null), Is.EqualTo(text.English), name);
        }
    }

    /// <summary>The culture of the class counts more than that of the user interface, which counts when the class has none.</summary>
    [Test]
    [SetCulture("en-US")]
    [SetUICulture("vi-VN")]
    public void CultureOfTheClassComesFirst()
    {
        Assert.That(Resources.Culture, Is.Null);
        Assert.That(Resources.TerrainSet, Is.EqualTo("Đặt"));

        Resources.Culture = new("en-US");
        Assert.That(Resources.TerrainSet, Is.EqualTo("Set"));
    }

    [Test]
    public void ResourceManagerIsShared()
    {
        Assert.That(Resources.ResourceManager.BaseName, Is.EqualTo("HNMO.DataModel.Properties.Resources"));
        Assert.That(Resources.ResourceManager, Is.SameAs(Resources.ResourceManager));
    }

    /// <summary>DM-055 for the other language and for classes which inherit from the model.</summary>
    [Test]
    public void ModelTypesHaveTheirCaptions()
    {
        Assert.That(typeof(AreaSkillSettings).GetTypeCaption(Vietnamese), Is.EqualTo("Cài đặt kỹ năng vùng"));
        Assert.That(typeof(TestSettings).GetTypeCaption(Vietnamese), Is.EqualTo("Cài đặt kỹ năng vùng"));
        Assert.That(typeof(TestSettings).GetPropertyCaption("FrustumDistance", Vietnamese), Is.EqualTo("Khoảng cách hình nón"));
        Assert.That(typeof(CastleSiegeConfiguration).GetPluralizedTypeCaption(Vietnamese), Is.EqualTo("Công thành chiến"));
        Assert.That(TerrainAttributeType.Water.GetEnumCaption(Vietnamese), Is.EqualTo("Nước"));
    }

    /// <summary>The descriptions of these types are empty in both languages.</summary>
    /// <param name="type">The type.</param>
    [TestCase(typeof(MasterSkillDefinition))]
    [TestCase(typeof(AreaSkillSettings))]
    [TestCase(typeof(BattleType))]
    [TestCase(typeof(Configuration.Quests.QuestRewardType))]
    public void DescriptionsAreEmpty(Type type)
    {
        foreach (var culture in new[] { new CultureInfo("en"), Vietnamese })
        {
            Assert.That(type.GetTypeDescription(culture), Is.Empty);
            Assert.That(type.GetProperties().Select(x => type.GetPropertyDescription(x.Name, culture)), Is.All.Empty);
        }
    }

    private static IEnumerable<(string Key, string Text)> ReadTexts(string file, CultureInfo culture)
    {
        var texts = new ResourceManager($"HNMO.DataModel.{file}", typeof(Resources).Assembly).GetResourceSet(culture, true, false)!;
        return texts.Cast<DictionaryEntry>().Select(x => ((string)x.Key, (string)x.Value!));
    }

    private static IEnumerable<string> FindArguments(string text) => Argument().Matches(text).Select(x => x.Groups[1].Value).Distinct();

    private static Text Parse(string line)
    {
        var parts = Line().Match(line);
        Assert.That(parts.Success, Is.True, line);
        return new(parts.Groups[1].Value, int.Parse(parts.Groups[2].Value, CultureInfo.InvariantCulture), parts.Groups[3].Value, parts.Groups[4].Value);
    }

    [GeneratedRegex(@"\{(\d+)")]
    private static partial Regex Argument();

    [GeneratedRegex("""^(\w+) (\d+) "([^"]+)" "([^"]+)"$""")]
    private static partial Regex Line();

    private sealed record Text(string Key, int ArgumentCount, string English, string Vietnamese);

    private class TestSettings : AreaSkillSettings;
}
