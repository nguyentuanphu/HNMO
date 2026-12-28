// <copyright file="LocalizedStringTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces.Tests;

using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>
/// Tests for <see cref="LocalizedString"/> and its JSON converter.
/// </summary>
[TestFixture]
internal class LocalizedStringTests
{
    /// <summary>The Turkish lower case of I is another letter.</summary>
    [Test]
    [SetCulture("tr-TR")]
    public void HashDoesNotDependOnTheCulture()
    {
        var hashes = new[] { "a||VI=1||ID=2", "a||vi=1||id=2" }.Select(value => new LocalizedString(value).ComputeContentHash()).ToArray();
        Assert.That(hashes[0], Is.EqualTo(hashes[1]));
    }

    private static readonly CultureInfo English = new("en");

    private static readonly CultureInfo Vietnamese = new("vi");

    private static readonly CultureInfo French = new("fr");

    private static readonly JsonSerializerOptions Json = new() { Converters = { new LocalizedStringJsonConverter() } };

    /// <summary>DM-062 for the conversions.</summary>
    /// <param name="value">The stored value.</param>
    /// <param name="neutral">The expected English text.</param>
    [TestCase(null, "")]
    [TestCase("", "")]
    [TestCase("Lorencia", "Lorencia")]
    [TestCase("Lorencia||vi=Lục Địa Lorencia||@src=MapNames/Lorencia", "Lorencia")]
    [TestCase("||vi=Lorencia", "")]
    [TestCase("a|b", "a|b")]
    [TestCase("a|||b", "a")]
    public void ConversionsKeepTheValue(string? value, string neutral)
    {
        var text = new LocalizedString(value);
        LocalizedString? nullable = text;
        LocalizedString? converted = value;
        string notNull = text;
        string? maybeNull = nullable;

        Assert.That(text.Value, Is.EqualTo(value));
        Assert.That(notNull, Is.EqualTo(value ?? string.Empty));
        Assert.That(maybeNull, Is.EqualTo(value));
        Assert.That(converted.HasValue, Is.EqualTo(value is not null));
        Assert.That(converted?.Value, Is.EqualTo(value));
        Assert.That(((LocalizedString)value!).Value, Is.EqualTo(value));
        Assert.That(text.ValueInNeutralLanguage, Is.EqualTo(neutral));
        Assert.That(text.ValueInNeutralLanguageAsSpan.ToString(), Is.EqualTo(neutral));
    }

    [Test]
    public void NothingBecomesNull()
    {
        LocalizedString? nothing = null;
        string? text = nothing;
        Assert.That(text, Is.Null);
    }

    /// <summary>DM-062 for JSON.</summary>
    [Test]
    public void JsonHoldsTheWholeValue()
    {
        const string value = "Lorencia||vi=Lục Địa Lorencia";

        Assert.That(JsonSerializer.Deserialize<LocalizedString>("null", Json).Value, Is.Null);
        Assert.That(JsonSerializer.Deserialize<LocalizedString>($"\"{value}\"", Json).Value, Is.EqualTo(value));
        Assert.That(JsonSerializer.Deserialize<string>(JsonSerializer.Serialize(new LocalizedString(value), Json)), Is.EqualTo(value));
        Assert.That(JsonSerializer.Serialize(new LocalizedString(string.Empty), Json), Is.EqualTo("\"\""));
        Assert.That(JsonSerializer.Serialize(default(LocalizedString), Json), Is.EqualTo("null"));
        Assert.That(JsonSerializer.Serialize(new { Name = new LocalizedString("a") }, Json), Is.EqualTo("{\"Name\":\"a\"}"));
    }

    /// <summary>Without the converter it's an object, as in the stored settings of the plug-ins.</summary>
    [Test]
    public void ObjectHoldsTheWholeValue()
    {
        const string json = """{"Value":"a||vi=b","ValueInNeutralLanguage":"a"}""";
        Assert.That(JsonSerializer.Deserialize<LocalizedString>(json).Value, Is.EqualTo("a||vi=b"));
        Assert.That(JsonSerializer.Serialize(new LocalizedString("a||vi=b")), Is.EqualTo(json));
        Assert.That(JsonSerializer.Deserialize<LocalizedString>("{}").Value, Is.Null);
    }

