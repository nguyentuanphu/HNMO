// <copyright file="AntiCheatAuditStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.AntiCheat;

using System.Net;

/// <summary>A single anti-cheat audit log entry.</summary>
public sealed class AntiCheatAuditEntry
{
    public DateTime AtUtc { get; set; }

    public string Kind { get; set; } = string.Empty;

    public string Login { get; set; } = string.Empty;

    public string CharacterName { get; set; } = string.Empty;

    public string Address { get; set; } = string.Empty;

    public string ActionTaken { get; set; } = "LoggedOnly";

    public string Detail { get; set; } = string.Empty;
}

/// <summary>Evaluates per-IP and per-PC concurrent login limits.</summary>
public static class LoginLimitsStore
{
    /// <summary>Evaluates whether a new connection from <paramref name="ipAddress"/> / <paramref name="machineId"/> exceeds limits.</summary>
    public static (bool IpExceeded, bool PcExceeded, int IpCount, int PcCount) Evaluate(
        IEnumerable<(string? Ip, string? MachineId)> activeSessions,
        string? ipAddress,
        string? machineId,
        int maxPerIp,
        bool exemptLoopback)
    {
        ArgumentNullException.ThrowIfNull(activeSessions);
        var normalizedIp = NormalizeIp(ipAddress);
        var isLoopback = exemptLoopback && IPAddress.TryParse(normalizedIp, out var parsed) && IPAddress.IsLoopback(parsed);

        var ipCount = 0;
        var pcCount = 0;
        var trimmedPc = machineId?.Trim() ?? string.Empty;

        foreach (var (ip, pc) in activeSessions)
        {
            if (!isLoopback && !string.IsNullOrEmpty(normalizedIp) && string.Equals(NormalizeIp(ip), normalizedIp, StringComparison.OrdinalIgnoreCase))
            {
                ipCount++;
            }

            if (!string.IsNullOrEmpty(trimmedPc) && string.Equals(pc?.Trim(), trimmedPc, StringComparison.OrdinalIgnoreCase))
            {
                pcCount++;
            }
        }

        var limit = Math.Max(1, maxPerIp);
        return (!isLoopback && ipCount > limit, !string.IsNullOrEmpty(trimmedPc) && pcCount > limit, ipCount, pcCount);
    }

    public static string NormalizeIp(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        var trimmed = raw.Trim();
        return IPAddress.TryParse(trimmed, out var ip)
            ? (ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4().ToString() : ip.ToString())
            : trimmed;
    }
}

/// <summary>Persists anti-cheat audit entries in <see cref="IHnmoStateStore"/>.</summary>
public static class AntiCheatAuditStore
{
    public const string SectionKey = "antiCheatAudit";

    public static void Record(IHnmoStateStore store, string? fileName, AntiCheatAuditEntry entry, int maxEntries = 500)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(entry);
        var cap = Math.Clamp(maxEntries, 10, 5000);

        store.Update<List<AntiCheatAuditEntry>>(
            fileName,
            SectionKey,
            existing =>
            {
                var list = existing ?? [];
                list.Insert(0, entry);
                if (list.Count > cap)
                {
                    list.RemoveRange(cap, list.Count - cap);
                }

                return list;
            });
    }

    public static IReadOnlyList<AntiCheatAuditEntry> ReadAll(IHnmoStateStore store, string? fileName)
        => store.Read<List<AntiCheatAuditEntry>>(fileName, SectionKey) ?? [];
}
