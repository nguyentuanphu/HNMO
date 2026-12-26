// <copyright file="VietnameseResourcesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Localization;

using System.Collections;
using System.Globalization;
using System.Resources;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns;
using HNMO.Interfaces;
using HNMO.Persistence.Initialization;

/// <summary>Checks that built satellite assemblies contain the Vietnamese resource coverage.</summary>
[TestFixture]
public sealed class VietnameseResourcesTests
{
    /// <summary>Every nonempty text resource is available directly in the Vietnamese satellite.</summary>
    /// <param name="representativeType">A type in the assembly whose resources are checked.</param>
    [TestCase(typeof(GameConfiguration))]
    [TestCase(typeof(WebsiteConfiguration))]
    [TestCase(typeof(LocalizedString))]
    [TestCase(typeof(DataInitializationBase))]
    [TestCase(typeof(HNMO.Web.AdminPanel.Properties.Resources))]
    [TestCase(typeof(HNMO.Web.Map.Properties.Resources))]
    [TestCase(typeof(HNMO.Web.Shared.Properties.Resources))]
    public void NonemptyResourceTextsHaveVietnameseEntries(Type representativeType)
    {
        var assembly = representativeType.Assembly;
        var culture = CultureInfo.GetCultureInfo("vi");
        var count = 0;
        foreach (var name in assembly.GetManifestResourceNames().Where(name => name.EndsWith(".resources", StringComparison.Ordinal)))
        {
            var manager = new ResourceManager(name[..^".resources".Length], assembly);
            var english = manager.GetResourceSet(CultureInfo.InvariantCulture, true, false);
            var vietnamese = manager.GetResourceSet(culture, true, false);
            Assert.That(english, Is.Not.Null, name);
            Assert.That(vietnamese, Is.Not.Null, name);
            foreach (DictionaryEntry entry in english!)
            {
                if (entry.Value is not string text || string.IsNullOrWhiteSpace(text))
                {
                    continue;
                }

                count++;
                Assert.That(vietnamese!.GetString((string)entry.Key), Is.Not.Null.And.Not.Empty, $"{name}: {entry.Key}");
            }

            manager.ReleaseAllResources();
        }

        Assert.That(count, Is.Positive);
    }

    /// <summary>Every enum value shown in AdminPanel selectors has a distinct Vietnamese label.</summary>
    [Test]
    public void AdminPanelEnumSelectorsHaveVietnameseLabels()
    {
        var en = CultureInfo.InvariantCulture;
        var vi = CultureInfo.GetCultureInfo("vi");

        Assert.Multiple(() =>
        {
            foreach (var state in Enum.GetValues<CastleSiegeState>())
            {
                var enText = HNMO.Web.AdminPanel.Pages.CastleSiegeManagement.FormatState(state, en);
                var viText = HNMO.Web.AdminPanel.Pages.CastleSiegeManagement.FormatState(state, vi);
                Assert.That(viText, Is.Not.Empty.And.Not.EqualTo(state.ToString()).And.Not.EqualTo(enText), $"CastleSiegeState.{state}");
            }

            foreach (var trigger in Enum.GetValues<SpawnTrigger>())
            {
                var enText = HNMO.Web.AdminPanel.Pages.WorldEditor.FormatSpawnTrigger(trigger, en);
                var viText = HNMO.Web.AdminPanel.Pages.WorldEditor.FormatSpawnTrigger(trigger, vi);
                Assert.That(viText, Is.Not.Empty.And.Not.EqualTo(trigger.ToString()).And.Not.EqualTo(enText), $"SpawnTrigger.{trigger}");
            }

            foreach (var dir in Enum.GetValues<Direction>())
            {
                var enText = HNMO.Web.AdminPanel.Pages.WorldEditor.FormatDirection(dir, en);
                var viText = HNMO.Web.AdminPanel.Pages.WorldEditor.FormatDirection(dir, vi);
                Assert.That(viText, Is.Not.Empty.And.Not.EqualTo(dir.ToString()).And.Not.EqualTo(enText), $"Direction.{dir}");
            }
        });
    }
}