    [TestCase("123", "Number")]
    [TestCase("true", "True")]
    [TestCase("{}", "StartObject")]
    [TestCase("[]", "StartArray")]
    public void OtherJsonIsRejected(string json, string token)
    {
        Assert.That(
            () => JsonSerializer.Deserialize<LocalizedString>(json, Json),
            Throws.TypeOf<JsonException>().With.Message.EqualTo($"Unexpected token parsing LocalizedString. Expected String, got {token}."));
    }

    /// <summary>DM-063.</summary>
    /// <param name="culture">The culture.</param>
    /// <param name="fallback">Whether the English text is used when there is no translation.</param>
    /// <param name="expected">The expected translation.</param>
    /// <param name="own">The expected text of exactly this culture.</param>
    [TestCase("en-US", true, "Sword", "Sword")]
    [TestCase("vi-VN", true, "Kiếm", null)]
    [TestCase("fr", true, "Épée", null)]
    [TestCase("es", true, null, null)]
    [TestCase("ja", true, "Sword", null)]
    [TestCase("ja", false, null, null)]
    [TestCase("en", false, "Sword", "Sword")]
    [TestCase("vi", false, "Kiếm", "Kiếm")]
    [TestCase("fr-CA", false, "Épée", null)]
    [TestCase("es-MX", true, null, null)]
    [TestCase("", true, "Sword", null)]
    [TestCase("", false, null, null)]
    public void TranslationsAreFoundByCulture(string culture, bool fallback, string? expected, string? own)
    {
        var text = new LocalizedString("Sword||vi=Kiếm||fr-FR=Épée||es=");
        Assert.That(text.GetTranslation(new(culture), fallback), Is.EqualTo(expected));
        Assert.That(text.GetTranslationAsSpan(new(culture), fallback).ToString(), Is.EqualTo(expected ?? string.Empty));
        Assert.That(text.GetOwnTranslation(new(culture)), Is.EqualTo(own));
    }

    /// <summary>The culture itself comes first, then its parents, then another culture of the same language.</summary>
    /// <param name="value">The stored value.</param>
    /// <param name="culture">The culture.</param>
    /// <param name="expected">The expected translation.</param>
    [TestCase("a||fr-FR=1||fr=2||fr-CA=3", "fr-CA", "3")]
    [TestCase("a||fr-FR=1||fr=2", "fr-CA", "2")]
    [TestCase("a||fr-FR=1||fr-BE=2", "fr-CA", "1")]
    [TestCase("a||FR-ca=1", "fr-CA", "1")]
    [TestCase("a||FR=1", "fr-CA", "1")]
    [TestCase("a||FR-be=1", "fr-CA", "1")]
    [TestCase("a||zh=1||zh-Hant=2", "zh-Hant-TW", "2")]
    [TestCase("a||zh-Hans=1||zh=2", "zh-Hant-TW", "2")]
    [TestCase("a||fr=||fr-CA=1", "fr", null)]
    [TestCase("a||fr-CA=||fr=1", "fr-CA", null)]
    [TestCase("a||fr=1||fr=2", "fr", "1")]
    [TestCase("a||fr=1=2|3||vi=4", "fr", "1=2|3")]
    [TestCase("a||fr", "fr", "a")]
    [TestCase("a||fr-CA", "fr", "a")]
    [TestCase("a||fil=1", "fi", "a")]
    [TestCase("a||fr-CA||vi=1", "fr", "1")]
    [TestCase("||en=1", "en", null)]
    public void NearestTranslationIsUsed(string value, string culture, string? expected)
    {
        Assert.That(new LocalizedString(value).GetTranslation(new(culture)), Is.EqualTo(expected));
    }

    /// <summary>LOC-01 of the analyzer-interfaces-startup spec.</summary>
    /// <param name="culture">The requested culture.</param>
    /// <param name="expected">The expected translation.</param>
    [TestCase("vi-VN", "Huyet Lau")]
    [TestCase("vi", "Huyet Lau")]
    [TestCase("en-US", "Blood Castle")]
    [TestCase("fr-FR", "Blood Castle")]
    public void TranslationsOfTheVectorAreFound(string culture, string expected)
    {
        Assert.That(new LocalizedString("Blood Castle||vi-VN=Huyet Lau||@src=MapNames/BloodCastle||@stamp=4bd0f40d").GetTranslation(new(culture)), Is.EqualTo(expected));
    }

