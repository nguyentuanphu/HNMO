// <copyright file="GameLauncher.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Core;

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

/// <summary>
/// Locates the macOS/desktop native game client binary and constructs safe <see cref="ProcessStartInfo"/>
/// parameters matching C++ <c>Main</c> (<c>connect /u&lt;host&gt; /p&lt;port&gt;</c> and
/// <c>HNMO_LOGIN_USER</c> / <c>HNMO_LOGIN_TICKET</c> environment variables).
/// </summary>
public static class GameLauncher
{
    /// <summary>The environment variable which carries the chosen realm to the game.</summary>
    public const string RealmVariable = "HNMO_REALM";

    /// <summary>
    /// Maximum host length supported by the C++ command-line URL buffer.
    /// </summary>
    public const int MaxClientHostLength = 255;

    /// <summary>
    /// Normalizes and validates a server host string for the C++ game client.
    /// Rejects whitespace, option prefixes, URL delimiters, control characters, invalid DNS labels/IPs,
    /// and lengths above <see cref="MaxClientHostLength"/>.
    /// </summary>
    /// <param name="rawHost">Input host name or IP literal.</param>
    /// <returns>Trimmed host string if valid; otherwise <c>null</c>.</returns>
    public static string? ValidateClientHost(string? rawHost)
    {
        if (string.IsNullOrWhiteSpace(rawHost))
        {
            return null;
        }

        var trimmed = rawHost.Trim();
        if (trimmed.Length > MaxClientHostLength || trimmed.StartsWith('-'))
        {
            return null;
        }

        foreach (var ch in trimmed)
        {
            if (char.IsWhiteSpace(ch) || char.IsControl(ch) || ch is '/' or '\\' or '?' or '#' or '@' or '[' or ']')
            {
                return null;
            }
        }

        var hostType = Uri.CheckHostName(trimmed);
        if (hostType == UriHostNameType.IPv4 || hostType == UriHostNameType.IPv6)
        {
            return System.Net.IPAddress.TryParse(trimmed, out _) ? trimmed : null;
        }

        if (hostType != UriHostNameType.Dns || trimmed.Contains("..", StringComparison.Ordinal))
        {
            return null;
        }

        var labels = trimmed.TrimEnd('.').Split('.');
        var allNumericLabels = true;
        foreach (var label in labels)
        {
            if (label.Length == 0 || label.Length > 63 || label.StartsWith('-') || label.EndsWith('-'))
            {
                return null;
            }

            foreach (var ch in label)
            {
                if (!char.IsAsciiDigit(ch))
                {
                    allNumericLabels = false;
                }
            }
        }

        if (allNumericLabels)
        {
            return null;
        }

        return trimmed;
    }

    /// <summary>
    /// Builds the argument list passed to the C++ client binary (<c>connect /u&lt;host&gt; /p&lt;port&gt;</c>).
    /// </summary>
    /// <param name="host">Validated server host name or IP.</param>
    /// <param name="port">Target ConnectServer TCP port (<c>1..65535</c>).</param>
    /// <returns>Ordered argument array.</returns>
    public static string[] BuildArguments(string host, int port)
    {
        var validatedHost = ValidateClientHost(host)
            ?? throw new ArgumentException("Host is empty, too long, or contains spaces/slashes.", nameof(host));

        if (port < 1 || port > 65535)
        {
            throw new ArgumentOutOfRangeException(nameof(port), port, "Port must be between 1 and 65535.");
        }

        return new[]
        {
            "connect",
            $"/u{validatedHost}",
            $"/p{port}",
        };
    }

