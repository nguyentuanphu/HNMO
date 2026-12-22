// <copyright file="GiftCodeClaimAudit.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System.Threading;

/// <summary>One delivered part of a gift code redemption: the goods, or the coins (K4 weekly gift summary).</summary>
/// <param name="Reference">The redemption part's reference (unique; the goods and the coins have their own).</param>
/// <param name="Code">The code the player entered.</param>
/// <param name="GrantedBy">The admin who saved the code, if known.</param>
/// <param name="Reason">The code's reason, if any.</param>
/// <param name="AccountLogin">The redeeming account.</param>
/// <param name="CharacterName">The receiving character, for goods.</param>
/// <param name="ItemCount">Items given.</param>
/// <param name="CoinCount">Coins given.</param>
/// <param name="AtUtc">When it was given.</param>
/// <param name="CoinType">Cash shop coin type name (for coin claims).</param>
/// <param name="Zen">Zen amount given (for item/Zen claims).</param>
public sealed record GiftCodeClaim(
    string Reference,
    string Code,
    string? GrantedBy,
    string? Reason,
    string AccountLogin,
    string? CharacterName,
    long ItemCount,
    long CoinCount,
    DateTime AtUtc,
    string? CoinType = null,
    long Zen = 0);

/// <summary>
/// Sends every delivered gift code claim to the admin audit (set by the admin panel host), so the weekly gift summary
/// counts what players really got, not what a code could give. The game never waits for it and never sees its errors.
/// </summary>
public static class GiftCodeClaimAudit
{
    private static int _pending;

    /// <summary>Gets or sets the sink that writes a claim to the admin audit; <see langword="null"/> when no admin panel runs here.</summary>
    public static Func<GiftCodeClaim, CancellationToken, ValueTask>? Sink { get; set; }

    /// <summary>Gets or sets the callback for write failures (set by the host to its logger).</summary>
    public static Action<string, Exception?>? OnProblem { get; set; }

    /// <summary>Hands a claim to the sink in the background. Never blocks or throws.</summary>
    /// <param name="claim">The claim.</param>
    public static void Record(GiftCodeClaim claim)
    {
        if (claim is null || (claim.ItemCount <= 0 && claim.CoinCount <= 0 && claim.Zen <= 0) || Sink is not { } sink)
        {
            return;
        }

        Interlocked.Increment(ref _pending);
        _ = Task.Run(async () =>
        {
            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                await sink(claim, timeout.Token).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                try
                {
                    OnProblem?.Invoke($"Gift code claim {claim.Reference} couldn't be written to the admin audit; the weekly summary misses it.", ex);
                }
                catch
                {
                    // A broken logger must not matter here.
                }
            }
            finally
            {
                Interlocked.Decrement(ref _pending);
            }
        });
    }

    /// <summary>Waits until every handed-over claim is written (tests and shutdown).</summary>
    /// <param name="timeout">The longest wait.</param>
    /// <returns><see langword="true"/> if nothing is pending.</returns>
    public static async Task<bool> FlushAsync(TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (Volatile.Read(ref _pending) > 0)
        {
            if (DateTime.UtcNow >= deadline)
            {
                return false;
            }

            await Task.Delay(10).ConfigureAwait(false);
        }

        return true;
    }
}
