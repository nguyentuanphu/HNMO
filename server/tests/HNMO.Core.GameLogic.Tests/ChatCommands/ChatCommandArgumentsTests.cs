// <copyright file="ChatCommandArgumentsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.ChatCommands;

using System.ComponentModel.DataAnnotations;
using System.Reflection;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns.ChatCommands;

/// <summary>Tests for reading the values of commands.</summary>
[TestFixture]
internal sealed class ChatCommandArgumentsTests : ChatCommandTestBase
{
    /// <summary>Values stand in the order of the properties, or behind their names. Something wrong is told, and nothing happens.</summary>
    /// <param name="message">The message.</param>
    /// <param name="expected">What the player is told.</param>
    /// <returns>The task.</returns>
    [TestCase("/test red 5", "red 5 - - -")]
    [TestCase("/test  RED   10  1 name", "red 10 True name -")]
    [TestCase("/test red 5 0 a 2 c d", "red 5 False a -")]
    [TestCase("/test red 5 false", "red 5 False - -")]
    [TestCase("/test Count=7 COLOR=blue other flag=TRUE x=y", "blue 7 True - -")]
    [TestCase("/test red 5 true x=y", "BlueNormal: The value color is missing.")]
    [TestCase("/test red 5 true =y", "BlueNormal: The value color is missing.")]
    [TestCase("/test color=red count=5 name=", "red 5 -  -")]
    [TestCase("/test", "BlueNormal: The number of values is wrong. Needed: 2, given: 0.")]
    [TestCase("/test red", "BlueNormal: The number of values is wrong. Needed: 2, given: 1.")]
    [TestCase("/test color=red name=x", "BlueNormal: The value count is missing.")]
    [TestCase("/test green 5", "BlueNormal: The value of color has the wrong form. It needs: red|blue")]
    [TestCase("/test red 0", "BlueNormal: The value of count has the wrong form. It needs: 1-10")]
    [TestCase("/test red 11", "BlueNormal: The value of count has the wrong form. It needs: 1-10")]
    [TestCase("/test red 300", "BlueNormal: The value of count has the wrong form. It needs: 1-10")]
    [TestCase("/test red five", "BlueNormal: The value of count has the wrong form. It needs: 1-10")]
    [TestCase("/test red 5 true a 0", "BlueNormal: The value of plain has the wrong form. It needs: 1-2147483647")]
    [TestCase("/test color=red count=0", "BlueNormal: The value of count has the wrong form. It needs: 1-10")]
    [TestCase("/test red 5 yes", "BlueNormal: The value of flag has the wrong form. It needs: Boolean")]
    public async Task ReadAsync(string message, string expected)
    {
        this.Add<TestCommand>();
        Assert.That(await this.WriteAsync(this.Bob, message).ConfigureAwait(false), Is.EqualTo(expected.StartsWith("Blue", StringComparison.Ordinal) ? expected : $"BlueNormal: {expected}"));
    }

    /// <summary>A name of one letter counts, too.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OneLetterAsync()
    {
        this.Add<ShortCommand>();
        Assert.That(await this.WriteAsync(this.Bob, "/short 4").ConfigureAwait(false), Is.EqualTo("BlueNormal: The value of n has the wrong form. It needs: 1-3"));
        Assert.That(await this.WriteAsync(this.Bob, "/short n=2").ConfigureAwait(false), Is.EqualTo("BlueNormal: 2"));
    }

    /// <summary>An error of a command is only logged.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ErrorAsync()
    {
        this.Add<TestCommand>();
        Assert.That(await this.WriteAsync(this.Bob, "/test red 9 false error").ConfigureAwait(false), Is.Empty);
        Assert.That(this.World.Logger.Errors.OfType<Exception>().Select(x => x.Message), Is.EqualTo(new[] { "test" }));
        this.World.Logger.Errors.Clear();
    }

    /// <summary>What is needed stands in other brackets than the rest.</summary>
    [Test]
    public void Usage()
    {
        Assert.That(typeof(TestCommand).GetCustomAttribute<ChatCommandHelpAttribute>()!.Usage, Is.EqualTo("/test {color: red|blue} {count: 1-10} {flag} {name} {plain} {item: ItemNumber}"));
        Assert.That(new ChatCommandHelpAttribute("/none").Usage, Is.EqualTo("/none"));
    }

    /// <summary>The generated code knows all values, and the same as a look at the types.</summary>
    [Test]
    public void Generated()
    {
        var types = typeof(ArgumentsBase).Assembly.GetTypes().Where(x => x.IsAssignableTo(typeof(ArgumentsBase))).ToList();
        Assert.That(types, Has.Count.GreaterThan(5));
        foreach (var type in types)
        {
            var properties = ChatCommandArguments.GetProperties(type);
            Assert.That(properties.Select(Describe), Is.EqualTo(ChatCommandArguments.CreatePropertiesByReflection(type).Select(Describe)), type.Name);
            Assert.That(properties.Select(x => x.SetValue.Target), Has.None.InstanceOf<PropertyInfo>(), type.Name);
        }
    }

