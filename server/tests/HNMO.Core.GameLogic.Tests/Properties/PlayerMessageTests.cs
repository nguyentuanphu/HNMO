// <copyright file="PlayerMessageTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Properties;

using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using HNMO.GameLogic.Properties;

/// <summary>Tests the texts for players in both languages.</summary>
[TestFixture]
internal class PlayerMessageTests
{
    private static readonly CultureInfo Vietnamese = CultureInfo.GetCultureInfo("vi");

    [TearDown]
    public void ResetCulture() => PlayerMessage.Culture = null;

    [Test]
    public void BothLanguagesHaveAllTexts()
    {
        var names = typeof(PlayerMessage).GetProperties(BindingFlags.Public | BindingFlags.Static).Where(x => x.PropertyType == typeof(string)).Select(x => x.Name).ToList();
        Assert.That(names, Has.Count.EqualTo(368));
        Assert.That(GetTexts(CultureInfo.InvariantCulture).Keys, Is.EquivalentTo(names));
        Assert.That(GetTexts(Vietnamese).Keys, Is.EquivalentTo(names));
    }

    [Test]
    public void TextsAreComplete()
    {
        var vietnamese = GetTexts(Vietnamese);
        foreach (var (name, english) in GetTexts(CultureInfo.InvariantCulture))
        {
            Assert.That(english.Trim(), Is.EqualTo(english).And.Not.Empty, name);
            Assert.That(vietnamese[name].Trim(), Is.EqualTo(vietnamese[name]).And.Not.Empty, name);
            var used = GetPlaceholders(english);
            Assert.That(GetPlaceholders(vietnamese[name]), Is.EqualTo(used), name);
            Assert.That(used, Is.EqualTo(Enumerable.Range(0, used.Count)), name);
            object[] values = [.. used.Cast<object>()];
            Assert.That(() => string.Format(CultureInfo.InvariantCulture, english, values), Throws.Nothing, name);
            Assert.That(() => string.Format(CultureInfo.InvariantCulture, vietnamese[name], values), Throws.Nothing, name);
        }
    }

    [Test]
    public void CultureSelectsTheLanguage()
    {
        PlayerMessage.Culture = CultureInfo.InvariantCulture;
        Assert.That(PlayerMessage.InventoryFull, Is.EqualTo("Your inventory is full."));
        PlayerMessage.Culture = CultureInfo.GetCultureInfo("vi-VN");
        Assert.That(PlayerMessage.InventoryFull, Is.EqualTo("Hành trang của bạn đã đầy."));
    }

    private static Dictionary<string, string> GetTexts(CultureInfo culture)
        => PlayerMessage.ResourceManager.GetResourceSet(culture, true, false)!.Cast<DictionaryEntry>().ToDictionary(x => (string)x.Key, x => (string)x.Value!);

    private static List<int> GetPlaceholders(string text)
        => [.. Regex.Matches(text, @"\{(\d+)[^}]*\}").Select(x => int.Parse(x.Groups[1].Value, CultureInfo.InvariantCulture)).Distinct().Order()];
}
