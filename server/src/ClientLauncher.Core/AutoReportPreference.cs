// <copyright file="AutoReportPreference.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.ClientLauncher.Core;

using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;

/// <summary>
/// Per-device preference for automatic crash/error reporting in the Windows and macOS player launchers.
/// Default is ON when the file or key is absent; unreadable, locked, broken, or non-boolean values fail closed (OFF).
/// </summary>
public static class AutoReportPreference
{
    /// <summary>File name inside the player launcher's user-data directory.</summary>
    public const string FileName = "auto-report.json";

    /// <summary>Gets the EN label for the launcher settings switch.</summary>
    public const string LabelEn = "Send errors to HNMO automatically";

    /// <summary>Gets the VI label for the launcher settings switch.</summary>
    public const string LabelVi = "Tự gửi lỗi cho HNMO";

    /// <summary>Gets the EN hint describing what is sent and what never is.</summary>
    public const string HintEn = "Sent: version, system, and error text. Never sent: passwords, email addresses, or chat.";

    /// <summary>Gets the VI hint describing what is sent and what never is.</summary>
    public const string HintVi = "Gửi: phiên bản, hệ thống và nội dung lỗi. Không bao giờ gửi: mật khẩu, email hay tin nhắn chat.";

    /// <summary>Gets the EN message shown when saving the auto-report setting fails.</summary>
    public const string SaveErrorEn = "Couldn't save this setting. Nothing was changed.";

    /// <summary>Gets the VI message shown when saving the auto-report setting fails.</summary>
    public const string SaveErrorVi = "Không lưu được cài đặt này. Chưa thay đổi gì.";

    /// <summary>Resolves the default preference file path under the per-user HNMO launcher directory.</summary>
    /// <param name="userDataDir">Optional explicit user-data directory override (used by tests).</param>
    /// <returns>Absolute path to <c>auto-report.json</c>.</returns>
    public static string ResolvePath(string? userDataDir = null)
    {
        if (!string.IsNullOrWhiteSpace(userDataDir))
        {
            return Path.Combine(userDataDir, FileName);
        }

        var root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(root))
        {
            root = AppContext.BaseDirectory;
        }

        return Path.Combine(root, "HNMO", FileName);
    }

    /// <summary>
    /// Reads whether automatic error reports are enabled.
    /// Missing file / missing key = <see langword="true"/> (default ON).
    /// Unreadable, locked, broken JSON, null, or non-boolean value = <see langword="false"/> (fail closed).
    /// </summary>
    /// <param name="userDataDir">Optional explicit user-data directory override.</param>
    /// <returns><see langword="true"/> when enabled.</returns>
    public static bool IsEnabled(string? userDataDir = null) => Read(userDataDir, out _);

    /// <summary>Reads the stored preference and reports whether an existing file could not be read.</summary>
    /// <param name="userDataDir">Optional explicit user-data directory override.</param>
    /// <param name="readFailed"><see langword="true"/> when the file exists but is unreadable, broken, or wrong type.</param>
    /// <returns><see langword="true"/> when enabled.</returns>
    public static bool Read(string? userDataDir, out bool readFailed)
    {
        readFailed = false;
        var path = ResolvePath(userDataDir);
        if (!File.Exists(path))
        {
            return true;
        }

        try
        {
            var node = JsonNode.Parse(File.ReadAllText(path));
            if (node is not JsonObject obj)
            {
                readFailed = true;
                return false;
            }

            if (!obj.TryGetPropertyValue("enabled", out var value))
            {
                return true;
            }

            if (value is JsonValue jsonValue && jsonValue.TryGetValue<bool>(out var b))
            {
                return b;
            }

            readFailed = true;
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            readFailed = true;
            return false;
        }
    }

    /// <summary>Atomically writes the player's choice to <c>auto-report.json</c>.</summary>
    /// <param name="enabled">Whether automatic error reports should be sent.</param>
    /// <param name="userDataDir">Optional explicit user-data directory override.</param>
    public static void Save(bool enabled, string? userDataDir = null)
    {
        var path = ResolvePath(userDataDir);
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var tmp = path + ".tmp";
        var json = JsonSerializer.Serialize(new { enabled });
        File.WriteAllText(tmp, json);
        File.Move(tmp, path, overwrite: true);
    }

    /// <summary>Tries to atomically write the player's choice to <c>auto-report.json</c> without throwing on I/O errors.</summary>
    /// <param name="enabled">Whether automatic error reports should be sent.</param>
    /// <param name="userDataDir">Optional explicit user-data directory override.</param>
    /// <returns><see langword="true"/> if saved; <see langword="false"/> if the file is locked or unwritable.</returns>
    public static bool TrySave(bool enabled, string? userDataDir = null)
    {
        try
        {
            Save(enabled, userDataDir);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