    /// <summary>Every command stands in the table of the specification: its type, identifier, key, status, and whether it works by default.</summary>
    [Test]
    public void Table()
    {
        var types = typeof(IChatCommandPlugIn).Assembly.GetTypes().Where(x => x is { IsClass: true, IsAbstract: false } && x.IsAssignableTo(typeof(IChatCommandPlugIn)));
        Assert.That(types.Select(Describe).Order(StringComparer.Ordinal), Is.EqualTo(ChatCommandTable.Lines.Order(StringComparer.Ordinal)));

        static string Describe(Type type)
        {
            var command = (IChatCommandPlugIn)Activator.CreateInstance(type)!;
            Assert.That(type.GetCustomAttribute<ChatCommandHelpAttribute>()?.Command, Is.EqualTo(command.Key), type.Name);
            Assert.That(type.GetCustomAttribute<PlugInAttribute>(), Is.Not.Null, type.Name);
            return $"{command.Key} {type.Name} {type.GUID.ToString().ToUpperInvariant()} {command.MinCharacterStatusRequirement} {(command is IDisabledByDefault ? "off" : "on")}";
        }
    }

    private static string Describe(ChatCommandArgumentProperty property)
        => $"{property.Name} {property.Type} {property.Argument?.ShortName} {property.Argument?.IsRequired} {string.Join(',', property.ValidValues?.ValidValues ?? [])} {property.Range?.Minimum} {property.Range?.Maximum} {property.ValueReference?.Kind} {property.ValueReference?.GroupWith}";

    /// <summary>The numbers of the references are fixed.</summary>
    [Test]
    public void References()
        => Assert.That(
            Enum.GetValues<ChatCommandValueReference>().Select(x => $"{x} {(int)x}"),
            Is.EqualTo(new[]
            {
                "None 0", "CharacterName 1", "AccountName 2", "GuildName 3", "Map 4", "MapCoordinateX 5", "MapCoordinateY 6", "ItemGroup 7", "ItemNumber 8", "MonsterNumber 9", "ObjectId 10",
                "SkillNumber 11", "LanguageIsoCode 12",
            }));

    /// <summary>Values of all kinds.</summary>
    public class TestArgs : ArgumentsBase
    {
        /// <summary>Gets or sets the color.</summary>
        [Argument("color")]
        [ValidValues("red", "blue")]
        public string Color { get; set; } = string.Empty;

        /// <summary>Gets or sets the count.</summary>
        [Argument("count")]
        [Range(1, 10)]
        public byte Count { get; set; }

        /// <summary>Gets or sets the flag.</summary>
        [Argument("flag", false)]
        public bool? Flag { get; set; }

        /// <summary>Gets or sets the name.</summary>
        [Argument("name", false)]
        public string? Name { get; set; }

        /// <summary>Gets or sets a value which has no short name.</summary>
        [Argument(isRequired: false)]
        [Range(1, int.MaxValue)]
        public int? Plain { get; set; }

        /// <summary>Gets or sets an item.</summary>
        [Argument("item", false)]
        [ValueReference(ChatCommandValueReference.ItemNumber)]
        public string? Item { get; set; }

        /// <summary>Gets or sets what players can't write.</summary>
        public string? Hidden { get; set; }
    }

    /// <summary>One value with a very short name.</summary>
    public class ShortArgs : ArgumentsBase
    {
        /// <summary>Gets or sets the count.</summary>
        [Argument("n")]
        [Range(1, 3)]
        public byte Count { get; set; }
    }

    [PlugIn]
    [Guid("0B6F2D0E-7C43-4B0A-9A55-6E1D9C2F8A47")]
    [ChatCommandHelp("/short", typeof(ShortArgs))]
    private sealed class ShortCommand : ChatCommandPlugInBase<ShortArgs>
    {
        public override string Key => "/short";

        public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.Normal;

        protected override ValueTask DoHandleCommandAsync(Player player, ShortArgs arguments)
        {
            Show(player, () => "{0}", arguments.Count);
            return default;
        }
    }

    [PlugIn]
    [Guid("5D7E41E5-6E0B-4B8E-9D58-3A0C7C6B0D21")]
    [ChatCommandHelp("/test", typeof(TestArgs))]
    private sealed class TestCommand : ChatCommandPlugInBase<TestArgs>
    {
        public override string Key => "/test";

        public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.Normal;

        protected override ValueTask DoHandleCommandAsync(Player player, TestArgs arguments)
        {
            if (arguments.Name == "error")
            {
                throw new InvalidOperationException("test");
            }

            Show(player, () => "{0} {1} {2} {3} {4}", arguments.Color, arguments.Count, arguments.Flag?.ToString() ?? "-", arguments.Name ?? "-", arguments.Hidden ?? "-");
            return default;
        }
    }
}