    /// <summary>LOC-02 of the analyzer-interfaces-startup spec.</summary>
    [Test]
    public void StampOfTheVectorDetectsEdits()
    {
        var stamped = new LocalizedString("Blood Castle||vi=Huyet Lau||@stamp=4bd0f40d");
        var edited = new LocalizedString("Lorencia||vi=Huyet Lau||@stamp=4bd0f40d");
        Assert.That(new LocalizedString(string.Empty).ComputeContentHash(), Is.EqualTo("6e340b9c"));
        Assert.That((stamped.ComputeContentHash(), stamped.IsUnchangedSinceSourceStamp), Is.EqualTo(("4bd0f40d", true)));
        Assert.That((edited.ComputeContentHash(), edited.IsUnchangedSinceSourceStamp), Is.EqualTo(("1c79d59b", false)));
    }

    /// <summary>LOC-03 of the analyzer-interfaces-startup spec.</summary>
    [Test]
    public void MetadataOfTheVectorIsNoTranslation()
    {
        var text = new LocalizedString("Lorencia||vi=Lorencia||@src=MapNames/Lorencia||@stamp=1c79d59b");
        Assert.That((text.SourceKey, text.SourceStamp), Is.EqualTo(("MapNames/Lorencia", "1c79d59b")));
        Assert.That(text.GetTranslations().Select(x => x.Key), Is.EqualTo(new[] { "vi" }));
    }

    /// <summary>On some systems, the parents of a culture do not lead to its language.</summary>
    [Test]
    public void LanguageIsFoundWithoutParents()
    {
        var culture = new CultureWithoutParent("fr-CA");
        Assert.That(new LocalizedString("a||fr-FR=1||fr=2").GetTranslation(culture), Is.EqualTo("2"));
        Assert.That(new LocalizedString("a||fr-FR=1||fr=2||fr-CA=3").GetTranslation(culture), Is.EqualTo("3"));
        Assert.That(new LocalizedString("a||fr-FR=1").GetTranslation(culture), Is.EqualTo("1"));
    }

    /// <summary>DM-063 for the text, which follows the culture for formats and not the one for the user interface.</summary>
    [Test]
    [SetCulture("vi-VN")]
    [SetUICulture("fr-FR")]
    public void TextFollowsTheCurrentCulture()
    {
        Assert.That(new LocalizedString("Sword||vi=Kiếm||fr-FR=Épée||es=").ToString(), Is.EqualTo("Kiếm"));
        Assert.That(new LocalizedString("Sword||fr-FR=Épée").ToString(), Is.EqualTo("Sword"));
        Assert.That(new LocalizedString("Sword||vi=").ToString(), Is.Null);
        Assert.That(new LocalizedString(string.Empty).ToString(), Is.Null);
    }

    [Test]
    public void ValueCanBeMissing()
    {
        Assert.That(default(LocalizedString), Is.EqualTo(new LocalizedString(null)));
        foreach (var culture in new[] { English, Vietnamese, CultureInfo.InvariantCulture })
        {
            Assert.That(default(LocalizedString).GetTranslation(culture), Is.Null);
            Assert.That(default(LocalizedString).GetTranslationAsSpan(culture).IsEmpty);
            Assert.That(default(LocalizedString).GetOwnTranslation(culture), Is.Null);
            Assert.That(default(LocalizedString).WithTranslation(culture, null).Value, Is.Null);
            Assert.That(default(LocalizedString).WithTranslation(culture, string.Empty).Value, Is.Null);
        }

        Assert.That(default(LocalizedString).ToString(), Is.Null);
        Assert.That(default(LocalizedString).ValueInNeutralLanguageAsSpan.IsEmpty);
        Assert.That(default(LocalizedString).GetTranslations(), Is.Empty);
        Assert.That(default(LocalizedString).SourceKey, Is.Null);
        Assert.That(default(LocalizedString).SourceStamp, Is.Null);
        Assert.That(default(LocalizedString).IsUnchangedSinceSourceStamp, Is.False);
        Assert.That(default(LocalizedString).WithSourceKey(null).Value, Is.Null);
        Assert.That(default(LocalizedString).GetHashCode(), Is.Zero);
        Assert.That(default(LocalizedString).Equals(new LocalizedString(string.Empty)), Is.False);
        Assert.That(default(LocalizedString).Equals((object?)null), Is.False);
    }

