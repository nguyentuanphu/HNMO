// <copyright file="PanelOptimisticConcurrencyGuard.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

/// <summary>
/// Tracks deterministic per-page revision hashes so that a stale browser tab or admin attempting
/// Save or Undo after another tab saved newer settings is blocked cleanly instead of silently clobbering.
/// </summary>
public sealed class PanelOptimisticConcurrencyGuard
{
    /// <summary>English prompt shown when a stale tab attempts Save or Undo.</summary>
    public const string StaleRevisionMessageEn = "Settings changed in another tab — reload first";

    /// <summary>Vietnamese prompt shown when a stale tab attempts Save or Undo.</summary>
    public const string StaleRevisionMessageVi = "Cài đặt đã thay đổi ở tab khác — hãy tải lại trang trước";

    private readonly ConcurrentDictionary<string, string> _revisions = new(StringComparer.OrdinalIgnoreCase);
    private readonly Lock _lock = new();

    /// <summary>Result of a Save or Undo optimistic-concurrency check.</summary>
    /// <param name="Allowed">Whether the operation matched the current page revision.</param>
    /// <param name="Action">The attempted action (<c>save</c> or <c>undo</c>).</param>
    /// <param name="ExpectedRevision">The revision token presented by the caller.</param>
    /// <param name="CurrentRevision">The latest revision token on the server.</param>
    /// <param name="MessageEn">English conflict message when <see cref="Allowed"/> is <c>false</c>.</param>
    /// <param name="MessageVi">Vietnamese conflict message when <see cref="Allowed"/> is <c>false</c>.</param>
    public sealed record ConcurrencyCheckResult(
        bool Allowed,
        string Action,
        string ExpectedRevision,
        string CurrentRevision,
        string? MessageEn,
        string? MessageVi);

    /// <summary>Computes a deterministic SHA-256 revision hash from a page's plug-in states.</summary>
    /// <param name="page">The AdminPanel page route.</param>
    /// <param name="states">The plug-in states for the page.</param>
    /// <returns>Lowercase hex SHA-256 revision hash.</returns>
    public static string ComputeRevisionHash(
        string page,
        IReadOnlyDictionary<Guid, PanelPlugInState> states)
    {
        ArgumentNullException.ThrowIfNull(states);

        var sb = new StringBuilder();
        sb.Append(page.Trim().ToLowerInvariant());
        foreach (var kvp in states.OrderBy(k => k.Key))
        {
            sb.Append('|')
              .Append(kvp.Key.ToString("N"))
              .Append(':')
              .Append(kvp.Value.IsActive ? '1' : '0')
              .Append(':')
              .Append(kvp.Value.Settings);
        }

        var hashBytes = SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString()));
        return Convert.ToHexStringLower(hashBytes);
    }

    /// <summary>Gets the current revision hash for a page, or initializes it to the empty-state hash if unseen.</summary>
    /// <param name="page">The AdminPanel page route.</param>
    /// <returns>The current revision hash.</returns>
    public string GetCurrentRevision(string page)
    {
        lock (this._lock)
        {
            if (this._revisions.TryGetValue(page, out var rev))
            {
                return rev;
            }

            var initial = ComputeRevisionHash(page, new Dictionary<Guid, PanelPlugInState>());
            this._revisions[page] = initial;
            return initial;
        }
    }

    /// <summary>Seeds or resets the tracked revision hash for a page.</summary>
    /// <param name="page">The AdminPanel page route.</param>
    /// <param name="revisionHash">The revision hash to record.</param>
    public void SetRevision(string page, string revisionHash)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(page);
        ArgumentException.ThrowIfNullOrWhiteSpace(revisionHash);

        lock (this._lock)
        {
            this._revisions[page] = revisionHash;
        }
    }

    /// <summary>
    /// Atomically verifies <paramref name="expectedRevision"/> matches the current revision for <paramref name="page"/>,
    /// advancing it to <paramref name="nextRevision"/> on success or returning a stale-tab conflict on mismatch.
    /// </summary>
    /// <param name="page">The AdminPanel page route.</param>
    /// <param name="expectedRevision">The revision token held by the caller's tab.</param>
    /// <param name="nextRevision">The new revision token after the Save or Undo.</param>
    /// <param name="action">Action label (<c>save</c> or <c>undo</c>).</param>
    /// <returns>The concurrency check result.</returns>
    public ConcurrencyCheckResult TryCommit(
        string page,
        string expectedRevision,
        string nextRevision,
        string action = "save")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(page);
        ArgumentException.ThrowIfNullOrWhiteSpace(nextRevision);

        lock (this._lock)
        {
            var current = this._revisions.TryGetValue(page, out var rev)
                ? rev
                : ComputeRevisionHash(page, new Dictionary<Guid, PanelPlugInState>());

            if (!string.Equals(current, expectedRevision, StringComparison.Ordinal))
            {
                return new ConcurrencyCheckResult(
                    Allowed: false,
                    Action: action,
                    ExpectedRevision: expectedRevision,
                    CurrentRevision: current,
                    MessageEn: StaleRevisionMessageEn,
                    MessageVi: StaleRevisionMessageVi);
            }

            this._revisions[page] = nextRevision;
            return new ConcurrencyCheckResult(
                Allowed: true,
                Action: action,
                ExpectedRevision: expectedRevision,
                CurrentRevision: nextRevision,
                MessageEn: null,
                MessageVi: null);
        }
    }
}