    /// <summary>
    /// Searches <paramref name="clientRoot"/> (or an explicit game executable override) for the native client binary.
    /// Supports nested <c>HNMO-game.app/Contents/MacOS/Main</c>, <c>Main.app/Contents/MacOS/Main</c>,
    /// flat <c>game/HNMO-game</c>, and Windows fallback executables when testing on Windows.
    /// </summary>
    /// <param name="clientRoot">Resolved client root folder.</param>
    /// <param name="explicitGamePath">Optional explicit path configured by the user or host.</param>
    /// <returns>Full path to the game executable if found; otherwise <c>null</c>.</returns>
    public static string? LocateGameExecutable(string clientRoot, string? explicitGamePath = null)
    {
        if (!string.IsNullOrWhiteSpace(explicitGamePath))
        {
            var expanded = Path.IsPathRooted(explicitGamePath)
                ? Path.GetFullPath(explicitGamePath)
                : Path.GetFullPath(Path.Combine(clientRoot, explicitGamePath));

            // Allow passing either the .app directory or the binary inside Contents/MacOS/.
            if (Directory.Exists(expanded) && expanded.EndsWith(".app", StringComparison.OrdinalIgnoreCase))
            {
                var insideApp = Path.Combine(expanded, "Contents", "MacOS", "Main");
                if (File.Exists(insideApp))
                {
                    return insideApp;
                }
            }

            if (File.Exists(expanded))
            {
                return expanded;
            }
        }

        if (string.IsNullOrWhiteSpace(clientRoot))
        {
            return null;
        }

        var fullRoot = Path.GetFullPath(clientRoot);
        var candidates = new List<string>
        {
            Path.Combine(fullRoot, "HNMO-game.app", "Contents", "MacOS", "Main"),
            Path.Combine(fullRoot, "HNMO-game.app", "Contents", "MacOS", "HNMO-game"),
            Path.Combine(fullRoot, "Main.app", "Contents", "MacOS", "Main"),
            Path.Combine(fullRoot, "game", "HNMO-game.app", "Contents", "MacOS", "Main"),
            Path.Combine(fullRoot, "game", "Main.app", "Contents", "MacOS", "Main"),
            Path.Combine(fullRoot, "game", "Main"),
            Path.Combine(fullRoot, "Main"),
        };

        if (OperatingSystem.IsWindows())
        {
            candidates.Add(Path.Combine(fullRoot, "game", "HNMO-game.exe"));
            candidates.Add(Path.Combine(fullRoot, "HNMO-game.exe"));
            candidates.Add(Path.Combine(fullRoot, "game", "Main.exe"));
            candidates.Add(Path.Combine(fullRoot, "Main.exe"));
        }

        foreach (var candidate in candidates)
        {
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    /// <summary>
    /// Resolves the working directory expected by C++ <c>SeasonData::ResolveWorkingDirectory</c>,
    /// preferring <paramref name="clientRoot"/> when <c>Data/hnmo.pak</c> exists there.
    /// </summary>
    /// <param name="gameExecutablePath">Full path to the game executable.</param>
    /// <param name="clientRoot">Resolved client root folder.</param>
    /// <returns>The working directory path for <see cref="ProcessStartInfo.WorkingDirectory"/>.</returns>
    public static string ResolveGameWorkingDirectory(string gameExecutablePath, string? clientRoot = null)
    {
        if (!string.IsNullOrWhiteSpace(clientRoot))
        {
            var fullRoot = Path.GetFullPath(clientRoot);
            if (File.Exists(Path.Combine(fullRoot, "Data", "hnmo.pak")) ||
                Directory.Exists(Path.Combine(fullRoot, "Data")))
            {
                return fullRoot;
            }
        }

        var exeDir = Path.GetDirectoryName(Path.GetFullPath(gameExecutablePath)) ?? AppContext.BaseDirectory;
        if (HostProfileLoader.TryGetAppBundleDirectories(exeDir, out var resourcesDir, out var bundleParent))
        {
            if (File.Exists(Path.Combine(resourcesDir, "Data", "hnmo.pak")))
            {
                return resourcesDir;
            }

            if (File.Exists(Path.Combine(bundleParent, "Data", "hnmo.pak")))
            {
                return bundleParent;
            }
        }

        if (string.Equals(Path.GetFileName(exeDir), "game", StringComparison.OrdinalIgnoreCase))
        {
            var parent = Path.GetDirectoryName(exeDir);
            if (!string.IsNullOrWhiteSpace(parent) && File.Exists(Path.Combine(parent, "Data", "hnmo.pak")))
            {
                return parent;
            }
        }

        return exeDir;
    }

    /// <summary>
    /// Resolves the metadata host, scheme, and port from a server's configured website URL (<c>http</c> or <c>https</c>).
    /// </summary>
    /// <param name="websiteUrl">The server's configured website URL.</param>
    /// <returns>The host, lowercase scheme, and explicit or default port; or <c>(null, null, null)</c> when unset or unsupported.</returns>
    public static (string? WebHost, string? WebScheme, int? WebPort) ResolveWebMetadataEndpoint(string? websiteUrl)
    {
        if (string.IsNullOrWhiteSpace(websiteUrl)
            || !Uri.TryCreate(websiteUrl.Trim(), UriKind.Absolute, out var siteUri))
        {
            return (null, null, null);
        }

        if (string.Equals(siteUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return (siteUri.Host, "https", siteUri.IsDefaultPort ? 443 : siteUri.Port);
        }

        if (string.Equals(siteUri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase))
        {
            return (siteUri.Host, "http", siteUri.IsDefaultPort ? 80 : siteUri.Port);
        }

        return (null, null, null);
    }

    /// <summary>
    /// Constructs a hardened <see cref="ProcessStartInfo"/> launching the C++ game client directly.
    /// Passes one-time website login tickets and optional host display name strictly via environment variables rather than CLI arguments.
    /// </summary>
    /// <param name="gameExecutablePath">Full path to the game executable.</param>
    /// <param name="host">Server host.</param>
    /// <param name="port">Server port.</param>
    /// <param name="workingDirectory">Working directory containing <c>Data/hnmo.pak</c>, or <c>null</c> to resolve automatically.</param>
    /// <param name="loginUsername">Optional account name for website ticket redeem.</param>
    /// <param name="loginTicket">Optional one-time login ticket (<c>HNMO_LOGIN_TICKET</c>).</param>
    /// <param name="hostName">Optional configured host display name (<c>HNMO_HOST_NAME</c>).</param>
    /// <param name="realm">The chosen realm (<c>HNMO_REALM</c>).</param>
    /// <param name="webHost">Optional distinct HTTPS/HTTP metadata host (<c>HNMO_WEB_HOST</c>).</param>
    /// <param name="webScheme">Optional metadata scheme (<c>https</c> or <c>http</c>).</param>
    /// <param name="webPort">Optional metadata port (<c>1..65535</c>).</param>
    /// <returns>Configured <see cref="ProcessStartInfo"/>.</returns>
    public static ProcessStartInfo CreateStartInfo(
        string gameExecutablePath,
        string host,
        int port,
        string? workingDirectory = null,
        string? loginUsername = null,
        string? loginTicket = null,
        string? hostName = null,
        string? realm = null,
        string? webHost = null,
        string? webScheme = null,
        int? webPort = null)
    {
        if (string.IsNullOrWhiteSpace(gameExecutablePath))
        {
            throw new ArgumentException("Game executable path is required.", nameof(gameExecutablePath));
        }

        var fullExe = Path.GetFullPath(gameExecutablePath);
        var resolvedWorkingDir = string.IsNullOrWhiteSpace(workingDirectory)
            ? ResolveGameWorkingDirectory(fullExe)
            : Path.GetFullPath(workingDirectory);

        var startInfo = new ProcessStartInfo
        {
            FileName = fullExe,
            WorkingDirectory = resolvedWorkingDir,
            UseShellExecute = false,
        };

        foreach (var arg in BuildArguments(host, port))
        {
            startInfo.ArgumentList.Add(arg);
        }

        if (!string.IsNullOrWhiteSpace(loginUsername) && !string.IsNullOrWhiteSpace(loginTicket))
        {
            startInfo.Environment["HNMO_LOGIN_USER"] = loginUsername.Trim();
            startInfo.Environment["HNMO_LOGIN_TICKET"] = loginTicket.Trim();
        }
        else
        {
            startInfo.Environment.Remove("HNMO_LOGIN_USER");
            startInfo.Environment.Remove("HNMO_LOGIN_TICKET");
        }

        var sanitizedHostName = NormalizeHostNameForEnvironment(hostName);
        if (sanitizedHostName is not null)
        {
            startInfo.Environment["HNMO_HOST_NAME"] = sanitizedHostName;
        }
        else
        {
            startInfo.Environment.Remove("HNMO_HOST_NAME");
        }

        SetOrRemove(startInfo, RealmVariable, NormalizeRealm(realm));

        if (!string.IsNullOrWhiteSpace(webHost) && !webHost.Trim().Any(char.IsWhiteSpace))
        {
            startInfo.Environment["HNMO_WEB_HOST"] = webHost.Trim();
        }

        if (webScheme?.Trim().ToLowerInvariant() is "https" or "http")
        {
            startInfo.Environment["HNMO_WEB_SCHEME"] = webScheme.Trim().ToLowerInvariant();
        }

        if (webPort is >= 1 and <= 65535)
        {
            startInfo.Environment["HNMO_WEB_PORT"] = webPort.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        return startInfo;
    }

    /// <summary>Returns the realm key as the game takes it (<c>s6</c>, <c>s9</c>, <c>arena</c>, <c>classic</c>).</summary>
    /// <param name="realm">The chosen realm.</param>
    /// <returns>The key, or null when there is none to pass.</returns>
    public static string? NormalizeRealm(string? realm)
    {
        var key = realm?.Trim().ToLowerInvariant();
        return key is { Length: > 0 and <= 16 }
            && key.All(c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '_' or '-')
            ? key
            : null;
    }

    private static void SetOrRemove(ProcessStartInfo startInfo, string name, string? value)
    {
        if (value is null)
        {
            startInfo.Environment.Remove(name);
        }
        else
        {
            startInfo.Environment[name] = value;
        }
    }

    private static bool IsBidiFormatCodePoint(int codePoint) =>
        codePoint == 0x061C
        || (codePoint >= 0x200B && codePoint <= 0x200F)
        || (codePoint >= 0x2028 && codePoint <= 0x2029)
        || (codePoint >= 0x202A && codePoint <= 0x202E)
        || (codePoint >= 0x2066 && codePoint <= 0x2069)
        || codePoint == 0xFEFF;

    private static string? NormalizeHostNameForEnvironment(string? rawHostName)
    {
        if (string.IsNullOrWhiteSpace(rawHostName))
        {
            return null;
        }

        const int maxHostNameChars = 128;
        var cleaned = new System.Text.StringBuilder(Math.Min(rawHostName.Length, maxHostNameChars));
        var pendingSpace = false;
        for (var i = 0; i < rawHostName.Length;)
        {
            int codePoint;
            int unitLength;
            if (char.IsSurrogatePair(rawHostName, i))
            {
                codePoint = char.ConvertToUtf32(rawHostName, i);
                unitLength = 2;
            }
            else
            {
                var ch = rawHostName[i];
                if (char.IsSurrogate(ch))
                {
                    i++;
                    continue;
                }

                codePoint = ch;
                unitLength = 1;
            }

            i += unitLength;

            if (IsBidiFormatCodePoint(codePoint))
            {
                continue;
            }

            if (System.Text.Rune.IsControl(new System.Text.Rune(codePoint)) || codePoint == ' ')
            {
                if (cleaned.Length > 0)
                {
                    pendingSpace = true;
                }

                continue;
            }

            var spaceUnits = pendingSpace ? 1 : 0;
            if (cleaned.Length + spaceUnits + unitLength > maxHostNameChars)
            {
                break;
            }

            if (pendingSpace)
            {
                cleaned.Append(' ');
                pendingSpace = false;
            }

            if (unitLength == 2)
            {
                cleaned.Append(rawHostName[i - 2]);
                cleaned.Append(rawHostName[i - 1]);
            }
            else
            {
                cleaned.Append((char)codePoint);
            }
        }

        var result = cleaned.ToString().TrimEnd();
        return result.Length > 0 ? result : null;
    }

    /// <summary>
    /// Starts the game client process cleanly without relying on any Windows registry state.
    /// </summary>
    /// <param name="startInfo">Prepared <see cref="ProcessStartInfo"/>.</param>
    /// <returns>Started process instance, or <c>null</c> if the OS failed to start it.</returns>
    public static Process? StartGameClient(ProcessStartInfo startInfo)
    {
        ArgumentNullException.ThrowIfNull(startInfo);
        if (!File.Exists(startInfo.FileName))
        {
            return null;
        }

        EnsureUnixExecutableBit(startInfo.FileName);
        return Process.Start(startInfo);
    }

    /// <summary>
    /// Ensures Unix executable permissions (<c>0755</c>) on macOS/Linux binaries when extracted or updated.
    /// </summary>
    /// <param name="filePath">Executable path.</param>
    public static void EnsureUnixExecutableBit(string filePath)
    {
        if (OperatingSystem.IsWindows() || !File.Exists(filePath))
        {
            return;
        }

        try
        {
            var mode = File.GetUnixFileMode(filePath);
            var required = UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;
            if ((mode & UnixFileMode.UserExecute) == 0)
            {
                File.SetUnixFileMode(filePath, mode | required | UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
        }
    }
}
