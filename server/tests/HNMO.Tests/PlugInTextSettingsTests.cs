// <copyright file="PlugInTextSettingsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using HNMO.GameLogic;
using HNMO.Interfaces;
using HNMO.PlugIns;

/// <summary>
/// Settings of plug-ins with texts can be read in every form in which a database may hold them. A database can hold a text as an
/// object with its value, when the settings were written without the converter; the plug-in then used its defaults.
/// </summary>
[TestFixture]
public class PlugInTextSettingsTests
{
    private static readonly JsonSerializerOptions ServerOptions = new() { Converters = { new LocalizedStringJsonConverter() }, ReferenceHandler = ReferenceHandler.Preserve };

    /// <summary>The default settings of every plug-in which has a text in them, whatever the season is.</summary>
    /// <returns>The plug-ins.</returns>
    public static IEnumerable<TestCaseData> PlugInsWithTexts()
        => PlugInManager.DiscoverPlugInTypes(typeof(GameContext).Assembly)
            .Where(type => !type.IsAbstract && type.IsAssignableTo(typeof(ISupportDefaultCustomConfiguration)))
            .Where(type => type.GetConstructor(Type.EmptyTypes) is not null)
            .Select(type => (Type: type, Settings: ((ISupportDefaultCustomConfiguration)Activator.CreateInstance(type)!).CreateDefaultConfig()))
            .Where(plugIn => InObjectForm(plugIn.Settings).Contains(nameof(LocalizedString.ValueInNeutralLanguage), StringComparison.Ordinal))
            .Select(plugIn => new TestCaseData(plugIn.Settings).SetArgDisplayNames(plugIn.Type.Name));

    /// <summary>The old object form gives the same settings as the text form.</summary>
    /// <param name="settings">The settings.</param>
    [TestCaseSource(nameof(PlugInsWithTexts))]
    public void TextsInTheObjectFormAreRead(object settings)
    {
        var text = JsonSerializer.Serialize(settings, settings.GetType(), ServerOptions);
        var withObjects = InObjectForm(settings);

        var read = new PlugInConfiguration { CustomConfiguration = withObjects }.GetConfiguration(settings.GetType(), ReferenceHandler.Preserve);

        Assert.That(JsonSerializer.Serialize(read, settings.GetType(), ServerOptions), Is.EqualTo(text));
    }

    /// <summary>A serializer which doesn't know the converter writes a text as well, so no new database gets the object form.</summary>
    [Test]
    public void ATextIsATextForEverySerializer()
    {
        LocalizedString text = "Hello||vi=Xin chào";
        var json = JsonSerializer.Serialize(new { Text = text });
        Assert.That(JsonNode.Parse(json)!["Text"]!.GetValue<string>(), Is.EqualTo(text.Value));
    }

    /// <summary>An empty text stays empty, further properties don't matter, an object without a text gives an empty one, and a number is refused.</summary>
    [Test]
    public void OnlyATextIsRead()
    {
        Assert.Multiple(() =>
        {
            Assert.That(JsonSerializer.Deserialize<LocalizedString>("""{"Value":null,"ValueInNeutralLanguage":""}""").Value, Is.Null);
            Assert.That(JsonSerializer.Deserialize<LocalizedString>("""{"More":{"Value":"no"},"Value":"yes","List":[1,{}]}""").Value, Is.EqualTo("yes"));
            Assert.That(JsonSerializer.Deserialize<LocalizedString>("""{"value":"small letters"}""").Value, Is.EqualTo("small letters"));
            Assert.That(JsonSerializer.Deserialize<LocalizedString>("""{"Other":"text"}""").Value, Is.Null);
            Assert.That(JsonSerializer.Deserialize<LocalizedString>("""{"Value":5}""").Value, Is.Null);
            Assert.That(JsonSerializer.Deserialize<LocalizedString[]>("""[{},"next"]""")!.Select(text => text.Value), Is.EqualTo(new[] { null, "next" }));
            Assert.That(() => JsonSerializer.Deserialize<LocalizedString>("5"), Throws.InstanceOf<JsonException>());
        });
    }

    private static string InObjectForm(object settings)
        => JsonSerializer.Serialize(settings, settings.GetType(), new JsonSerializerOptions { Converters = { new ObjectFormConverter() }, ReferenceHandler = ReferenceHandler.Preserve });

    /// <summary>Writes a text as a serializer without the converter did.</summary>
    private sealed class ObjectFormConverter : JsonConverter<LocalizedString>
    {
        /// <inheritdoc />
        public override LocalizedString Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => throw new NotSupportedException();

        /// <inheritdoc />
        public override void Write(Utf8JsonWriter writer, LocalizedString value, JsonSerializerOptions options)
        {
            writer.WriteStartObject();
            writer.WriteString(nameof(LocalizedString.Value), value.Value);
            writer.WriteString(nameof(LocalizedString.ValueInNeutralLanguage), value.ValueInNeutralLanguage);
            writer.WriteEndObject();
        }
    }
}
