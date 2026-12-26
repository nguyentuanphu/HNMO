// <copyright file="PlugInResourcesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests.Properties;

using System.Collections;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Reflection;
using HNMO.Core.PlugIns;
using HNMO.GameServer.MessageHandler;
using HNMO.GameServer.MessageHandler.MuHelper;
using HNMO.GameServer.Properties;
using HNMO.GameServer.RemoteView;
using HNMO.GameServer.RemoteView.World;

/// <summary>Tests for the names and descriptions which the host sees.</summary>
[TestFixture]
internal sealed class PlugInResourcesTests
{
    private static readonly CultureInfo Vietnamese = CultureInfo.GetCultureInfo("vi");

    private static IReadOnlyList<Type> PlugIns => [.. typeof(PlugInResources).Assembly.GetTypes().Where(x => x.GetCustomAttribute<PlugInAttribute>(false) is not null)];

    [TearDown]
    public void ResetCulture() => PlugInResources.Culture = null;

    /// <summary>Both languages have the same texts, each one has its property, and each one is used.</summary>
    [Test]
    public void BothLanguagesHaveAllTexts()
    {
        var keys = PlugIns.Select(GetKey).SelectMany(x => new[] { $"{x}_Name", $"{x}_Description" }).ToList();
        var properties = typeof(PlugInResources).GetProperties(BindingFlags.Public | BindingFlags.Static).Where(x => x.PropertyType == typeof(string)).ToList();
        Assert.That(properties.Select(x => x.Name), Is.EquivalentTo(keys));
        foreach (var culture in new[] { CultureInfo.InvariantCulture, Vietnamese })
        {
            var texts = PlugInResources.ResourceManager.GetResourceSet(culture, true, false)!.Cast<DictionaryEntry>().ToDictionary(x => (string)x.Key, x => (string)x.Value!);
            Assert.That(texts.Keys, Is.EquivalentTo(keys));
            Assert.That(texts.Values, Has.All.Matches<string>(x => x.Length > 0 && x == x.Trim()));
            PlugInResources.Culture = culture;
            Assert.That(properties.Select(x => (string)x.GetValue(null)!), Is.EqualTo(properties.Select(x => texts[x.Name])));
        }
    }

    /// <summary>Each plug-in shows its own name and description in both languages. No two of them have the same name.</summary>
    [Test]
    public void PlugInsHaveTheirTexts()
    {
        Assert.That(PlugIns, Has.Count.EqualTo(457));
        List<string> english = [];
        List<string> vietnamese = [];
        Assert.Multiple(() =>
        {
            foreach (var plugIn in PlugIns)
            {
                var display = plugIn.GetCustomAttribute<DisplayAttribute>(false);
                Assert.That((display?.ResourceType, display?.Name, display?.Description), Is.EqualTo((typeof(PlugInResources), $"{GetKey(plugIn)}_Name", $"{GetKey(plugIn)}_Description")), plugIn.Name);
                PlugInResources.Culture = CultureInfo.InvariantCulture;
                english.Add(display!.GetName()!);
                var description = display.GetDescription();
                PlugInResources.Culture = Vietnamese;
                vietnamese.Add(display.GetName()!);
                Assert.That(display.GetDescription(), Is.Not.EqualTo(description), plugIn.Name);
            }
        });
        Assert.That(english, Is.Unique);
        Assert.That(vietnamese, Is.Unique);
    }

    /// <summary>Some names, also with the version of the client.</summary>
    /// <param name="plugIn">The plug-in.</param>
    /// <param name="english">The English name.</param>
    /// <param name="vietnamese">The Vietnamese name.</param>
    [TestCase(typeof(TalkNpcHandlerPlugIn075), "Talk NPC handler (client 0.75)", "Nói chuyện với NPC (xử lý, client 0.75)")]
    [TestCase(typeof(EnterMarketPlaceHandlerPlugIn), "Enter market place handler", "Chợ: đi và về (xử lý)")]
    [TestCase(typeof(MuHelperGroupHandler), "Helper group handler", "Nhóm gói tin trợ thủ (xử lý)")]
    [TestCase(typeof(ObjectMovedPlugInExtended), "Object moved view (extended client)", "Di chuyển (hiển thị, client mở rộng)")]
    [TestCase(typeof(ItemSerializer075), "Item serializer (client 0.75)", "Ghi vật phẩm (hiển thị, client 0.75)")]
    public void Names(Type plugIn, string english, string vietnamese)
    {
        var display = plugIn.GetCustomAttribute<DisplayAttribute>(false)!;
        PlugInResources.Culture = CultureInfo.InvariantCulture;
        Assert.That(display.GetName(), Is.EqualTo(english));
        PlugInResources.Culture = Vietnamese;
        Assert.That(display.GetName(), Is.EqualTo(vietnamese));
    }

    /// <summary>The texts are called like the plug-in, except for one.</summary>
    private static string GetKey(Type plugIn) => plugIn == typeof(EnterMarketPlaceHandlerPlugIn) ? "EnterMarketPlace" : plugIn.Name;
}
