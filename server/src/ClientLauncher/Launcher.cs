// <copyright file="Launcher.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher;

using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.Versioning;
using System.Windows.Forms;
using HNMO.ClientLauncher.Core;
using Microsoft.Win32;

/// <summary>
/// The default launcher, which writes
/// * host and port into the registry (official way until season 6 at the global server)
/// * adds parameters /u and /p (works in some other versions of the game client)
/// before starting the main.exe.
/// </summary>
[SupportedOSPlatform("windows")]
public class Launcher : ILauncher
{
    /// <summary>
    /// The longest host the client takes with <c>/u</c> (its buffer holds 255 characters; a DNS name has at most 253).
    /// </summary>
    public const int MaxClientHostLength = 255;

    // The environment variables this launcher hands to the game.
    private static readonly string[] OwnVariables =
    [
        "HNMO_LOGIN_USER",
        "HNMO_LOGIN_TICKET",
        "HNMO_HOST_NAME",
        GameLauncher.RealmVariable,
    ];

    /// <summary>
    /// Gets or sets the host ip.
    /// </summary>
    public string? HostAddress { get; set; }

    /// <summary>
    /// Gets or sets the host port.
    /// </summary>
    public int HostPort { get; set; }

    /// <summary>
    /// Gets or sets the main executable path.
    /// </summary>
    public string? MainExePath { get; set; }

    /// <summary>
    /// Gets or sets the one-time website login username (never persisted or passed on the command line).
    /// </summary>
    public string? LoginUsername { get; set; }

    /// <summary>
    /// Gets or sets the one-time website login ticket (never persisted or passed on the command line).
    /// </summary>
    public string? LoginTicket { get; set; }

    /// <summary>
    /// Gets or sets the configured server host name used to label the game window title.
    /// </summary>
    public string? HostName { get; set; }

    /// <summary>
    /// Gets or sets the optional selected realm/season key (<c>s6</c>, <c>s9</c>, <c>arena</c>, <c>classic</c>)
    /// passed via <c>HNMO_REALM</c>.
    /// </summary>
    public string? Realm { get; set; }

    /// <summary>
    /// Gets or sets the language of the messages (<c>en</c> or <c>vi</c>).
    /// </summary>
    public string Language { get; set; } = "en";

    /// <summary>
    /// Gets or sets the optional separate HTTPS/HTTP metadata host (<c>HNMO_WEB_HOST</c>),
    /// used when <see cref="HostAddress"/> points to a loopback WSS relay forwarder (<c>127.0.0.1</c>).
    /// </summary>
    public string? WebHost { get; set; }

    /// <summary>
    /// Gets or sets the optional metadata URL scheme override (<c>https</c> or <c>http</c>).
    /// </summary>
    public string? WebScheme { get; set; }

