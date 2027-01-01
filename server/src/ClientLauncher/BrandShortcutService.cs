// <copyright file="BrandShortcutService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#pragma warning disable CA1416
namespace HNMO.ClientLauncher;

using System.Buffers.Binary;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Security.Cryptography;
using System.Text;

/// <summary>
/// Validated desktop <c>.lnk</c> shortcut plan mirroring <c>Core::Platform::BrandShortcutHelper</c> rules.
/// </summary>
/// <param name="LnkFilePath">Full destination path of the <c>.lnk</c> file on the Desktop.</param>
/// <param name="TargetExePath">Path to the unchanged, signed <c>HNMO.exe</c>.</param>
/// <param name="WorkingDirectory">Working directory for launching the target executable.</param>
/// <param name="Arguments">Command-line arguments selecting the target server (and optional season).</param>
/// <param name="IconPath">Path to the validated <c>.ico</c> file or <paramref name="TargetExePath"/> fallback.</param>
/// <param name="IconIndex">Icon index inside <paramref name="IconPath"/>.</param>
/// <param name="Description">Shortcut tooltip description.</param>
public sealed record BrandShortcutPlan(
    string LnkFilePath,
    string TargetExePath,
    string WorkingDirectory,
    string Arguments,
    string IconPath,
    int IconIndex,
    string Description)
{
    /// <summary>
    /// Gets a value indicating whether creating this shortcut modifies <see cref="TargetExePath"/> bytes.
    /// Always <see langword="false"/> to preserve Authenticode signature validity.
    /// </summary>
    public bool ModifiesTargetExecutable => false;
}

/// <summary>
/// Builds and optionally creates opt-in branded Desktop <c>.lnk</c> shortcuts and <c>.ico</c> files
/// for a host server without modifying <c>HNMO.exe</c>.
/// </summary>
public static class BrandShortcutService
{
    /// <summary>
    /// Validates that <paramref name="icoBytes"/> starts with a valid Windows <c>.ico</c> ICONDIR header
    /// (<c>00 00 01 00</c>, image count &gt;= 1) and contains enough bytes for all ICONDIRENTRY records.
    /// </summary>
    /// <param name="icoBytes">Raw icon bytes.</param>
    /// <returns><see langword="true"/> if valid; otherwise <see langword="false"/>.</returns>
    public static bool ValidateIcoHeader(ReadOnlySpan<byte> icoBytes)
    {
        if (icoBytes.Length < 6)
        {
            return false;
        }

        var reserved = BinaryPrimitives.ReadUInt16LittleEndian(icoBytes.Slice(0, 2));
        var imageType = BinaryPrimitives.ReadUInt16LittleEndian(icoBytes.Slice(2, 2));
        var imageCount = BinaryPrimitives.ReadUInt16LittleEndian(icoBytes.Slice(4, 2));

        if (reserved != 0 || imageType != 1 || imageCount == 0)
        {
            return false;
        }

        var requiredHeaderBytes = 6 + (imageCount * 16);
        return icoBytes.Length >= requiredHeaderBytes;
    }

