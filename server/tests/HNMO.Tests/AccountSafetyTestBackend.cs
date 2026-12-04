// <copyright file="AccountSafetyTestBackend.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Threading;
using HNMO.Persistence;

/// <summary>
/// A row backend for the account safety tests which wraps another one (in memory by default) and can fail its next
/// writes before anything is committed, or hold a write until the test lets it go.
/// </summary>
internal sealed class AccountSafetyTestBackend : IHnmoVersionedRowBackend
{
    private readonly IHnmoVersionedRowBackend _inner;
    private int _conflicts;
    private int _failNext;
    private int _upserts;
    private int _failures;
    private int _beforeCommitRunning;

    /// <summary>
    /// Initializes a new instance of the <see cref="AccountSafetyTestBackend"/> class.
    /// </summary>
    /// <param name="inner">The backend which keeps the rows; in memory when <c>null</c>.</param>
    public AccountSafetyTestBackend(IHnmoVersionedRowBackend? inner = null)
    {
        this._inner = inner ?? new InMemoryHnmoPlayerStateRowBackend();
    }

    /// <summary>Gets or sets an action which runs once before the next versioned commit (e.g. another process writes).</summary>
    public Action? BeforeNextCommit { get; set; }

    /// <summary>Gets the number of versioned commits refused because of a version conflict.</summary>
    public int Conflicts => Volatile.Read(ref this._conflicts);

    /// <summary>Gets or sets the gate a write waits for (<c>null</c>: no wait).</summary>
    public ManualResetEventSlim? Gate { get; set; }

    /// <summary>Gets the event which is set when a write reached the gate.</summary>
    public ManualResetEventSlim Entered { get; } = new(false);

    /// <summary>Gets the number of committed writes.</summary>
    public int Upserts => Volatile.Read(ref this._upserts);

    /// <summary>Gets the number of failed writes.</summary>
    public int Failures => Volatile.Read(ref this._failures);

    /// <summary>Makes the next writes fail before they are committed.</summary>
    /// <param name="count">How many.</param>
    public void FailNext(int count) => Volatile.Write(ref this._failNext, count);

    /// <inheritdoc />
    public void EnsureSchema() => this._inner.EnsureSchema();

    /// <inheritdoc />
    public IReadOnlyList<HnmoFeatureRow> LoadAll(string feature) => this._inner.LoadAll(feature);

    /// <inheritdoc />
    public void UpsertBatch(IReadOnlyList<HnmoFeatureRow> upserts, IReadOnlyList<(string Feature, string ScopeId)> deletes)
    {
        this.BeforeWrite();
        this._inner.UpsertBatch(upserts, deletes);
        Interlocked.Increment(ref this._upserts);
    }

    /// <inheritdoc />
    public IReadOnlyList<HnmoVersionedRow> LoadAllVersioned(string feature) => this._inner.LoadAllVersioned(feature);

    /// <inheritdoc />
    public HnmoVersionedRow? FindVersioned(string feature, string scopeId) => this._inner.FindVersioned(feature, scopeId);

    /// <inheritdoc />
    public IReadOnlyList<HnmoFeatureRow> LoadScopeRows(string feature, string scopePrefix) => this._inner.LoadScopeRows(feature, scopePrefix);

    /// <inheritdoc />
    public bool TryCommit(HnmoVersionedWrite? write, IReadOnlyList<HnmoFeatureRow> appends, IReadOnlyList<(string Feature, string ScopeId)> deletes)
    {
        this.BeforeWrite();
        if (Interlocked.Exchange(ref this._beforeCommitRunning, 1) == 0)
        {
            try
            {
                var before = this.BeforeNextCommit;
                this.BeforeNextCommit = null;
                before?.Invoke();
            }
            finally
            {
                Volatile.Write(ref this._beforeCommitRunning, 0);
            }
        }

        if (!this._inner.TryCommit(write, appends, deletes))
        {
            Interlocked.Increment(ref this._conflicts);
            return false;
        }

        Interlocked.Increment(ref this._upserts);
        return true;
    }

    private void BeforeWrite()
    {
        if (this.Gate is { } gate)
        {
            this.Entered.Set();
            if (!gate.Wait(TimeSpan.FromSeconds(20)))
            {
                throw new TimeoutException("The test didn't open the gate.");
            }
        }

        if (Interlocked.Decrement(ref this._failNext) >= 0)
        {
            Interlocked.Increment(ref this._failures);
            throw new InvalidOperationException("Simulated backend failure before the commit.");
        }

        Interlocked.Exchange(ref this._failNext, 0);
    }

    /// <inheritdoc />
    public int ArchiveExpired(DateTime cutoffUtc, string? feature = null) => this._inner.ArchiveExpired(cutoffUtc, feature);

    /// <inheritdoc />
    public int CountRows(string? feature = null) => this._inner.CountRows(feature);

    /// <inheritdoc />
    public int CountArchivedRows(string? feature = null) => this._inner.CountArchivedRows(feature);
}
