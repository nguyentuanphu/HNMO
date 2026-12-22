// <copyright file="LocalizedStringRandomTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces.Tests;

using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;

/// <summary>
/// Compares <see cref="LocalizedString"/> with a simple model, which holds the entries as a list.
/// </summary>
[TestFixture]
internal class LocalizedStringRandomTests
{
    /// <summary>The cultures with the names under which a translation is looked up, nearest first.</summary>
    private static readonly Dictionary<string, string[]> Cultures = new()
    {
        ["en"] = ["en"],
        ["en-US"] = ["en-US", "en"],
        ["vi"] = ["vi"],
        ["vi-VN"] = ["vi-VN", "vi"],
        ["fr"] = ["fr"],
        ["fr-FR"] = ["fr-FR", "fr"],
        ["fr-CA"] = ["fr-CA", "fr"],
        ["zh-Hans"] = ["zh-Hans", "zh"],
        ["zh-Hant-TW"] = ["zh-Hant-TW", "zh-Hant", "zh"],
        [string.Empty] = ["iv"],
    };

    private static readonly string[] Texts = ["", "", "a", "Kiếm", "x = 1", "one|two", "@src=no", "vi=no", "é;ü", "Ⅳ 剣", "=", "\"\\\n"];

    [Test]
    public void EveryChangeAgreesWithTheModel([Range(1, 20)] int seed)
    {
        var input = new Random(seed);
        for (var run = 0; run < 40; run++)
        {
            var model = Model.Create(input);
            var text = new LocalizedString(model.Value);
            for (var step = 0; step < 12; step++)
            {
                Check(text, model);
                var culture = Any(input, Cultures.Keys);
                var value = input.Next(8) == 0 ? null : Any(input, Texts);
                switch (input.Next(8))
                {
                    case 0:
                        value = value?.Replace('|', '/');
                        text = text.WithSourceKey(value);
                        model.Set("@src", value);
                        break;
                    case 1:
                        text = text.WithSourceStamp();
                        model.Set("@stamp", model.Hash());
                        break;
                    default:
                        text = text.WithTranslation(new CultureInfo(culture), value);
                        if (IsEnglish(culture))
                        {
                            model.SetNeutral(value);
                        }
                        else
                        {
                            model.Set(Cultures[culture][0], value);
                        }

                        break;
                }
            }

            Check(text, model);
        }
    }

    private static bool IsEnglish(string culture) => Cultures[culture][^1] == "en";

    private static T Any<T>(Random input, IReadOnlyCollection<T> values) => values.ElementAt(input.Next(values.Count));

    private static void Check(LocalizedString text, Model model)
    {
        Assert.That(text.Value, Is.EqualTo(model.Value));
        Assert.That(text.ValueInNeutralLanguage, Is.EqualTo(model.Neutral));
        Assert.That(text.ComputeContentHash(), Is.EqualTo(model.Hash()));
        Assert.That(text.SourceKey, Is.EqualTo(NullIfEmpty(model.Find("@src"))));
        Assert.That(text.SourceStamp, Is.EqualTo(NullIfEmpty(model.Find("@stamp"))));
        Assert.That(text.IsUnchangedSinceSourceStamp, Is.EqualTo(model.Find("@stamp") == model.Hash()));
        Assert.That(text.GetTranslations().Select(x => (x.Key, x.Value)), Is.EqualTo(model.Translations));

        var json = new JsonSerializerOptions { Converters = { new LocalizedStringJsonConverter() } };
        Assert.That(JsonSerializer.Deserialize<LocalizedString>(JsonSerializer.Serialize(text, json), json), Is.EqualTo(text));

        foreach (var (name, codes) in Cultures)
        {
            var culture = new CultureInfo(name);
            var found = IsEnglish(name) ? model.Neutral : codes.Select(model.Find).FirstOrDefault(x => x is not null) ?? model.FindSibling(codes[^1]);
            Assert.That(text.GetTranslation(culture), Is.EqualTo(NullIfEmpty(found ?? model.Neutral)), $"{name} of {model.Value}");
            Assert.That(text.GetTranslation(culture, false), Is.EqualTo(NullIfEmpty(found)), $"only {name} of {model.Value}");
            Assert.That(text.GetOwnTranslation(culture), Is.EqualTo(NullIfEmpty(IsEnglish(name) ? model.Neutral : model.Find(codes[0]))), $"own {name} of {model.Value}");
        }
    }

    private static string? NullIfEmpty(string? text) => string.IsNullOrEmpty(text) ? null : text;

    private class Model
    {
        private readonly List<(string Code, string Text)> _entries = [];

        private bool _isNull;

        public string Neutral { get; private set; } = string.Empty;

        public string? Value => this._isNull ? null : string.Join("||", this._entries.Select(x => $"{x.Code}={x.Text}").Prepend(this.Neutral));

        public IEnumerable<(string Code, string Text)> Translations => this._entries.Where(x => x.Code[0] != '@');

        /// <summary>Starts with entries which this type would not write: other letter cases, the same code twice, metadata in front.</summary>
        /// <param name="input">The source of random numbers.</param>
        /// <returns>The model.</returns>
        public static Model Create(Random input)
        {
            var model = new Model { _isNull = input.Next(6) == 0 };
            if (!model._isNull)
            {
                model.Neutral = Any(input, Texts);
                var codes = Cultures.Values.SelectMany(x => x).Append("@src").Append("@stamp").Append("@other").ToList();
                for (var i = input.Next(5); i > 0; i--)
                {
                    var code = Any(input, codes);
                    code = input.Next(3) switch { 0 => code.ToUpperInvariant(), 1 => code.ToLowerInvariant(), _ => code };
                    model._entries.Add((code, Any(input, Texts)));
                }
            }

            return model;
        }

        public string? Find(string code) => this.At(x => Same(x, code));

        public string? FindSibling(string language) => this.At(x => x.Contains('-') && Same(x.Split('-')[0], language));

        public void SetNeutral(string? text)
        {
            this._isNull &= string.IsNullOrEmpty(text);
            this.Neutral = text ?? string.Empty;
        }

        public void Set(string code, string? text)
        {
            var index = this._entries.FindIndex(x => Same(x.Code, code));
            if (index >= 0)
            {
                code = this._entries[index].Code;
                this._entries.RemoveAt(index);
            }

            if (!string.IsNullOrEmpty(text))
            {
                var firstMetadata = this._entries.FindIndex(x => x.Code[0] == '@');
                var end = code[0] == '@' || firstMetadata < 0 ? this._entries.Count : firstMetadata;
                this._entries.Insert(index >= 0 ? index : end, (code, text));
                this._isNull = false;
            }
        }

        public string Hash()
        {
            var parts = this.Translations.Select(x => (Code: x.Code.ToLowerInvariant(), x.Text)).ToList();
            var content = this.Neutral + "\0" + string.Concat(parts.OrderBy(x => x.Code, StringComparer.Ordinal).Select(x => $"{x.Code}={x.Text}\0"));
            return string.Concat(SHA256.HashData(Encoding.UTF8.GetBytes(content)).Take(4).Select(x => x.ToString("x2")));
        }

        private static bool Same(string left, string right) => left.ToUpperInvariant() == right.ToUpperInvariant();

        private string? At(Predicate<string> isMatch)
        {
            var index = this._entries.FindIndex(x => isMatch(x.Code));
            return index < 0 ? null : this._entries[index].Text;
        }
    }
}
