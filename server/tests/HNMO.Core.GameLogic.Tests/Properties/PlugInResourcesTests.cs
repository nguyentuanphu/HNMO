// <copyright file="PlugInResourcesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Properties;

using System.Collections;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Reflection;
using System.Text;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.Properties;

/// <summary>Tests for the names and descriptions of the plug-ins.</summary>
[TestFixture]
internal class PlugInResourcesTests
{
    private static readonly CultureInfo Vietnamese = CultureInfo.GetCultureInfo("vi");

    [TearDown]
    public void ResetCulture() => PlugInResources.Culture = null;

    /// <summary>Both languages have the same texts, and each one has its property.</summary>
    [Test]
    public void BothLanguagesHaveAllTexts()
    {
        var names = typeof(PlugInResources).GetProperties(BindingFlags.Public | BindingFlags.Static).Where(x => x.PropertyType == typeof(string)).Select(x => x.Name).ToList();
        foreach (var culture in new[] { CultureInfo.InvariantCulture, Vietnamese })
        {
            var texts = PlugInResources.ResourceManager.GetResourceSet(culture, true, false)!.Cast<DictionaryEntry>().ToDictionary(x => (string)x.Key, x => (string)x.Value!);
            Assert.That(texts.Keys, Is.EquivalentTo(names));
            Assert.That(texts.Values, Has.All.Matches<string>(x => x.Length > 0 && x == x.Trim()));
        }
    }

    /// <summary>Each command has its own name and description in both languages, and they fit into the packet.</summary>
    /// <remarks>Only one Vietnamese name of the specification is too long, by one letter. The packet cuts it.</remarks>
    [Test]
    public void CommandsHaveTheirTexts()
    {
        var commands = typeof(IChatCommandPlugIn).Assembly.GetTypes().Where(x => !x.IsAbstract && x.IsAssignableTo(typeof(IChatCommandPlugIn))).ToList();
        Assert.That(commands, Has.Count.EqualTo(ChatCommands.ChatCommandTable.Lines.Count));
        foreach (var command in commands)
        {
            var display = command.GetCustomAttribute<DisplayAttribute>();
            Assert.That((display?.ResourceType, display?.Name), Is.EqualTo((typeof(PlugInResources), $"{GetPrefix(command)}_Name")));
            Assert.That(display!.Description, Is.EqualTo($"{GetPrefix(command)}_Description"));
            PlugInResources.Culture = CultureInfo.InvariantCulture;
            var (name, description) = (display.GetName()!, display.GetDescription()!);
            PlugInResources.Culture = Vietnamese;
            Assert.That(display.GetName(), Is.Not.EqualTo(name));
            Assert.That(display.GetDescription(), Is.Not.EqualTo(description));
            Assert.That(new[] { name, display.GetName()! }.Max(Encoding.UTF8.GetByteCount), Is.LessThanOrEqualTo(command == typeof(SkipMiniGameWaitChatCommandPlugIn) ? 50 : 48), command.Name);
            Assert.That(new[] { description, display.GetDescription()! }.Max(Encoding.UTF8.GetByteCount), Is.LessThanOrEqualTo(256), command.Name);
        }
    }

    private static string GetPrefix(Type command) => command == typeof(ShowNpcIdsChatCommand) ? $"{command.Name}_{command.Name}" : command.Name;
}
