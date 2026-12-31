// <copyright file="DuplicateItemsEngine.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.DuplicateItems;

using HNMO.Persistence;

/// <summary>
/// Turns what the scan found into cases (pure, no database).
/// </summary>
public static class DuplicateItemsEngine
{
    /// <summary>
    /// Records the duplicates of a scan: a serial seen for the first time is a new open case; an open case gets the
    /// items as found now; a case an administrator decided stays decided while the items stay as they were allowed. It opens
    /// again when there are more copies than then, when another account or character has one, or when only one copy was left
    /// after a cleanup and another copy appears.
    /// </summary>
    /// <param name="data">The stored data (changed).</param>
    /// <param name="rows">The duplicate items the scan found.</param>
    /// <param name="utcNow">The time of the scan.</param>
    /// <returns>The cases which are new or open again.</returns>
    public static IReadOnlyList<DuplicateItemCase> Record(DuplicateItemsData data, IReadOnlyList<DuplicateItemRow> rows, DateTime utcNow)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(rows);
        var added = new List<DuplicateItemCase>();
        foreach (var group in rows.GroupBy(r => r.Serial))
        {
            var entries = group.Select(r => new DuplicateItemCaseEntry
            {
                ItemId = r.ItemId,
                Place = r.Place,
                CharacterName = r.CharacterName ?? string.Empty,
                AccountLogin = r.AccountLogin ?? string.Empty,
                ItemName = r.ItemName,
                Level = r.Level,
            }).ToList();
            if (entries.Count < 2)
            {
                continue;
            }

            var existing = data.Cases.FirstOrDefault(c => c.Serial == group.Key);
            if (existing is null)
            {
                var found = new DuplicateItemCase { Serial = group.Key, FoundAtUtc = utcNow, Items = entries };
                data.Cases.Add(found);
                added.Add(found);
            }
            else if (IsCleaned(existing))
            {
                existing.Resolved = false;
                existing.IsCleaned = false;
                existing.ResolvedAtUtc = null;
                existing.ResolvedBy = string.Empty;
                existing.Note = string.Empty;
                existing.FoundAtUtc = utcNow;
                existing.Items = entries;
                added.Add(existing);
            }
            else if (!existing.Resolved)
            {
                existing.Items = entries;
            }
            else if (HasGrown(existing.Items, entries))
            {
                existing.Items = entries;
                existing.FoundAtUtc = utcNow;
                existing.Resolved = false;
                existing.ResolvedAtUtc = null;
                added.Add(existing);
            }
        }

        data.LastScanUtc = utcNow;
        return added;
    }

    private static bool HasGrown(IReadOnlyCollection<DuplicateItemCaseEntry> allowed, IReadOnlyCollection<DuplicateItemCaseEntry> found)
    {
        if (found.Count > allowed.Count)
        {
            return true;
        }

        var owners = allowed.Select(Owner).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return found.Select(Owner).Any(owner => owner.Length > 0 && !owners.Contains(owner));

        // An account's vault has no character.
        static string Owner(DuplicateItemCaseEntry entry) => entry.AccountLogin.Length > 0 ? entry.AccountLogin : entry.CharacterName;
    }

    /// <summary>Gets the serials which are frozen: those of the open cases.</summary>
    /// <param name="data">The stored data.</param>
    /// <returns>The serials.</returns>
    public static HashSet<Guid> FrozenSerials(DuplicateItemsData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        return data.Cases.Where(c => !c.Resolved).Select(c => c.Serial).ToHashSet();
    }

    /// <summary>Gets the serials whose copies an administrator allowed to stay.</summary>
    /// <param name="data">The stored data.</param>
    /// <returns>The serials.</returns>
    public static HashSet<Guid> AllowedSerials(DuplicateItemsData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        return data.Cases.Where(c => c.Resolved && !IsCleaned(c)).Select(c => c.Serial).ToHashSet();
    }

    /// <summary>Closes the open cases of which only one copy is left, so that this one isn't frozen any more.</summary>
    /// <param name="data">The stored data (changed).</param>
    /// <param name="serials">The serials which aren't duplicates any more.</param>
    /// <param name="by">Who removed the copies.</param>
    /// <param name="note">The note.</param>
    /// <param name="utcNow">The time.</param>
    /// <returns><c>true</c>, if a case was closed.</returns>
    public static bool CloseCleanedCases(DuplicateItemsData data, IReadOnlySet<Guid> serials, string by, string note, DateTime utcNow)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(serials);
        var closed = false;
        foreach (var open in data.Cases.Where(c => !c.Resolved && serials.Contains(c.Serial)).ToList())
        {
            Resolve(data, open.Serial, by, note, utcNow);
            open.IsCleaned = true;
            closed = true;
        }

        return closed;
    }

    /// <summary>Marks a case decided: its items aren't frozen any more.</summary>
    /// <param name="data">The stored data (changed).</param>
    /// <param name="serial">The case's serial.</param>
    /// <param name="by">Who decided.</param>
    /// <param name="note">The note.</param>
    /// <param name="utcNow">The time.</param>
    /// <returns><c>true</c>, if an open case was decided.</returns>
    public static bool Resolve(DuplicateItemsData data, Guid serial, string by, string note, DateTime utcNow)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (data.Cases.FirstOrDefault(c => c.Serial == serial && !c.Resolved) is not { } open)
        {
            return false;
        }

        open.Resolved = true;
        open.ResolvedAtUtc = utcNow;
        open.ResolvedBy = by ?? string.Empty;
        open.Note = note ?? string.Empty;
        return true;
    }

    private static bool IsCleaned(DuplicateItemCase found) => found.Resolved && found.IsCleaned;
}
