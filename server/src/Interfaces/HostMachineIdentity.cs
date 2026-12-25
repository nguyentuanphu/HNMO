// <copyright file="HostMachineIdentity.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

/// <summary>
/// Stable computer identity for HNMO licence binding and update authorization.
/// </summary>
public static class HostMachineIdentity
{
    private const int ReadAttempts = 5;

    private static readonly Lazy<(string Id, bool HasRealSystemId)> RealMachine = new(() => ReadMachineId(ReadSystemId));

    /// <summary>
    /// Gets the id of this computer for a license bound to it: the first 16 hex digits of the SHA-256 of the
    /// system's own id (Windows MachineGuid, Linux /etc/machine-id, macOS IOPlatformUUID), falling back to
    /// <see cref="LegacyMachineId"/> when none is present.
    /// </summary>
    public static string MachineId => RealMachine.Value.Id;

    /// <summary>
    /// Gets a value indicating whether <see cref="MachineId"/> was derived from a real OS system identifier
    /// (Windows MachineGuid, Linux <c>/etc/machine-id</c>, or macOS IOPlatformUUID) rather than the computer name fallback.
    /// </summary>
    public static bool HasRealSystemId => RealMachine.Value.HasRealSystemId;

    /// <summary>
    /// Gets the id earlier HNMO versions used: the first 16 hex digits of the SHA-256 of the computer's name.
    /// </summary>
    public static string LegacyMachineId
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Environment.MachineName.ToUpperInvariant())))[..16].ToLowerInvariant();

    /// <summary>The id made from a system id.</summary>
    /// <param name="systemId">The system's own id (MachineGuid, machine-id, IOPlatformUUID).</param>
    /// <returns>The id, or <c>null</c> for an empty one.</returns>
    public static string? MachineIdOf(string? systemId)
    {
        var id = systemId?.Trim().Replace("-", string.Empty, StringComparison.Ordinal).ToLowerInvariant();
        return string.IsNullOrEmpty(id) || id.All(c => c == '0')
            ? null
            : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("hnmo-machine|" + id)))[..16].ToLowerInvariant();
    }

    /// <summary>Reads the id; one that can't be read for a moment is tried again, so a start at a bad time doesn't look like another computer.</summary>
    /// <param name="readSystemId">Reads the system's own id; <c>null</c> when it has none.</param>
    /// <param name="wait">The wait between tries.</param>
    /// <returns>The id.</returns>
    internal static (string Id, bool HasRealSystemId) ReadMachineId(Func<string?> readSystemId, TimeSpan? wait = null)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return MachineIdOf(readSystemId()) is { } realId
                    ? (realId, true)
                    : (LegacyMachineId, false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or InvalidOperationException or System.ComponentModel.Win32Exception or ExternalException)
            {
                if (attempt >= ReadAttempts)
                {
                    return (LegacyMachineId, false);
                }

                Thread.Sleep(wait ?? TimeSpan.FromMilliseconds(200));
            }
        }
    }

    private static string? ReadSystemId()
    {
        if (OperatingSystem.IsWindows())
        {
            return Microsoft.Win32.Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Cryptography", "MachineGuid", null) as string;
        }

        if (OperatingSystem.IsMacOS())
        {
            return ReadMacPlatformUuid();
        }

        foreach (var file in new[] { "/etc/machine-id", "/var/lib/dbus/machine-id" })
        {
            if (File.Exists(file))
            {
                return File.ReadAllText(file);
            }
        }

        return null;
    }

    private static string? ReadMacPlatformUuid()
    {
        using var process = Process.Start(new ProcessStartInfo("ioreg", "-rd1 -c IOPlatformExpertDevice") { RedirectStandardOutput = true, UseShellExecute = false });
        if (process is null)
        {
            return null;
        }

        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit(5000);
        var line = output.Split('\n').FirstOrDefault(l => l.Contains("IOPlatformUUID", StringComparison.Ordinal));
        var parts = line?.Split('"');
        return parts is { Length: >= 4 } ? parts[3] : null;
    }
}