    /// <summary>DM-064 for changed translations.</summary>
    [Test]
    public void NewTranslationsAreStoredBeforeTheMetadata()
    {
        var text = new LocalizedString("Lorencia||@src=MapNames/Lorencia").WithTranslation(Vietnamese, "Lục Địa Lorencia");
        Assert.That(text.Value, Is.EqualTo("Lorencia||vi=Lục Địa Lorencia||@src=MapNames/Lorencia"));

        text = text.WithTranslation(English, "Lorencia Town");
        Assert.That(text.Value, Is.EqualTo("Lorencia Town||vi=Lục Địa Lorencia||@src=MapNames/Lorencia"));
        Assert.That(text.WithSourceStamp().IsUnchangedSinceSourceStamp);
        Assert.That(text.WithSourceStamp().WithTranslation(French, "Lorencia").IsUnchangedSinceSourceStamp, Is.False);
        Assert.That(text.WithSourceStamp().WithSourceKey("other").IsUnchangedSinceSourceStamp);
    }

    /// <summary>Changes which the vectors do not have.</summary>
    /// <param name="value">The stored value.</param>
    /// <param name="culture">The culture.</param>
    /// <param name="text">The new text.</param>
    /// <param name="expected">The expected value.</param>
    [TestCase(null, "en", "a", "a")]
    [TestCase(null, "vi", "a", "||vi=a")]
    [TestCase("", "vi", "a", "||vi=a")]
    [TestCase("", "en", null, "")]
    [TestCase("a", "en", null, "")]
    [TestCase("a", "en-US", "b", "b")]
    [TestCase("a||vi=1", "en", null, "||vi=1")]
    [TestCase("a||vi=1||fr=2", "vi", "3", "a||vi=3||fr=2")]
    [TestCase("a||VI=1||fr=2", "vi", "3", "a||VI=3||fr=2")]
    [TestCase("a||vi=1||fr=2", "vi", null, "a||fr=2")]
    [TestCase("a||vi=1||fr=2", "fr", "", "a||vi=1")]
    [TestCase("a||vi=1", "vi-VN", "2", "a||vi=1||vi-VN=2")]
    [TestCase("a||vi=1", "vi-VN", null, "a||vi=1")]
    [TestCase("a||@x=1||fr=2", "vi", "3", "a||vi=3||@x=1||fr=2")]
    [TestCase("a", "", "1", "a||iv=1")]
    [TestCase("a||iv=1", "", null, "a")]
    public void TranslationIsReplacedOrRemoved(string? value, string culture, string? text, string expected)
    {
        Assert.That(new LocalizedString(value).WithTranslation(new(culture), text).Value, Is.EqualTo(expected));
    }

    [Test]
    public void TranslationsAreListedInTheirOrder()
    {
        var text = new LocalizedString("a||vi=1=2||=3||none||||FR=||@src=x||vi=4||de-at= 5 ");
        Assert.That(text.GetTranslations().Select(x => $"{x.Key}:{x.Value}"), Is.EqualTo(new[] { "vi:1=2", "FR:", "vi:4", "de-at: 5 " }));
        Assert.That(new LocalizedString("a=b").GetTranslations(), Is.Empty);
    }

    /// <summary>DM-064 for the source.</summary>
    [Test]
    public void SourceKeyIsMetadata()
    {
        var text = new LocalizedString("a||vi=1");
        Assert.That(text.SourceKey, Is.Null);
        Assert.That(text.WithSourceKey(string.Empty).Value, Is.EqualTo("a||vi=1"));

        text = text.WithSourceStamp().WithSourceKey("b/c");
        Assert.That(text.Value, Is.EqualTo($"a||vi=1||@stamp={text.ComputeContentHash()}||@src=b/c"));
        Assert.That(text.SourceKey, Is.EqualTo("b/c"));
        Assert.That(text.SourceStamp, Is.EqualTo(text.ComputeContentHash()));
        Assert.That(text.WithSourceKey("d").SourceKey, Is.EqualTo("d"));
        Assert.That(text.WithSourceKey(null).Value, Is.EqualTo($"a||vi=1||@stamp={text.ComputeContentHash()}"));
        Assert.That(new LocalizedString("a||@src=||@stamp=").SourceKey, Is.Null);
        Assert.That(new LocalizedString("a||@src=||@stamp=").SourceStamp, Is.Null);
        Assert.That(() => text.WithSourceKey("Map|Names"), Throws.TypeOf<ArgumentException>().With.Message.EqualTo("The source key must not contain '|'."));
    }

