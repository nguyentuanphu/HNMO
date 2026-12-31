// <copyright file="PackLayoutIntegrityVerifier.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Interfaces;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

/// <summary>Result of validating a shipped server/client pack folder (<c>HVR-110-LICENSE-NOTICE-CHECK</c>).</summary>
public sealed record PackLayoutVerificationResult(
    bool IsValid,
    IReadOnlyList<string> ViolationsEn,
    IReadOnlyList<string> ViolationsVi,
    string SummaryEn,
    string SummaryVi);

/// <summary>
/// Deterministic shipped pack layout &amp; third-party-notice integrity verifier (<c>HVR-110-LICENSE-NOTICE-CHECK</c>):
/// validates required executables, non-empty <c>THIRD-PARTY-LICENSES.txt</c>, <c>VERSION</c>,
/// zero leaked <c>.pdb</c>/temp/secret files (<c>*.key</c>, <c>.env</c>, <c>*.pem</c>), and EN/VI localization assets.
/// </summary>
public static class PackLayoutIntegrityVerifier
{
    private static readonly HashSet<string> ForbiddenExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".pdb",
        ".key",
        ".pem",
        ".pfx",
        ".tmp",
        ".bak",
    };

    /// <summary>Validates a shipped pack folder on disk.</summary>
    /// <param name="packDirectory">Root directory of the built pack.</param>
    /// <param name="requiredExecutables">Optional list of required executable relative paths; if null, at least one <c>.exe</c> must exist.</param>
    /// <param name="requiredLocalizationAssets">Optional list of required localization asset relative paths; if null, both EN and VI assets must be present.</param>
    /// <returns>Deterministic <see cref="PackLayoutVerificationResult"/>.</returns>
    public static PackLayoutVerificationResult VerifyDirectory(
        string packDirectory,
        IEnumerable<string>? requiredExecutables = null,
        IEnumerable<string>? requiredLocalizationAssets = null)
    {
        var violationsEn = new List<string>();
        var violationsVi = new List<string>();

        if (string.IsNullOrWhiteSpace(packDirectory) || !Directory.Exists(packDirectory))
        {
            violationsEn.Add("Pack directory does not exist.");
            violationsVi.Add("Thư mục gói phát hành không tồn tại.");
            return new PackLayoutVerificationResult(false, violationsEn, violationsVi, violationsEn[0], violationsVi[0]);
        }

        var allFiles = Directory.GetFiles(packDirectory, "*", SearchOption.AllDirectories);

        // 1. Required executables
        var reqExes = requiredExecutables?.Where(x => !string.IsNullOrWhiteSpace(x)).ToList();
        if (reqExes is { Count: > 0 })
        {
            foreach (var exe in reqExes)
            {
                if (!File.Exists(Path.Combine(packDirectory, exe)))
                {
                    violationsEn.Add($"Missing required executable '{exe}'.");
                    violationsVi.Add($"Thiếu tệp thực thi bắt buộc '{exe}'.");
                }
            }
        }
        else if (!allFiles.Any(f => f.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)))
        {
            violationsEn.Add("No executable (.exe) found in pack directory.");
            violationsVi.Add("Không tìm thấy tệp thực thi (.exe) trong thư mục gói.");
        }

        // 2. Non-empty THIRD-PARTY-LICENSES.txt
        string noticePath = Path.Combine(packDirectory, "THIRD-PARTY-LICENSES.txt");
        if (!File.Exists(noticePath) || string.IsNullOrWhiteSpace(File.ReadAllText(noticePath)))
        {
            violationsEn.Add("Missing or empty THIRD-PARTY-LICENSES.txt.");
            violationsVi.Add("Thiếu hoặc rỗng tệp THIRD-PARTY-LICENSES.txt.");
        }

        // 3. Non-empty VERSION
        string versionPath = Path.Combine(packDirectory, "VERSION");
        if (!File.Exists(versionPath) || string.IsNullOrWhiteSpace(File.ReadAllText(versionPath)))
        {
            violationsEn.Add("Missing or empty VERSION file.");
            violationsVi.Add("Thiếu hoặc rỗng tệp VERSION.");
        }

        // 4. Zero leftover .pdb / temp / secret files (*.key, .env, *.pem, etc.)
        foreach (var file in allFiles)
        {
            string name = Path.GetFileName(file);
            string ext = Path.GetExtension(file);
            if (ForbiddenExtensions.Contains(ext) || name.StartsWith(".env", StringComparison.OrdinalIgnoreCase))
            {
                string rel = Path.GetRelativePath(packDirectory, file);
                violationsEn.Add($"Forbidden leftover/secret file found: '{rel}'.");
                violationsVi.Add($"Phát hiện tệp thừa/bí mật bị lọt: '{rel}'.");
            }
        }

        // 5. EN/VI localization assets
        var reqLoc = requiredLocalizationAssets?.Where(x => !string.IsNullOrWhiteSpace(x)).ToList();
        if (reqLoc is { Count: > 0 })
        {
            foreach (var asset in reqLoc)
            {
                if (!File.Exists(Path.Combine(packDirectory, asset)))
                {
                    violationsEn.Add($"Missing localization asset '{asset}'.");
                    violationsVi.Add($"Thiếu tài nguyên ngôn ngữ '{asset}'.");
                }
            }
        }
        else
        {
            bool hasEn = allFiles.Any(f => IsLocaleFile(f, "en"));
            bool hasVi = allFiles.Any(f => IsLocaleFile(f, "vi"));
            if (!hasEn || !hasVi)
            {
                violationsEn.Add("Missing EN and/or VI localization assets.");
                violationsVi.Add("Thiếu tài nguyên bản địa hóa EN và/hoặc VI.");
            }
        }

        bool valid = violationsEn.Count == 0;
        string summaryEn = valid
            ? "Pack layout verified: executables, THIRD-PARTY-LICENSES.txt, VERSION, EN/VI assets present and zero leaked secrets/PDBs."
            : $"Pack layout invalid ({violationsEn.Count} violation(s)): {string.Join(" ", violationsEn)}";
        string summaryVi = valid
            ? "Gói phát hành hợp lệ: đủ tệp thực thi, THIRD-PARTY-LICENSES.txt, VERSION, tài nguyên EN/VI và không lọt tệp bí mật/PDB."
            : $"Gói phát hành không hợp lệ ({violationsVi.Count} lỗi): {string.Join(" ", violationsVi)}";

        return new PackLayoutVerificationResult(valid, violationsEn, violationsVi, summaryEn, summaryVi);
    }

    private static bool IsLocaleFile(string fullPath, string lang)
    {
        string name = Path.GetFileName(fullPath);
        return (name.StartsWith(lang + ".", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("." + lang + ".", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("-" + lang + ".", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("_" + lang + ".", StringComparison.OrdinalIgnoreCase)) &&
               (name.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ||
                name.EndsWith(".resx", StringComparison.OrdinalIgnoreCase));
    }
}
