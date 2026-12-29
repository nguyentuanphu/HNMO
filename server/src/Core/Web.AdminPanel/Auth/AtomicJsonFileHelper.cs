// <copyright file="AtomicJsonFileHelper.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Auth;

using System.IO;
using System.Text.Json;

/// <summary>Atomic JSON file read/write helper with rolling valid backup and corrupt-file quarantine for Admin Panel auth stores.</summary>
internal static class AtomicJsonFileHelper
{
    private const string BackupExtension = ".bak";
    private const string CorruptMarker = ".corrupt-";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };

    /// <summary>Loads <typeparamref name="T"/> from <paramref name="filePath"/>, quarantining genuine JSON corruption and falling back to <c>.bak</c>.</summary>
    /// <typeparam name="T">The DTO type.</typeparam>
    /// <param name="filePath">The full file path.</param>
    /// <returns>The loaded value, or <c>null</c> if absent or unrecoverable.</returns>
    public static T? Load<T>(string filePath)
        where T : class
    {
        if (File.Exists(filePath))
        {
            // Transient IOException / UnauthorizedAccessException propagate so healthy files are never quarantined.
            var text = File.ReadAllText(filePath);
            if (!string.IsNullOrWhiteSpace(text))
            {
                try
                {
                    return JsonSerializer.Deserialize<T>(text, JsonOptions);
                }
                catch (JsonException)
                {
                    QuarantineCorruptFile(filePath);
                }
            }
        }

        var backupPath = filePath + BackupExtension;
        if (File.Exists(backupPath))
        {
            try
            {
                var backupText = File.ReadAllText(backupPath);
                if (!string.IsNullOrWhiteSpace(backupText) && JsonSerializer.Deserialize<T>(backupText, JsonOptions) is { } restored)
                {
                    try
                    {
                        File.Copy(backupPath, filePath, overwrite: true);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        // Return restored payload even if rewriting primary path failed.
                    }

                    return restored;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                // Ignore unreadable or corrupt backup.
            }
        }

        return null;
    }

    /// <summary>Atomically writes <paramref name="value"/> to <paramref name="filePath"/> with a rolling valid <c>.bak</c>.</summary>
    /// <typeparam name="T">The DTO type.</typeparam>
    /// <param name="filePath">The full file path.</param>
    /// <param name="value">The value to serialize.</param>
    public static void Save<T>(string filePath, T value)
    {
        var directory = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        if (File.Exists(filePath) && (File.GetAttributes(filePath) & FileAttributes.ReadOnly) == 0 && IsValidJson(filePath))
        {
            var backupPath = filePath + BackupExtension;
            if (File.Exists(backupPath) && (File.GetAttributes(backupPath) & FileAttributes.ReadOnly) != 0)
            {
                File.SetAttributes(backupPath, FileAttributes.Normal);
            }

            File.Copy(filePath, backupPath, overwrite: true);
            if ((File.GetAttributes(backupPath) & FileAttributes.ReadOnly) != 0)
            {
                File.SetAttributes(backupPath, FileAttributes.Normal);
            }
        }

        var tempPath = $"{filePath}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(tempPath, JsonSerializer.Serialize(value, JsonOptions));
            File.Move(tempPath, filePath, overwrite: true);
        }
        catch
        {
            if (File.Exists(tempPath))
            {
                try
                {
                    File.Delete(tempPath);
                }
                catch (IOException)
                {
                    // Best-effort cleanup of temp file.
                }
            }

            throw;
        }
    }

    private static bool IsValidJson(string filePath)
    {
        try
        {
            var text = File.ReadAllText(filePath);
            if (string.IsNullOrWhiteSpace(text))
            {
                return false;
            }

            using var doc = JsonDocument.Parse(text);
            return doc.RootElement.ValueKind != JsonValueKind.Undefined;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static void QuarantineCorruptFile(string filePath)
    {
        try
        {
            var stamp = DateTimeOffset.UtcNow.ToString("yyyyMMddHHmmssfff", System.Globalization.CultureInfo.InvariantCulture);
            File.Move(filePath, $"{filePath}{CorruptMarker}{stamp}-{Guid.NewGuid():N}", overwrite: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Leave file untouched if move fails.
        }
    }
}