    /// <summary>
    /// Gets or sets the optional metadata port override (<c>1..65535</c>).
    /// </summary>
    public int? WebPort { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether a failed registry write is ignored.
    /// The HNMO client takes the address from the command line (which wins over its config.ini), so the registry,
    /// which only older clients read, is a best effort: the launcher runs without elevation (asInvoker).
    /// </summary>
    public bool IsRegistryOptional { get; set; }

    /// <summary>Gets or sets the process starter delegate used to start the game process (test seam).</summary>
    internal Func<ProcessStartInfo, Process?> ProcessStarter { get; set; } = Process.Start;

    /// <summary>Gets or sets an optional error display delegate (test seam replacing <see cref="MessageBox.Show(string, string, MessageBoxButtons, MessageBoxIcon)"/>).</summary>
    internal Action<string, string>? ErrorPresenter { get; set; }

    /// <summary>
    /// Builds the command line arguments for main.exe, one entry each: <c>connect /u&lt;host&gt; /p&lt;port&gt;</c>.
    /// The client reads <c>/u</c> and <c>/p</c> (up to the next space) and then ignores config.ini's
    /// [CONNECTION SETTINGS] ServerIP/ServerPort. The host may be an IP literal or a host name: the client resolves a
    /// name through the OS on every connect, so a server that moved to a new IP is found without restarting.
    /// </summary>
    /// <param name="host">The IP literal or host name.</param>
    /// <param name="port">The port.</param>
    /// <returns>The arguments.</returns>
    public static IReadOnlyList<string> BuildArguments(string host, int port)
    {
        if (string.IsNullOrWhiteSpace(host) || host.Any(char.IsWhiteSpace) || host.Contains('\0'))
        {
            throw new ArgumentException("The address must not be empty or contain spaces.", nameof(host));
        }

        if (host.Length > MaxClientHostLength)
        {
            throw new ArgumentException($"The address must not be longer than {MaxClientHostLength} characters.", nameof(host));
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(port, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(port, 65535);
        return ["connect", $"/u{host}", $"/p{port.ToString(System.Globalization.CultureInfo.InvariantCulture)}"];
    }

    /// <summary>
    /// The host main.exe gets with <c>/u</c>: the profile's host as written (an IP literal or a host name), not an
    /// address resolved once by the launcher, so the client follows the name to a new IP on its next connect.
    /// </summary>
    /// <param name="profileHost">The host of the profile or settings.</param>
    /// <returns>The host to pass, or null when it can't be passed (empty, spaces, too long).</returns>
    public static string? ClientHost(string? profileHost)
    {
        var host = profileHost?.Trim();
        if (string.IsNullOrEmpty(host) || host.Any(char.IsWhiteSpace) || host.Contains('\0') || host.Length > MaxClientHostLength)
        {
            return null;
        }

        return host;
    }

    /// <summary>
    /// Creates the start info for main.exe.
    /// </summary>
    /// <param name="mainExePath">The path of main.exe.</param>
    /// <param name="host">The IP literal or host name.</param>
    /// <param name="port">The port.</param>
    /// <param name="loginUsername">Optional one-time website login username.</param>
    /// <param name="loginTicket">Optional one-time website login ticket.</param>
    /// <param name="hostName">Optional configured host display name passed via environment.</param>
    /// <param name="realm">Optional realm/season key passed via <c>HNMO_REALM</c>.</param>
    /// <param name="forceShellExecute">When <see langword="true"/> and no login ticket is present, forces Windows shell launch (<see cref="ProcessStartInfo.UseShellExecute"/>) without environment overrides so elevation manifests can prompt.</param>
    /// <param name="webHost">Optional distinct HTTPS/HTTP metadata host passed via <c>HNMO_WEB_HOST</c>.</param>
    /// <param name="webScheme">Optional metadata scheme (<c>https</c> or <c>http</c>) passed via <c>HNMO_WEB_SCHEME</c>.</param>
    /// <param name="webPort">Optional metadata port passed via <c>HNMO_WEB_PORT</c>.</param>
    /// <returns>The start info.</returns>
    public static ProcessStartInfo CreateStartInfo(
        string mainExePath,
        string host,
        int port,
        string? loginUsername = null,
        string? loginTicket = null,
        string? hostName = null,
        string? realm = null,
        bool forceShellExecute = false,
        string? webHost = null,
        string? webScheme = null,
        int? webPort = null)
    {
        // A full path has only backslashes, so the client's search for "/u" and "/p" can't hit the exe path.
        var fullPath = Path.GetFullPath(mainExePath);
        var exeDir = Path.GetDirectoryName(fullPath)!;
        var workingDir = string.Equals(Path.GetFileName(exeDir), "game", StringComparison.OrdinalIgnoreCase)
            ? Directory.GetParent(exeDir)?.FullName ?? exeDir
            : exeDir;
        var hasTicket = !string.IsNullOrWhiteSpace(loginTicket) && !string.IsNullOrWhiteSpace(loginUsername);
        var sanitizedHostName = NormalizeHostNameForEnvironment(hostName);
        var hasHostName = sanitizedHostName is not null;
        var normalizedRealm = GameLauncher.NormalizeRealm(realm);
        var sanitizedWebHost = ClientHost(webHost);
        var hasWebHost = sanitizedWebHost is not null;
        var sanitizedWebScheme = webScheme?.Trim().ToLowerInvariant() is "https" or "http" ? webScheme!.Trim().ToLowerInvariant() : null;
        var hasWebPort = webPort is >= 1 and <= 65535;

        // Values which the launcher itself inherited must not reach the game: a changed environment needs a direct start.
        // If error 740 occurs without a login ticket (e.g. Run as administrator compatibility flag), a single retry
        // with forceShellExecute drops environment overrides (only the realm hint is lost) so UAC can elevate.
        var needsEnvironment = hasTicket || !string.IsNullOrWhiteSpace(loginTicket)
            || (!forceShellExecute && (hasHostName || normalizedRealm is not null
                || hasWebHost || sanitizedWebScheme is not null || hasWebPort
                || OwnVariables.Any(name => Environment.GetEnvironmentVariable(name) is not null)));
        var startInfo = new ProcessStartInfo(fullPath)
        {
            WorkingDirectory = workingDir,
            UseShellExecute = !needsEnvironment,
        };
        if (!needsEnvironment)
        {
            startInfo.Verb = "open";
        }

        if (needsEnvironment)
        {
            foreach (var name in OwnVariables)
            {
                startInfo.Environment.Remove(name);
            }
        }

        if (hasTicket)
        {
            startInfo.Environment["HNMO_LOGIN_USER"] = loginUsername!.Trim();
            startInfo.Environment["HNMO_LOGIN_TICKET"] = loginTicket!.Trim();
        }

        if (needsEnvironment && hasHostName)
        {
            startInfo.Environment["HNMO_HOST_NAME"] = sanitizedHostName!;
        }

        if (needsEnvironment && normalizedRealm is not null)
        {
            startInfo.Environment[GameLauncher.RealmVariable] = normalizedRealm;
        }

        if (hasWebHost)
        {
            startInfo.Environment["HNMO_WEB_HOST"] = sanitizedWebHost!;
        }

        if (sanitizedWebScheme is not null)
        {
            startInfo.Environment["HNMO_WEB_SCHEME"] = sanitizedWebScheme;
        }

        if (hasWebPort)
        {
            startInfo.Environment["HNMO_WEB_PORT"] = webPort!.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        foreach (var argument in BuildArguments(host, port))
        {
            startInfo.ArgumentList.Add(argument);
        }

        if (OperatingSystem.IsWindows())
        {
            startInfo.LoadUserProfile = true;
        }

        return startInfo;
    }

    /// <summary>Gets the most recently launched game client process, if any.</summary>
    public Process? LastLaunchedProcess { get; private set; }

    /// <summary>
    /// Launches Mu with the set configuration.
    /// </summary>
    public void LaunchClient()
    {
        this.LastLaunchedProcess = null;
        if (string.IsNullOrWhiteSpace(this.HostAddress))
        {
            this.ShowError("LaunchNoHost");
            return;
        }

        if (string.IsNullOrWhiteSpace(this.MainExePath))
        {
            this.ShowError("LaunchNoGame");
            return;
        }

        var exeDirectory = Path.GetDirectoryName(Path.GetFullPath(this.MainExePath));
        var folderCheck = InstallFolderGuard.DetectServerInstallConflict(exeDirectory, this.Language);
        if (folderCheck.IsConflict)
        {
            this.ShowErrorMessage(folderCheck.Message);
            return;
        }

        if (ClientHost(this.HostAddress) is not { } clientHost)
        {
            this.ShowError("LaunchBadHost", this.HostAddress);
            return;
        }

        // Resolved here only to refuse a host that doesn't resolve at all, and for the registry, which older clients
        // read. The client itself gets the host as written (see ClientHost).
        if (this.ResolveHost() is not { } ipAddress)
        {
            this.ShowError("LaunchUnknownHost", this.HostAddress);
            return;
        }

        if (OperatingSystem.IsWindows())
        {
            try
            {
                this.WriteRegistry(ipAddress);
            }
            catch (Exception ex) when (this.IsRegistryOptional && ex is UnauthorizedAccessException or System.Security.SecurityException)
            {
                // Not elevated: the command line still carries the address.
            }
        }
        else
        {
            if (MessageBox.Show(
                    LauncherLocalization.Get("LaunchNonWindowsRegistryPrompt", this.Language),
                    LauncherLocalization.Get("LaunchErrorTitle", this.Language),
                    MessageBoxButtons.YesNo) != DialogResult.Yes)
            {
                return;
            }
        }

        try
        {
            Process? process;
            try
            {
                process = this.ProcessStarter(CreateStartInfo(
                    this.MainExePath!,
                    clientHost,
                    this.HostPort,
                    this.LoginUsername,
                    this.LoginTicket,
                    this.HostName,
                    this.Realm,
                    forceShellExecute: false,
                    this.WebHost,
                    this.WebScheme,
                    this.WebPort));
            }
            catch (Win32Exception ex) when (ex.NativeErrorCode == 740 && string.IsNullOrWhiteSpace(this.LoginTicket))
            {
                process = this.ProcessStarter(CreateStartInfo(
                    this.MainExePath!,
                    clientHost,
                    this.HostPort,
                    loginUsername: null,
                    loginTicket: null,
                    this.HostName,
                    this.Realm,
                    forceShellExecute: true,
                    this.WebHost,
                    this.WebScheme,
                    this.WebPort));
            }

            this.LastLaunchedProcess = process;
            if (process is null)
            {
                this.ShowError("LaunchFailedNull");
            }
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            this.ShowErrorMessage(FormatLaunchFailureMessage(ex, this.Language));
        }
        finally
        {
            this.LoginUsername = null;
            this.LoginTicket = null;
            this.HostName = null;
            this.Realm = null;
        }
    }

    /// <summary>Formats a localized user-facing error message when starting the game fails directly.</summary>
    /// <param name="exception">The exception thrown when starting the process.</param>
    /// <param name="language">Target UI language (<c>en</c> or <c>vi</c>).</param>
    /// <returns>Clear localized error message.</returns>
    internal static string FormatLaunchFailureMessage(Exception exception, string language)
    {
        if (exception is FileNotFoundException or DirectoryNotFoundException
            || exception is Win32Exception { NativeErrorCode: 2 or 3 })
        {
            return LauncherLocalization.Get("LaunchNoGame", language);
        }

        if (exception is Win32Exception { NativeErrorCode: 740 })
        {
            return LauncherLocalization.Get("LaunchElevationRequired", language);
        }

        if (exception is UnauthorizedAccessException
            || exception is Win32Exception { NativeErrorCode: 5 or 225 or 226 or 1260 or 4551 })
        {
            return string.Format(
                CultureInfo.CurrentCulture,
                LauncherLocalization.Get("LaunchBlockedOrDenied", language),
                exception.Message);
        }

        return string.Format(
            CultureInfo.CurrentCulture,
            LauncherLocalization.Get("LaunchFailed", language),
            exception.Message);
    }

    private void ShowError(string key, params object[] arguments) =>
        this.ShowErrorMessage(string.Format(CultureInfo.CurrentCulture, LauncherLocalization.Get(key, this.Language), arguments));

    private void ShowErrorMessage(string message)
    {
        var title = LauncherLocalization.Get("LaunchErrorTitle", this.Language);
        if (this.ErrorPresenter is not null)
        {
            this.ErrorPresenter(title, message);
            return;
        }

        MessageBox.Show(message, title, MessageBoxButtons.OK, MessageBoxIcon.Error);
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

    private void WriteRegistry(string ipAddress)
    {
        using var localMachineKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32);
        using var key = localMachineKey.CreateSubKey(@"SOFTWARE\WebZen\Mu\Connection");
        key.SetValue("Key", Environment.TickCount, RegistryValueKind.DWord);
        key.SetValue("ParameterA", this.HostEncode(ipAddress), RegistryValueKind.String);
        key.SetValue("ParameterB", this.PortEncode(ipAddress), RegistryValueKind.DWord);
    }

    /// <summary>
    /// Encodes the Port, so that the main.exe can read it.
    /// </summary>
    /// <returns>Encoded port value which will be put into ParameterB.</returns>
    private int PortEncode(string ipAddress)
    {
        var port = this.HostPort;
        switch (ipAddress.Length % 4)
        {
            case 0:
                port += 12 - (((port / 4) % 4) * 8);
                return port;

            case 1:
                port += 7 - ((port % 8) * 2);
                return port;

            case 2:
                port += 3 - ((port % 4) * 2);
                return port;

            case 3:
                port += (0x13 - ((port % 4) * 2)) - (((port / 0x10) % 2) * 0x20);
                return port;
            default:
                // we'll hopefully never run into this one
                return port;
        }
    }

    private string? ResolveHost()
    {
        if (IPAddress.TryParse(this.HostAddress, out _))
        {
            return this.HostAddress;
        }

        IPHostEntry entry;
        try
        {
            entry = Dns.GetHostEntry(this.HostAddress!);
        }
        catch (SocketException)
        {
            return null;
        }

        if (entry.AddressList.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork) is { } ipAddress)
        {
            var address = ipAddress.ToString();

            // The game client blocks connections to 127.0.0.1 (probably to prevent cheating).
            return address;
        }

        return null;
    }

    /// <summary>
    /// Encodes the IP Address of the server, so that the main.exe can read it.
    /// </summary>
    /// <returns>Encoded string value of the ip address which to put into ParameterA.</returns>
    private string HostEncode(string ipAddress)
    {
        var result = new StringBuilder();
        var counter = 0;
        foreach (var ch in ipAddress)
        {
            var encodedCharacter = '\0';
            counter++;
            switch (counter)
            {
                case 1:
                    encodedCharacter = (char)(ch + '\f');
                    break;

                case 2:
                    encodedCharacter = (char)(ch + '\a');
                    break;

                case 3:
                    encodedCharacter = (char)(ch + '\x0003');
                    break;

                case 4:
                    encodedCharacter = (char)(ch + '\x0013');
                    counter = 0;
                    break;
                default:
                    // we should not run into this case, since it's always 1 to 4.
                    break;
            }

            result.Append(encodedCharacter);
        }

        return result.ToString();
    }
}