    /// <summary>The expected values come from another implementation of SHA-256.</summary>
    /// <param name="value">The stored value.</param>
    /// <param name="expected">The first four bytes of the hash.</param>
    [TestCase(null, "6e340b9c")]
    [TestCase("Lorencia", "0669ad18")]
    [TestCase("Lorencia Town||fr=Lorencia||vi=Lục Địa Lorencia", "4da8aed9")]
    [TestCase("Lorencia Town||vi=Lục Địa Lorencia||fr=Lorencia", "4da8aed9")]
    [TestCase("Lorencia Town||VI=Lục Địa Lorencia||@src=a/b||Fr=Lorencia||@stamp=12345678", "4da8aed9")]
    [TestCase("a||vi-VN=1||vi=||zh=3||vi=4", "ba919532")]
    public void HashHasTheFirstFourBytesOfTheContent(string? value, string expected)
    {
        Assert.That(new LocalizedString(value).ComputeContentHash(), Is.EqualTo(expected));
    }

    [Test]
    public void StampMustBeExactlyTheHash()
    {
        var hash = new LocalizedString("Lorencia").ComputeContentHash();
        Assert.That(hash, Has.Some.InRange('a', 'f'));
        Assert.That(new LocalizedString($"Lorencia||@stamp={hash}").IsUnchangedSinceSourceStamp);
        Assert.That(new LocalizedString($"Lorencia||@stamp={hash.ToUpperInvariant()}").IsUnchangedSinceSourceStamp, Is.False);
        Assert.That(new LocalizedString("Lorencia").IsUnchangedSinceSourceStamp, Is.False);
    }

    /// <summary>DM-065 for the equality.</summary>
    [Test]
    public void EqualityComparesTheStoredValue()
    {
        var text = new LocalizedString("Sword||vi=Kiếm||fr=Épée");
        var other = new LocalizedString("Sword||fr=Épée||vi=Kiếm");
        var same = new LocalizedString("Sword||vi=Kiếm||" + string.Concat("fr=", "Épée"));

        Assert.That(text.Equals(other), Is.False);
        Assert.That(text.Equals(same));
        Assert.That(text.Equals((object)same));
        Assert.That(text.Equals((object)other), Is.False);
        Assert.That(text.Equals((object)text.Value!), Is.False);
        Assert.That(new LocalizedString("a").Equals(new LocalizedString("A")), Is.False);
        Assert.That(text.GetHashCode(), Is.EqualTo(same.GetHashCode()).And.EqualTo(text.Value!.GetHashCode()));
        Assert.That(text.ComputeContentHash(), Is.EqualTo(other.ComputeContentHash()));
    }

    [Test]
    public void OnlyTheContractIsPublic()
    {
        const BindingFlags declared = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        var type = typeof(LocalizedString);
        string[] expected =
        [
            "ComputeContentHash", "Equals", "Equals", "GetHashCode", "GetOwnTranslation", "GetTranslation", "GetTranslationAsSpan", "GetTranslations",
            "ToString", "WithSourceKey", "WithSourceStamp", "WithTranslation", "op_Implicit", "op_Implicit", "op_Implicit", "op_Implicit",
        ];
        Assert.That(type.GetMethods(declared).Where(x => !x.Name.StartsWith("get_", StringComparison.Ordinal)).Select(x => x.Name), Is.EquivalentTo(expected));
        Assert.That(type.GetFields(declared), Is.Empty);
        Assert.That(type.GetProperties(declared).Where(x => x.CanWrite), Is.Empty);
        Assert.That(type.IsDefined(typeof(JsonConverterAttribute), false), Is.False);
        Assert.That(
            type.GetProperties(declared).Where(x => !x.GetMethod!.IsStatic).ToDictionary(x => x.Name, x => x.IsDefined(typeof(JsonIgnoreAttribute), false)),
            Is.EquivalentTo(new Dictionary<string, bool>
            {
                ["Value"] = false,
                ["ValueInNeutralLanguage"] = false,
                ["ValueInNeutralLanguageAsSpan"] = true,
                ["SourceKey"] = true,
                ["SourceStamp"] = true,
                ["IsUnchangedSinceSourceStamp"] = true,
            }));
        Assert.That(
            new[] { LocalizedString.Separator, LocalizedString.NeutralLanguageCode, LocalizedString.MetadataPrefix, LocalizedString.SourceKeyCode, LocalizedString.SourceStampCode },
            Is.EqualTo(new[] { "||", "en", "@", "@src", "@stamp" }));
    }

    private class CultureWithoutParent(string name) : CultureInfo(name)
    {
        /// <inheritdoc />
        public override CultureInfo Parent => InvariantCulture;
    }
}
