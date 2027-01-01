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
}
