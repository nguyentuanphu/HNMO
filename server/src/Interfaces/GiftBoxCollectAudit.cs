// <copyright file="GiftBoxCollectAudit.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System.Threading;

/// <summary>One delivered Gift Box letter collection (K4 weekly gift summary).</summary>
/// <param name="LetterId">The immutable letter identifier.</param>
/// <param name="AccountLogin">The collecting account.</param>
/// <param name="CharacterName">The receiving character.</param>
/// <param name="GrantedBy">The admin who sent the letter, if known.</param>
/// <param name="ItemCount">Items collected.</param>
/// <param name="CoinCount">Coins collected.</param>
/// <param name="CoinType">Cash shop coin type name (when coins were collected).</param>
/// <param name="Zen">Zen collected.</param>
/// <param name="Title">The letter title.</param>
/// <param name="AtUtc">When it was collected.</param>
public sealed record GiftBoxCollect(
    Guid LetterId,
    string AccountLogin,
    string CharacterName,
    string? GrantedBy,
    long ItemCount,
    long CoinCount,
    string? CoinType,
    long Zen,
    string Title,
    DateTime AtUtc);

/// <summary>
/// Sends every delivered Gift Box collection to the admin audit (set by the admin panel host), so collected letters
/// count as delivered in the weekly gift summary. The game never waits for it and never sees its errors.
/// </summary>
public static class GiftBoxCollectAudit
{
    private static int _pending;

    /// <summary>Gets or sets the sink that writes a collection to the admin audit; <see langword="null"/> when no admin panel runs here.</summary>
    public static Func<GiftBoxCollect, CancellationToken, ValueTask>? Sink { get; set; }

    /// <summary>Gets or sets the callback for write failures (set by the host to its logger).</summary>
    public static Action<string, Exception?>? OnProblem { get; set; }

    /// <summary>Hands a collection to the sink in the background. Never blocks or throws.</summary>
    /// <param name="collect">The collection.</param>
    public static void Record(GiftBoxCollect collect)
    {
        if (collect is null || (collect.ItemCount <= 0 && collect.CoinCount <= 0 && collect.Zen <= 0) || Sink is not { } sink)
        {
            return;
        }

        Interlocked.Increment(ref _pending);
        _ = Task.Run(async () =>
        {
            try
            {
                await sink(collect, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                OnProblem?.Invoke("Couldn't write the Gift Box collection to the admin audit.", ex);
            }
            finally
            {
                Interlocked.Decrement(ref _pending);
            }
        });
    }

    /// <summary>Waits until every queued collection has finished writing (shutdown and tests).</summary>
    /// <param name="timeout">Maximum wait.</param>
    /// <returns><see langword="true"/> when all writes finished before <paramref name="timeout"/>.</returns>
    public static async Task<bool> FlushAsync(TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (Volatile.Read(ref _pending) > 0 && DateTime.UtcNow < deadline)
        {
            await Task.Delay(10).ConfigureAwait(false);
        }

        return Volatile.Read(ref _pending) == 0;
    }
}
