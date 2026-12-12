// <copyright file="GmCommandLog.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System;
using System.Collections.Generic;
using System.Linq;

/// <summary>One use, or refused use, of a GM chat command that gives items, zen, points or stats (K3).</summary>
/// <param name="Id">The row id.</param>
/// <param name="TimeUtc">When the command was used.</param>
/// <param name="AccountLogin">The GM's account login.</param>
/// <param name="CharacterName">The GM's character.</param>
/// <param name="Command">The command, e.g. <c>/setmoney</c>.</param>
/// <param name="Target">The character the command changed.</param>
/// <param name="Values">What the command asked for, e.g. <c>money=5000000</c>.</param>
/// <param name="Reason">The reason given with the command, if any.</param>
/// <param name="Outcome"><c>Allowed</c> or <c>Refused</c>.</param>
/// <param name="RefusalReason">Why it was refused.</param>
public sealed record GmCommandLogEntry(
    Guid Id,
    DateTimeOffset TimeUtc,
    string AccountLogin,
    string CharacterName,
    string Command,
    string Target,
    string Values,
    string Reason,
    string Outcome,
    string? RefusalReason);

/// <summary>Storage of <see cref="GmCommandLogEntry"/> rows.</summary>
public interface IGmCommandLogStore
{
    /// <summary>Adds a row.</summary>
    /// <param name="entry">The row.</param>
    void Append(GmCommandLogEntry entry);

    /// <summary>Reads rows, newest first.</summary>
    /// <param name="offset">Rows to skip.</param>
    /// <param name="count">Rows to read.</param>
    /// <returns>The rows and the total row count.</returns>
    (IReadOnlyList<GmCommandLogEntry> Items, int Total) ReadPage(int offset, int count);
}

/// <summary>Process-wide GM command log (K3): in memory by default, PostgreSQL when configured at startup.</summary>
public static class GmCommandLogRegistry
{
    private static readonly InMemoryStore DefaultStore = new();
    private static IGmCommandLogStore _store = DefaultStore;

    /// <summary>Gets the configured store.</summary>
    public static IGmCommandLogStore Store => _store;

    /// <summary>Configures the backing store.</summary>
    /// <param name="store">The store.</param>
    public static void Configure(IGmCommandLogStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
    }

    /// <summary>Resets to an empty in-memory store (tests).</summary>
    public static void ResetForTests()
    {
        DefaultStore.Clear();
        _store = DefaultStore;
    }

    private sealed class InMemoryStore : IGmCommandLogStore
    {
        private const int MaxRows = 10_000;
        private readonly List<GmCommandLogEntry> _rows = [];

        public void Append(GmCommandLogEntry entry)
        {
            lock (this._rows)
            {
                if (this._rows.Count >= MaxRows)
                {
                    this._rows.RemoveAt(0);
                }

                this._rows.Add(entry);
            }
        }

        public (IReadOnlyList<GmCommandLogEntry> Items, int Total) ReadPage(int offset, int count)
        {
            lock (this._rows)
            {
                var page = Enumerable.Reverse(this._rows).Skip(Math.Max(0, offset)).Take(Math.Max(0, count)).ToList();
                return (page, this._rows.Count);
            }
        }

        public void Clear()
        {
            lock (this._rows)
            {
                this._rows.Clear();
            }
        }
    }
}