    /// <summary>
    /// Sanitizes a shortcut display name into a safe Windows <c>.lnk</c> file name.
    /// </summary>
    /// <param name="rawName">Raw server display name.</param>
    /// <returns>Sanitized file name ending in <c>.lnk</c>.</returns>
    public static string SanitizeShortcutFileName(string? rawName)
    {
        var input = rawName ?? string.Empty;
        var sb = new StringBuilder(input.Length + 4);
        foreach (var ch in input)
        {
            if (ch < 0x20 || ch is '\\' or '/' or ':' or '*' or '?' or '"' or '<' or '>' or '|')
            {
                continue;
            }

            sb.Append(ch);
        }

        var clean = sb.ToString().Trim().TrimEnd('.');
        if (string.IsNullOrWhiteSpace(clean))
        {
            clean = "HNMO";
        }

        if (!clean.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
        {
            clean += ".lnk";
        }

        return clean;
    }

    /// <summary>
    /// Computes a short deterministic 4-hex tag from a server key to disambiguate identical display names.
    /// </summary>
    /// <param name="serverKey">Server key or identifier.</param>
    /// <returns>4-character lowercase hex string.</returns>
    public static string BuildShortServerTag(string serverKey)
    {
        var normalized = (serverKey ?? string.Empty).Trim().ToLowerInvariant();
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalized))).ToLowerInvariant()[..4];
    }

    /// <summary>
    /// Formats a single-line IPC message instructing an already-open launcher to select and focus a server.
    /// </summary>
    /// <param name="serverKey">Target server key.</param>
    /// <param name="season">Optional season identifier.</param>
    /// <returns>Safe ASCII IPC line starting with <c>select:</c>.</returns>
    public static string FormatSelectServerIpcMessage(string serverKey, string? season)
    {
        var encodedKey = Convert.ToBase64String(Encoding.UTF8.GetBytes(serverKey.Trim()));
        var encodedSeason = string.IsNullOrWhiteSpace(season)
            ? string.Empty
            : Convert.ToBase64String(Encoding.UTF8.GetBytes(season.Trim()));
        return $"select:{encodedKey}|{encodedSeason}";
    }

    /// <summary>
    /// Parses a <c>select:</c> IPC message produced by <see cref="FormatSelectServerIpcMessage"/>.
    /// </summary>
    /// <param name="line">Raw line received over the launcher IPC pipe.</param>
    /// <param name="serverKey">Parsed server key when successful.</param>
    /// <param name="season">Optional parsed season identifier.</param>
    /// <returns><see langword="true"/> if valid; otherwise <see langword="false"/>.</returns>
    public static bool TryParseSelectServerIpcMessage(string? line, out string serverKey, out string? season)
    {
        serverKey = string.Empty;
        season = null;
        if (string.IsNullOrWhiteSpace(line) || !line.StartsWith("select:", StringComparison.Ordinal))
        {
            return false;
        }

        var payload = line["select:".Length..];
        var sep = payload.IndexOf('|', StringComparison.Ordinal);
        if (sep < 0)
        {
            return false;
        }

        try
        {
            var keyBytes = Convert.FromBase64String(payload[..sep]);
            var parsedKey = Encoding.UTF8.GetString(keyBytes).Trim();
            if (string.IsNullOrWhiteSpace(parsedKey))
            {
                return false;
            }

            serverKey = parsedKey;
            var seasonPart = payload[(sep + 1)..];
            if (seasonPart.Length > 0)
            {
                var parsedSeason = Encoding.UTF8.GetString(Convert.FromBase64String(seasonPart)).Trim();
                season = string.IsNullOrWhiteSpace(parsedSeason) ? null : parsedSeason;
            }

            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    /// <summary>
    /// Extracts the <c>--relaunch-server</c> key from a shortcut's argument string, if present.
    /// </summary>
    /// <param name="arguments">Shortcut argument string.</param>
    /// <returns>The server key, or <see langword="null"/> if absent.</returns>
    public static string? ExtractRelaunchServerKey(string? arguments)
    {
        if (string.IsNullOrWhiteSpace(arguments))
        {
            return null;
        }

        const string flag = "--relaunch-server ";
        var idx = arguments.IndexOf(flag, StringComparison.OrdinalIgnoreCase);
        if (idx < 0)
        {
            return null;
        }

        var rest = arguments[(idx + flag.Length)..].TrimStart();
        if (rest.Length == 0)
        {
            return null;
        }

        if (rest[0] == '"')
        {
            var sb = new StringBuilder();
            for (var i = 1; i < rest.Length; i++)
            {
                if (rest[i] == '\\' && i + 1 < rest.Length && rest[i + 1] == '"')
                {
                    sb.Append('"');
                    i++;
                }
                else if (rest[i] == '"')
                {
                    break;
                }
                else
                {
                    sb.Append(rest[i]);
                }
            }

            return sb.Length > 0 ? sb.ToString() : null;
        }

        var end = rest.IndexOf(' ', StringComparison.Ordinal);
        return end < 0 ? rest : rest[..end];
    }

    /// <summary>
    /// Resolves a shortcut path that will not overwrite an existing shortcut belonging to a different server.
    /// </summary>
    public static string ResolveUniqueShortcutPath(
        string? rawName,
        string desktopDirectory,
        string serverKey,
        Func<string, string?>? readShortcutArguments = null)
    {
        var baseFile = SanitizeShortcutFileName(rawName);
        var primary = Path.Combine(desktopDirectory.Trim(), baseFile);
        if (!File.Exists(primary))
        {
            return primary;
        }

        var reader = readShortcutArguments ?? ReadShortcutArguments;
        var existingKey = ExtractRelaunchServerKey(reader(primary));
        if (string.Equals(existingKey, serverKey, StringComparison.OrdinalIgnoreCase))
        {
            return primary;
        }

        var stem = Path.GetFileNameWithoutExtension(baseFile);
        var tagged = $"{stem} ({BuildShortServerTag(serverKey)}).lnk";
        return Path.Combine(desktopDirectory.Trim(), tagged);
    }

    /// <summary>
    /// Finds an existing Desktop shortcut belonging to <paramref name="serverKey"/>, checking both the plain and tagged names.
    /// </summary>
    public static string? FindExistingShortcutPath(
        string? rawName,
        string desktopDirectory,
        string serverKey,
        Func<string, string?>? readShortcutArguments = null)
    {
        if (string.IsNullOrWhiteSpace(desktopDirectory) || string.IsNullOrWhiteSpace(serverKey))
        {
            return null;
        }

        var reader = readShortcutArguments ?? ReadShortcutArguments;
        var baseFile = SanitizeShortcutFileName(rawName);
        var stem = Path.GetFileNameWithoutExtension(baseFile);
        var candidates = new[]
        {
            Path.Combine(desktopDirectory.Trim(), baseFile),
            Path.Combine(desktopDirectory.Trim(), $"{stem} ({BuildShortServerTag(serverKey)}).lnk"),
        };

        foreach (var path in candidates)
        {
            if (!File.Exists(path))
            {
                continue;
            }

            var existingKey = ExtractRelaunchServerKey(reader(path));
            if (string.Equals(existingKey, serverKey, StringComparison.OrdinalIgnoreCase))
            {
                return path;
            }
        }

        return null;
    }

    /// <summary>
    /// Deletes the Desktop shortcut belonging to <paramref name="serverKey"/> (never removes another server's shortcut).
    /// </summary>
    public static bool RemoveDesktopShortcut(
        string? rawName,
        string desktopDirectory,
        string serverKey,
        Func<string, string?>? readShortcutArguments = null)
    {
        try
        {
            var existing = FindExistingShortcutPath(rawName, desktopDirectory, serverKey, readShortcutArguments);
            if (existing is null)
            {
                return false;
            }

            File.Delete(existing);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// Reads the <c>Arguments</c> field of a Windows <c>.lnk</c> file via Shell, returning <see langword="null"/> on failure.
    /// </summary>
    public static string? ReadShortcutArguments(string lnkPath)
    {
        if (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(lnkPath) || !File.Exists(lnkPath))
        {
            return null;
        }

        try
        {
            var shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType is null)
            {
                return null;
            }

            dynamic? shell = Activator.CreateInstance(shellType);
            if (shell is null)
            {
                return null;
            }

            dynamic shortcut = shell.CreateShortcut(lnkPath);
            return shortcut.Arguments as string;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// Builds command-line arguments that instruct <c>HNMO.exe</c> to open the given server directly.
    /// </summary>
    /// <param name="server">Target saved server entry.</param>
    /// <returns>Quoted argument string for <c>--relaunch-server</c> (and optional <c>--relaunch-season</c>).</returns>
    public static string BuildServerLaunchArguments(SavedServerEntry server)
    {
        ArgumentNullException.ThrowIfNull(server);
        var key = !string.IsNullOrWhiteSpace(server.Key) ? server.Key.Trim() : server.ServerId?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(key))
        {
            return string.Empty;
        }

        var escapedKey = EscapeArgument(key);
        if (!string.IsNullOrWhiteSpace(server.SelectedSeason))
        {
            var escapedSeason = EscapeArgument(server.SelectedSeason.Trim());
            return $"--relaunch-server {escapedKey} --relaunch-season {escapedSeason}";
        }

        return $"--relaunch-server {escapedKey}";
    }

    /// <summary>
    /// Builds a validated Desktop <c>.lnk</c> shortcut plan without touching <paramref name="targetExePath"/>.
    /// Returns <see langword="null"/> when <paramref name="targetExePath"/> or <paramref name="desktopDirectory"/> is empty.
    /// </summary>
    /// <param name="shortcutName">Display name for the shortcut.</param>
    /// <param name="targetExePath">Path to <c>HNMO.exe</c>.</param>
    /// <param name="desktopDirectory">Desktop directory where the <c>.lnk</c> file will be placed.</param>
    /// <param name="brandIcoPath">Optional path to a valid <c>.ico</c> file.</param>
    /// <param name="arguments">Command-line arguments passed to <c>HNMO.exe</c>.</param>
    /// <param name="description">Optional shortcut description.</param>
    /// <returns>A validated <see cref="BrandShortcutPlan"/>, or <see langword="null"/>.</returns>
    public static BrandShortcutPlan? BuildDesktopShortcutPlan(
        string? shortcutName,
        string? targetExePath,
        string? desktopDirectory,
        string? brandIcoPath,
        string? arguments,
        string? description = null)
    {
        if (string.IsNullOrWhiteSpace(targetExePath) || string.IsNullOrWhiteSpace(desktopDirectory))
        {
            return null;
        }

        var trimmedExe = targetExePath.Trim();
        var workingDir = Path.GetDirectoryName(trimmedExe) ?? string.Empty;
        var lnkPath = Path.Combine(desktopDirectory.Trim(), SanitizeShortcutFileName(shortcutName));

        var useBrandIcon = !string.IsNullOrWhiteSpace(brandIcoPath)
            && brandIcoPath.EndsWith(".ico", StringComparison.OrdinalIgnoreCase);

        var iconPath = useBrandIcon ? brandIcoPath!.Trim() : trimmedExe;
        return new BrandShortcutPlan(
            LnkFilePath: lnkPath,
            TargetExePath: trimmedExe,
            WorkingDirectory: workingDir,
            Arguments: arguments?.Trim() ?? string.Empty,
            IconPath: iconPath,
            IconIndex: 0,
            Description: description?.Trim() ?? string.Empty);
    }

    /// <summary>
    /// Resolves the stable per-user cache path for a server's converted brand <c>.ico</c> file.
    /// </summary>
    /// <param name="server">Server entry whose key and logo URL identify the icon.</param>
    /// <returns>Absolute path under <c>%LocalAppData%\HNMO\brand-icons</c>.</returns>
    public static string? ResolveCachedIconPath(SavedServerEntry? server)
    {
        if (server is null || string.IsNullOrWhiteSpace(server.LogoUrl))
        {
            return null;
        }

        var userData = LauncherPaths.TryGetUserDataDirectory();
        if (string.IsNullOrWhiteSpace(userData))
        {
            return null;
        }

        var seed = $"{server.Key?.Trim() ?? string.Empty}|{server.LogoUrl.Trim()}";
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(seed))).ToLowerInvariant()[..24];
        return Path.Combine(userData, "brand-icons", $"{hash}.ico");
    }

    /// <summary>
    /// Encodes a <see cref="Bitmap"/> into a valid single-image PNG-in-ICO file (Vista+ standard).
    /// </summary>
    /// <param name="source">Source logo bitmap.</param>
    /// <param name="iconSize">Square output icon size (clamped between 16 and 256).</param>
    /// <returns>Raw <c>.ico</c> bytes.</returns>
    public static byte[] EncodeBitmapAsIcoBytes(Bitmap source, int iconSize = 128)
    {
        ArgumentNullException.ThrowIfNull(source);
        var size = Math.Clamp(iconSize, 16, 256);

        byte[] pngBytes;
        using (var canvas = new Bitmap(size, size, PixelFormat.Format32bppArgb))
        using (var g = Graphics.FromImage(canvas))
        using (var ms = new MemoryStream())
        {
            g.Clear(Color.Transparent);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.SmoothingMode = SmoothingMode.HighQuality;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;

            var scale = Math.Min((float)size / source.Width, (float)size / source.Height);
            var drawW = Math.Max(1, (int)Math.Round(source.Width * scale));
            var drawH = Math.Max(1, (int)Math.Round(source.Height * scale));
            var drawX = (size - drawW) / 2;
            var drawY = (size - drawH) / 2;
            g.DrawImage(source, drawX, drawY, drawW, drawH);

            canvas.Save(ms, ImageFormat.Png);
            pngBytes = ms.ToArray();
        }

        // ICONDIR (6 bytes) + ICONDIRENTRY (16 bytes) + PNG payload.
        var ico = new byte[22 + pngBytes.Length];
        BinaryPrimitives.WriteUInt16LittleEndian(ico.AsSpan(0, 2), 0); // reserved
        BinaryPrimitives.WriteUInt16LittleEndian(ico.AsSpan(2, 2), 1); // type = icon
        BinaryPrimitives.WriteUInt16LittleEndian(ico.AsSpan(4, 2), 1); // count = 1

        var dimByte = size >= 256 ? (byte)0 : (byte)size;
        ico[6] = dimByte; // width
        ico[7] = dimByte; // height
        ico[8] = 0; // palette colors
        ico[9] = 0; // reserved
        BinaryPrimitives.WriteUInt16LittleEndian(ico.AsSpan(10, 2), 1); // color planes
        BinaryPrimitives.WriteUInt16LittleEndian(ico.AsSpan(12, 2), 32); // bpp
        BinaryPrimitives.WriteUInt32LittleEndian(ico.AsSpan(14, 4), (uint)pngBytes.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(ico.AsSpan(18, 4), 22); // offset
        pngBytes.CopyTo(ico.AsSpan(22));
        return ico;
    }

    /// <summary>
    /// Writes a validated <c>.ico</c> file atomically for the given logo bitmap.
    /// </summary>
    /// <param name="source">Source logo bitmap.</param>
    /// <param name="icoPath">Destination <c>.ico</c> file path.</param>
    /// <returns><see langword="true"/> if written and validated; otherwise <see langword="false"/>.</returns>
    public static bool TryWriteBitmapAsIco(Bitmap source, string icoPath)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(icoPath))
            {
                return false;
            }

            var bytes = EncodeBitmapAsIcoBytes(source);
            if (!ValidateIcoHeader(bytes))
            {
                return false;
            }

            var dir = Path.GetDirectoryName(icoPath);
            if (!string.IsNullOrWhiteSpace(dir))
            {
                Directory.CreateDirectory(dir);
            }

            var tmpPath = icoPath + ".tmp";
            File.WriteAllBytes(tmpPath, bytes);
            File.Move(tmpPath, icoPath, overwrite: true);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// Creates or updates the Desktop <c>.lnk</c> shortcut via Windows Shell without modifying the target exe.
    /// </summary>
    /// <param name="plan">Validated shortcut plan.</param>
    /// <returns><see langword="true"/> on success; otherwise <see langword="false"/>.</returns>
    public static bool CreateOrUpdateDesktopShortcut(BrandShortcutPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(plan.LnkFilePath) || string.IsNullOrWhiteSpace(plan.TargetExePath))
        {
            return false;
        }

        try
        {
            var shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType is null)
            {
                return false;
            }

            dynamic? shell = Activator.CreateInstance(shellType);
            if (shell is null)
            {
                return false;
            }

            dynamic shortcut = shell.CreateShortcut(plan.LnkFilePath);
            shortcut.TargetPath = plan.TargetExePath;
            if (!string.IsNullOrWhiteSpace(plan.WorkingDirectory))
            {
                shortcut.WorkingDirectory = plan.WorkingDirectory;
            }

            if (!string.IsNullOrWhiteSpace(plan.Arguments))
            {
                shortcut.Arguments = plan.Arguments;
            }

            if (!string.IsNullOrWhiteSpace(plan.IconPath))
            {
                shortcut.IconLocation = $"{plan.IconPath},{plan.IconIndex}";
            }

            if (!string.IsNullOrWhiteSpace(plan.Description))
            {
                shortcut.Description = plan.Description;
            }

            shortcut.Save();
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static string EscapeArgument(string value)
    {
        return value.Contains(' ', StringComparison.Ordinal) || value.Contains('"', StringComparison.Ordinal)
            ? $"\"{value.Replace("\"", "\\\"", StringComparison.Ordinal)}\""
            : value;
    }
}
