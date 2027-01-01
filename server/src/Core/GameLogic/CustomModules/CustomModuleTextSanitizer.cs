// <copyright file="CustomModuleTextSanitizer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CustomModules;

using System.Text.RegularExpressions;

/// <summary>Strict validation helpers for cosmetic title text, invasion notices, and hex RGB colors.</summary>
public static partial class CustomModuleTextSanitizer
{
    /// <summary>Minimum Unicode rune count for signed pack titles.</summary>
    public const int MinTitleRunes = 1;

    /// <summary>Maximum Unicode rune count for signed pack titles.</summary>
    public const int MaxTitleRunes = 24;

    /// <summary>Maximum length of an invasion announcement.</summary>
    public const int MaxAnnouncementLength = 160;

    /// <summary>Default neutral hex RGB color used when a client slice receives an invalid hex color.</summary>
    public const string DefaultNeutralColorHex = "#FFFFFF";

    /// <summary>Default neutral emissive hex RGB color used when a client slice receives an invalid emissive hex color.</summary>
    public const string DefaultEmissiveColorHex = "#000000";

    private static readonly string[] ForbiddenTokens =
    [
        "<script",
        "</script",
        "javascript:",
        "vbscript:",
        "onerror=",
        "onload=",
        "eval(",
        "function(",
        "document.",
        "window.",
        "github",
        "gitlab",
        "pastebin",
        "hastebin",
        "bitbucket",
        "gist",
        "githubusercontent",
        "jsdelivr",
        "unpkg",
    ];

    /// <summary>Validates a hex RGB color (<c>#RRGGBB</c>).</summary>
    /// <param name="hex">The color text.</param>
    /// <returns><c>true</c> if valid; otherwise <c>false</c>.</returns>
    public static bool IsValidHexRgb(string? hex)
        => !string.IsNullOrEmpty(hex) && HexRgbRegex().IsMatch(hex);

