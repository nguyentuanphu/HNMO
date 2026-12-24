// <copyright file="HostAgreement.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.Interfaces;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

/// <summary>What the server says about an acceptance somebody sent.</summary>
public enum HostAgreementCheck
{
    /// <summary>The current agreement was accepted.</summary>
    Accepted,

    /// <summary>The box wasn't ticked.</summary>
    NotAccepted,

    /// <summary>Another version than the current one was shown (a page left open over an update), or none was named.</summary>
    Outdated,
}

/// <summary>The agreement in one language, as it is shown.</summary>
/// <param name="Language">The language (<c>en</c> or <c>vi</c>).</param>
/// <param name="Heading">The heading.</param>
/// <param name="Points">The numbered points, each with its number.</param>
/// <param name="AcceptSentence">The sentence beside the tick box.</param>
/// <param name="Hash">The SHA-256 of the whole text (lower-case hex).</param>
public sealed record HostAgreementText(string Language, string Heading, IReadOnlyList<string> Points, string AcceptSentence, string Hash);

/// <summary>
/// The agreement whoever runs a server accepts (owner, 2026-12-24). Every place that shows it (the first-account page,
/// the agreement page, the guide, the command line) takes the text from here: the files in <c>HostAgreement/</c>, whose
/// bytes a test pins. A new text gets a new version and new files; the old files stay, they belong to old acceptances.
/// </summary>
public static class HostAgreement
{
    /// <summary>English.</summary>
    public const string English = "en";

    /// <summary>Vietnamese.</summary>
    public const string Vietnamese = "vi";

    private static readonly Lazy<HostAgreementText> EnglishText = new(() => Load(English));

    private static readonly Lazy<HostAgreementText> VietnameseText = new(() => Load(Vietnamese));

    /// <summary>Gets the current version.</summary>
    public static string Version => HostSettings.CurrentHostDisclaimerVersion;

    /// <summary>Gets the language of the current user interface: Vietnamese or, for all others, English.</summary>
    public static string CurrentLanguage => LanguageOf(CultureInfo.CurrentUICulture.Name) ?? English;

    /// <summary>Gets the language a name such as <c>vi-VN</c> stands for.</summary>
    /// <param name="name">The name.</param>
    /// <returns><c>en</c>, <c>vi</c>, or <c>null</c> when the agreement doesn't exist in it.</returns>
    public static string? LanguageOf(string? name) => name?.Trim().Split('-', '_')[0].ToLowerInvariant() switch
    {
        English => English,
        Vietnamese => Vietnamese,
        _ => null,
    };

    /// <summary>Gets the current text.</summary>
    /// <param name="language">The language; English for all but Vietnamese.</param>
    /// <returns>The text.</returns>
    public static HostAgreementText Text(string? language) => LanguageOf(language) == Vietnamese ? VietnameseText.Value : EnglishText.Value;

    /// <summary>Checks an acceptance: the box was ticked under the current version, in a language it exists in.</summary>
    /// <param name="accepted">Whether the box was ticked.</param>
    /// <param name="version">The version that was shown.</param>
    /// <param name="language">The language that was shown.</param>
    /// <returns>The result.</returns>
    public static HostAgreementCheck Check(bool accepted, string? version, string? language)
    {
        if (!accepted)
        {
            return HostAgreementCheck.NotAccepted;
        }

        return string.Equals(version?.Trim(), Version, StringComparison.Ordinal) && LanguageOf(language) is not null
            ? HostAgreementCheck.Accepted
            : HostAgreementCheck.Outdated;
    }

    /// <summary>Whether a hash is the one of a current text.</summary>
    /// <param name="hash">The hash.</param>
    /// <returns>Whether it is.</returns>
    public static bool IsCurrentHash(string? hash) => hash is not null && (hash == EnglishText.Value.Hash || hash == VietnameseText.Value.Hash);

    private static HostAgreementText Load(string language)
    {
        var name = $"HNMO.Interfaces.HostAgreement.{Version}.{language}.txt";
        using var stream = typeof(HostAgreement).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"The host agreement '{name}' is missing.");
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        var bytes = buffer.ToArray();
        var lines = Encoding.UTF8.GetString(bytes).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        return new HostAgreementText(language, lines[0], lines[1..^1].ToList(), lines[^1], Convert.ToHexStringLower(SHA256.HashData(bytes)));
    }
}
