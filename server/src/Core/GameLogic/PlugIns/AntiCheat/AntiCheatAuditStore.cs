// <copyright file="AntiCheatAuditStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.AntiCheat;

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