    /// <summary>Validates a cosmetic title (1–24 Unicode scalar values, no angle brackets, control/bidi chars, script tokens, or external code-host words).</summary>
    /// <param name="text">The title text.</param>
    /// <param name="errorEn">Receives English failure reason when invalid.</param>
    /// <param name="errorVi">Receives Vietnamese failure reason when invalid.</param>
    /// <returns><c>true</c> if safe and within length bounds; otherwise <c>false</c>.</returns>
    public static bool IsValidTitleText(string? text, out string errorEn, out string errorVi)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            errorEn = "Title text cannot be empty.";
            errorVi = "Tên danh hiệu không được để trống.";
            return false;
        }

        var runeCount = text.EnumerateRunes().Count();
        if (runeCount < MinTitleRunes || runeCount > MaxTitleRunes)
        {
            errorEn = $"Title must be between {MinTitleRunes} and {MaxTitleRunes} Unicode characters.";
            errorVi = $"Danh hiệu phải từ {MinTitleRunes} đến {MaxTitleRunes} ký tự Unicode.";
            return false;
        }

        return CheckSafeText(text, "Title", "Danh hiệu", out errorEn, out errorVi);
    }

    /// <summary>Validates an optional invasion announcement (0–160 characters, safe text only).</summary>
    /// <param name="text">The announcement text.</param>
    /// <param name="errorEn">Receives English failure reason when invalid.</param>
    /// <param name="errorVi">Receives Vietnamese failure reason when invalid.</param>
    /// <returns><c>true</c> if valid; otherwise <c>false</c>.</returns>
    public static bool IsValidAnnouncement(string? text, out string errorEn, out string errorVi)
    {
        if (string.IsNullOrEmpty(text))
        {
            errorEn = string.Empty;
            errorVi = string.Empty;
            return true;
        }

        if (text.Length > MaxAnnouncementLength)
        {
            errorEn = $"Invasion announcement must be at most {MaxAnnouncementLength} characters.";
            errorVi = $"Thông báo xâm lược tối đa {MaxAnnouncementLength} ký tự.";
            return false;
        }

        return CheckSafeText(text, "Announcement", "Thông báo", out errorEn, out errorVi);
    }

    /// <summary>Returns <paramref name="hex"/> when it is a valid 6-digit hex RGB color; otherwise falls back to <paramref name="fallback"/>.</summary>
    /// <param name="hex">Candidate color string.</param>
    /// <param name="fallback">Default neutral color fallback.</param>
    /// <returns>The validated or fallback hex RGB color.</returns>
    public static string NormalizeColorOrDefault(string? hex, string fallback = DefaultNeutralColorHex)
        => IsValidHexRgb(hex) ? hex!.ToUpperInvariant() : fallback;

    /// <summary>Sanitizes display text for client slices: strips markup tags, newlines, control/bidi characters, and caps at <paramref name="maxRunes"/> Unicode code points.</summary>
    /// <param name="text">Raw display text.</param>
    /// <param name="maxRunes">Maximum Unicode scalar values (default 24).</param>
    /// <returns>The sanitized, length-capped string.</returns>
    public static string SanitizeForClientDisplay(string? text, int maxRunes = MaxTitleRunes)
    {
        if (string.IsNullOrWhiteSpace(text) || maxRunes <= 0)
        {
            return string.Empty;
        }

        // Strip <...> markup tags first.
        var stripped = MarkupTagRegex().Replace(text, string.Empty);
        var runes = new List<System.Text.Rune>(Math.Min(stripped.Length, maxRunes));
        var prevSpace = false;
        foreach (var rune in stripped.EnumerateRunes())
        {
            if (rune.Value is '<' or '>' or '\r' or '\n')
            {
                continue;
            }

            if (System.Text.Rune.IsControl(rune) || (rune.IsBmp && IsInvisibleOrBidi((char)rune.Value)))
            {
                continue;
            }

            if (System.Text.Rune.IsWhiteSpace(rune))
            {
                if (runes.Count == 0 || prevSpace)
                {
                    continue;
                }

                runes.Add(new System.Text.Rune(' '));
                prevSpace = true;
            }
            else
            {
                runes.Add(rune);
                prevSpace = false;
            }

            if (runes.Count >= maxRunes)
            {
                break;
            }
        }

        while (runes.Count > 0 && runes[^1].Value == ' ')
        {
            runes.RemoveAt(runes.Count - 1);
        }

        var sb = new System.Text.StringBuilder(runes.Count * 2);
        foreach (var rune in runes)
        {
            sb.Append(rune);
        }

        return sb.ToString();
    }

    private static bool CheckSafeText(string text, string labelEn, string labelVi, out string errorEn, out string errorVi)
    {
        foreach (var ch in text)
        {
            if (ch is '<' or '>')
            {
                errorEn = $"{labelEn} must not contain angle brackets.";
                errorVi = $"{labelVi} không được chứa dấu ngoặc nhọn.";
                return false;
            }

            if (char.IsControl(ch) || IsInvisibleOrBidi(ch))
            {
                errorEn = $"{labelEn} must not contain control or invisible bidirectional characters.";
                errorVi = $"{labelVi} không được chứa ký tự điều khiển hoặc ký tự đảo chiều ẩn.";
                return false;
            }
        }

        foreach (var token in ForbiddenTokens)
        {
            if (text.Contains(token, StringComparison.OrdinalIgnoreCase))
            {
                errorEn = $"{labelEn} contains a disallowed script or external code-host token.";
                errorVi = $"{labelVi} chứa từ khóa script hoặc nguồn mã ngoài không được phép.";
                return false;
            }
        }

        errorEn = string.Empty;
        errorVi = string.Empty;
        return true;
    }

    private static bool IsInvisibleOrBidi(char ch)
        => ch is '\u061C'
            or '\u200B' or '\u200C' or '\u200D'
            or '\u200E' or '\u200F'
            or >= '\u202A' and <= '\u202E'
            or >= '\u2066' and <= '\u2069'
            or '\uFEFF';

    [GeneratedRegex("^#[0-9A-Fa-f]{6}$", RegexOptions.CultureInvariant)]
    private static partial Regex HexRgbRegex();

    [GeneratedRegex("<[^>]*>", RegexOptions.CultureInvariant)]
    private static partial Regex MarkupTagRegex();
}
