// <copyright file="IGmGiftAuthority.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System.Threading;
using System.Threading.Tasks;

/// <summary>
/// The K3 gift check for GM chat commands, provided by the admin panel (host, delegates, daily limits, audit).
/// </summary>
public interface IGmGiftAuthority
{
    /// <summary>Checks a GM command and, when it is allowed, writes it to the admin audit so it counts towards the limits.</summary>
    /// <param name="accountLogin">The GM's account login.</param>
    /// <param name="command">The command, e.g. <c>/item</c>.</param>
    /// <param name="target">The character the command changes.</param>
    /// <param name="values">What the command asks for.</param>
    /// <param name="reason">The reason given with the command, if any.</param>
    /// <param name="itemCount">Item pieces the command creates.</param>
    /// <param name="coinCount">Coins the command gives.</param>
    /// <param name="hostOnly">Whether only the host may use the command.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns><see langword="null"/> when allowed; otherwise why it was refused.</returns>
    ValueTask<string?> CheckAsync(
        string accountLogin,
        string command,
        string target,
        string values,
        string? reason,
        long itemCount,
        long coinCount,
        bool hostOnly,
        CancellationToken cancellationToken = default);

    /// <summary>Records the execution outcome of an allowed GM command in the admin audit.</summary>
    /// <param name="accountLogin">The GM's account login.</param>
    /// <param name="command">The command, e.g. <c>/item</c>.</param>
    /// <param name="target">The character the command changes.</param>
    /// <param name="values">What the command asked for.</param>
    /// <param name="reason">The reason given with the command, if any.</param>
    /// <param name="itemCount">Item pieces the command creates.</param>
    /// <param name="coinCount">Coins the command gives.</param>
    /// <param name="succeeded">Whether the command actually succeeded.</param>
    /// <param name="failureReason">Optional failure message when <paramref name="succeeded"/> is <see langword="false"/>.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the asynchronous write.</returns>
    ValueTask RecordOutcomeAsync(
        string accountLogin,
        string command,
        string target,
        string values,
        string? reason,
        long itemCount,
        long coinCount,
        bool succeeded,
        string? failureReason = null,
        CancellationToken cancellationToken = default)
        => ValueTask.CompletedTask;
}
