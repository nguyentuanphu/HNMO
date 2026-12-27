// <copyright file="AdminChangeConfirmation.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using Nito.AsyncEx;

/// <summary>Two-phase preview and single-use cryptographic confirmation token manager (§3.2, §3.3).</summary>
public sealed class AdminChangeConfirmation(TimeProvider? time = null)
{
    private const int MaxPendingTokens = 1024;
    private const int MaxPendingPerActor = 64;
    private static readonly TimeSpan TokenLifetime = TimeSpan.FromMinutes(5);

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly Dictionary<string, PendingToken> _tokens = new(StringComparer.Ordinal);
    private readonly Lock _sync = new();

    /// <summary>Gets the serialization lock for mutating change execution.</summary>
    internal AsyncLock Gate { get; } = new();

    /// <summary>Creates a preview envelope and single-use confirmation token (§3.2).</summary>
    /// <param name="actor">The previewing actor.</param>
    /// <param name="operation">The operation name.</param>
    /// <param name="arguments">The operation arguments.</param>
    /// <param name="change">The preview diff object.</param>
    /// <returns>The preview JSON envelope.</returns>
    internal JsonObject Preview(AdminActor actor, string operation, object arguments, JsonObject change)
    {
        var clonedChange = change.DeepClone().AsObject();
        var digest = ComputeDigest(actor, operation, arguments, clonedChange);
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var expiresAt = this._time.GetUtcNow().Add(TokenLifetime);

        lock (this._sync)
        {
            this.PruneExpiredLocked(this._time.GetUtcNow());
            var actorCount = this._tokens.Values.Count(v =>
                string.Equals(v.ActorId, actor.Id, StringComparison.Ordinal)
                && string.Equals(v.Frontend, actor.Frontend, StringComparison.Ordinal));
            if (this._tokens.Count >= MaxPendingTokens || actorCount >= MaxPendingPerActor)
            {
                throw new AdminOperationException("Too many outstanding previews. Wait for them to expire.", AdminOperationErrorKind.Unavailable);
            }

            this._tokens[token] = new PendingToken(digest, expiresAt, actor.Id, actor.Frontend);
        }

        return new JsonObject
        {
            ["summary"] = "Preview only. Review the diff, then repeat exactly the same arguments with apply=true and the confirmationToken.",
            ["change"] = clonedChange.DeepClone(),
            ["affectedObjects"] = 1,
            ["restartRequired"] = !operation.StartsWith("characters_", StringComparison.Ordinal),
            ["restartGuidance"] = "Changes use the existing configuration notification path. Restart affected game servers when their subsystem does not reload these settings.",
            ["confirmationToken"] = token,
            ["expiresAt"] = expiresAt.ToString("O"),
        };
    }

    /// <summary>Validates and consumes a confirmation token for <paramref name="actor"/>, <paramref name="operation"/>, <paramref name="arguments"/>, and <paramref name="change"/>.</summary>
    /// <param name="actor">The applying actor.</param>
    /// <param name="operation">The operation name.</param>
    /// <param name="arguments">The operation arguments.</param>
    /// <param name="change">The change object.</param>
    /// <param name="confirmationToken">The confirmation token.</param>
    internal void Consume(AdminActor actor, string operation, object arguments, JsonObject change, string? confirmationToken)
    {
        if (string.IsNullOrWhiteSpace(confirmationToken))
        {
            throw new AdminOperationException("A valid confirmationToken is required when apply=true.", AdminOperationErrorKind.InvalidInput);
        }

        var expectedDigest = ComputeDigest(actor, operation, arguments, change);
        var now = this._time.GetUtcNow();

        lock (this._sync)
        {
            this.PruneExpiredLocked(now);
            if (!this._tokens.Remove(confirmationToken.Trim(), out var pending))
            {
                throw new AdminOperationException("Confirmation token is missing, expired, or already used.", AdminOperationErrorKind.Conflict);
            }

            if (pending.ExpiresAt <= now)
            {
                throw new AdminOperationException("Confirmation token has expired.", AdminOperationErrorKind.Conflict);
            }

            if (!CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(pending.Digest),
                Encoding.UTF8.GetBytes(expectedDigest)))
            {
                throw new AdminOperationException("Confirmation token does not match the requested change.", AdminOperationErrorKind.Conflict);
            }
        }
    }

    private static string ComputeDigest(AdminActor actor, string operation, object arguments, JsonObject change)
    {
        var payload = JsonSerializer.Serialize(new
        {
            actor.Id,
            actor.Frontend,
            operation,
            arguments,
            change,
        });
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(payload)));
    }

    private void PruneExpiredLocked(DateTimeOffset now)
    {
        foreach (var key in this._tokens.Where(kvp => kvp.Value.ExpiresAt <= now).Select(kvp => kvp.Key).ToList())
        {
            this._tokens.Remove(key);
        }
    }

    private sealed record PendingToken(string Digest, DateTimeOffset ExpiresAt, string ActorId, string Frontend);
}
