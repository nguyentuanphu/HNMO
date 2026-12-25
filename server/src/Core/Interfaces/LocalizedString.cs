// <copyright file="LocalizedString.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json.Serialization;

/// <summary>
/// A text with its translations, stored as one string. The text in the neutral language comes first. Each other entry
/// follows after <see cref="Separator"/> and has the form <c>code=text</c>. The code is the name of a culture, or
/// starts with <see cref="MetadataPrefix"/> when the entry is no translation.
/// </summary>
public readonly struct LocalizedString : IEquatable<LocalizedString>
{
    /// <summary>Initializes a new instance of the <see cref="LocalizedString"/> struct.</summary>
    /// <remarks>Without its converter, JSON has it as an object. The settings of the plug-ins have this form.</remarks>
    /// <param name="value">The stored value.</param>
    [JsonConstructor]
    public LocalizedString(string? value) => this.Value = value;

    /// <summary>Gets the text between two entries.</summary>
    public static string Separator => "||";

    /// <summary>Gets the code of the neutral language.</summary>
    public static string NeutralLanguageCode => "en";

    /// <summary>Gets the start of the codes of metadata.</summary>
    public static string MetadataPrefix => "@";

    /// <summary>Gets the code of the entry with the source key.</summary>
    public static string SourceKeyCode => "@src";

    /// <summary>Gets the code of the entry with the source stamp.</summary>
    public static string SourceStampCode => "@stamp";

    /// <summary>Gets the stored value with all entries.</summary>
    public string? Value { get; }

    /// <summary>Gets the key of the resource from which the text comes, or <c>null</c> if there is none.</summary>
    [JsonIgnore]
    public string? SourceKey => this.GetText(SourceKeyCode);

    /// <summary>Gets the stored content hash, or <c>null</c> if there is none.</summary>
    [JsonIgnore]
    public string? SourceStamp => this.GetText(SourceStampCode);

    /// <summary>Gets a value indicating whether the content still has the hash of <see cref="SourceStamp"/>.</summary>
    [JsonIgnore]
    public bool IsUnchangedSinceSourceStamp => this.SourceStamp is { } stamp && stamp == this.ComputeContentHash();

    /// <summary>Gets the text in the neutral language. It is empty if there is none.</summary>
    public string ValueInNeutralLanguage => this.ValueInNeutralLanguageAsSpan.ToString();

    /// <summary>Gets the text in the neutral language. It is empty if there is none.</summary>
    [JsonIgnore]
    public ReadOnlySpan<char> ValueInNeutralLanguageAsSpan => TextAt(this.Value, 0);

    /// <summary>Gets the stored value.</summary>
    /// <param name="localizedString">The text.</param>
    public static implicit operator string?(LocalizedString? localizedString) => localizedString?.Value;

    /// <summary>Gets the stored value, which is empty instead of <c>null</c>.</summary>
    /// <param name="localizedString">The text.</param>
    public static implicit operator string(LocalizedString localizedString) => localizedString.Value ?? string.Empty;

    /// <summary>Uses a string as stored value. <c>null</c> stays <c>null</c>.</summary>
    /// <param name="value">The stored value.</param>
    public static implicit operator LocalizedString?(string? value) => value is null ? default(LocalizedString?) : new LocalizedString(value);

    /// <summary>Uses a string as stored value.</summary>
    /// <param name="value">The stored value.</param>
    public static implicit operator LocalizedString(string value) => new(value);

    /// <summary>Gets the translation for <see cref="CultureInfo.CurrentCulture"/>.</summary>
    /// <returns>The translation, or <c>null</c> if it is empty.</returns>
    public override string? ToString() => this.GetTranslation(CultureInfo.CurrentCulture);

    /// <summary>
    /// Gets the translation for a culture. The culture itself comes first, then its parents, its language and
    /// another culture of the same language.
    /// </summary>
    /// <param name="cultureInfo">The culture.</param>
    /// <param name="fallbackToNeutral">Whether the text in the neutral language is used when no translation is found.</param>
    /// <returns>The translation, or <c>null</c> if it is empty.</returns>
    public string? GetTranslation(CultureInfo cultureInfo, bool fallbackToNeutral = true)
    {
        return NullIfEmpty(this.GetTranslationAsSpan(cultureInfo, fallbackToNeutral));
    }

    /// <inheritdoc cref="GetTranslation"/>
    /// <returns>The translation. It can be empty.</returns>
    public ReadOnlySpan<char> GetTranslationAsSpan(CultureInfo cultureInfo, bool fallbackToNeutral = true)
    {
        if (this.Value is not { } value)
        {
            return default;
        }

        if (IsNeutral(cultureInfo))
        {
            return this.ValueInNeutralLanguageAsSpan;
        }

        var start = -1;
        for (var culture = cultureInfo; start < 0 && !string.IsNullOrEmpty(culture.Name); culture = culture.Parent)
        {
            start = FindText(value, culture.Name);
        }

        // The parents of a culture depend on the system, so the language is also looked up directly.
        var language = cultureInfo.TwoLetterISOLanguageName;
        start = start < 0 ? FindText(value, language) : start;
        start = start < 0 ? FindTextOfSibling(value, language) : start;
        return start >= 0 ? TextAt(value, start)
            : fallbackToNeutral ? this.ValueInNeutralLanguageAsSpan
            : default;
    }

    /// <summary>Changes, adds or removes a translation.</summary>
    /// <param name="cultureInfo">The culture.</param>
    /// <param name="text">The new text. If it is <c>null</c> or empty, the translation is removed.</param>
    /// <returns>The changed text.</returns>
    public LocalizedString WithTranslation(CultureInfo cultureInfo, string? text)
    {
        if (!IsNeutral(cultureInfo))
        {
            return this.WithEntry(CodeOf(cultureInfo), text);
        }

        return string.IsNullOrEmpty(this.Value) && string.IsNullOrEmpty(text)
            ? this
            : new(string.Concat(text, this.Value.AsSpan(this.ValueInNeutralLanguageAsSpan.Length)));
    }

    /// <summary>Gets the translation of exactly this culture, or the text in the neutral language if the culture belongs to it.</summary>
    /// <param name="cultureInfo">The culture.</param>
    /// <returns>The translation, or <c>null</c> if there is none or it is empty.</returns>
    public string? GetOwnTranslation(CultureInfo cultureInfo)
    {
        return IsNeutral(cultureInfo) ? NullIfEmpty(this.ValueInNeutralLanguageAsSpan) : this.GetText(CodeOf(cultureInfo));
    }

    /// <summary>Gets all translations in their stored order, without the text in the neutral language and without metadata.</summary>
    /// <returns>The codes of the cultures and the texts.</returns>
    public IEnumerable<KeyValuePair<string, string>> GetTranslations()
    {
        foreach (var entry in this.Value?.Split(Separator).Skip(1) ?? [])
        {
            var end = entry.IndexOf('=');
            if (end > 0 && !entry.StartsWith(MetadataPrefix, StringComparison.Ordinal))
            {
                yield return new(entry[..end], entry[(end + 1)..]);
            }
        }
    }

    /// <summary>Changes, adds or removes the <see cref="SourceKey"/>.</summary>
    /// <param name="sourceKey">The new key. If it is <c>null</c> or empty, the entry is removed.</param>
    /// <returns>The changed text.</returns>
    /// <exception cref="ArgumentException">The key contains '|'.</exception>
    public LocalizedString WithSourceKey(string? sourceKey)
    {
        if (sourceKey?.Contains('|') is true)
        {
            throw new ArgumentException("The source key must not contain '|'.");
        }

        return this.WithEntry(SourceKeyCode, sourceKey);
    }

    /// <summary>Stores the current content hash as <see cref="SourceStamp"/>.</summary>
    /// <returns>The changed text.</returns>
    public LocalizedString WithSourceStamp() => this.WithEntry(SourceStampCode, this.ComputeContentHash());

    /// <summary>Computes a hash of all texts. Metadata, the order of the translations and the letter case of their codes do not count.</summary>
    /// <returns>The first four bytes of the hash, as lowercase hexadecimal number.</returns>
    public string ComputeContentHash()
    {
        var content = new StringBuilder(this.ValueInNeutralLanguage).Append('\0');
        foreach (var (code, text) in this.GetTranslations().Select(x => (Code: x.Key.ToLowerInvariant(), x.Value)).OrderBy(x => x.Code, StringComparer.Ordinal))
        {
            content.Append(code).Append('=').Append(text).Append('\0');
        }

        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(content.ToString())).AsSpan(0, 4));
    }

    /// <summary>Compares the stored values, in which the order of the translations counts.</summary>
    /// <param name="other">The other text.</param>
    /// <returns><c>true</c> if the stored values are equal.</returns>
    public bool Equals(LocalizedString other) => this.Value == other.Value;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is LocalizedString other && this.Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => this.Value?.GetHashCode() ?? 0;

    private static bool IsNeutral(CultureInfo cultureInfo) => cultureInfo.TwoLetterISOLanguageName == NeutralLanguageCode;

    private static string CodeOf(CultureInfo cultureInfo) => string.IsNullOrEmpty(cultureInfo.Name) ? cultureInfo.TwoLetterISOLanguageName : cultureInfo.Name;

    private static string? NullIfEmpty(ReadOnlySpan<char> text) => text.IsEmpty ? null : text.ToString();

    private static string StartOf(string code) => $"{Separator}{code}=";

    /// <summary>Finds where the text of an entry starts, or returns -1.</summary>
    private static int FindText(string value, string code)
    {
        var start = StartOf(code);
        var index = value.IndexOf(start, StringComparison.OrdinalIgnoreCase);
        return index < 0 ? -1 : index + start.Length;
    }

    private static int FindTextOfSibling(string value, string language)
    {
        var index = value.IndexOf($"{Separator}{language}-", StringComparison.OrdinalIgnoreCase);
        var end = index < 0 ? -1 : value.IndexOf('=', index);
        return end < 0 ? -1 : end + 1;
    }

    private static ReadOnlySpan<char> TextAt(ReadOnlySpan<char> value, int start)
    {
        var rest = value[start..];
        var length = rest.IndexOf(Separator);
        return length < 0 ? rest : rest[..length];
    }

    private string? GetText(string code)
    {
        return this.Value is { } value && FindText(value, code) is >= 0 and var start ? NullIfEmpty(TextAt(value, start)) : null;
    }

    private LocalizedString WithEntry(string code, string? text)
    {
        var value = this.Value ?? string.Empty;
        var isRemoved = string.IsNullOrEmpty(text);
        var start = FindText(value, code);
        if (start >= 0)
        {
            var before = value.AsSpan(0, isRemoved ? start - StartOf(code).Length : start);
            return new(string.Concat(before, text, value.AsSpan(start + TextAt(value, start).Length)));
        }

        if (isRemoved)
        {
            return this;
        }

        // Metadata stays behind the translations.
        var metadata = code.StartsWith(MetadataPrefix, StringComparison.Ordinal) ? -1 : value.IndexOf(Separator + MetadataPrefix, StringComparison.Ordinal);
        return new(value.Insert(metadata < 0 ? value.Length : metadata, StartOf(code) + text));
    }
}
