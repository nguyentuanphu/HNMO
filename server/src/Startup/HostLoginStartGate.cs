// <copyright file="HostLoginStartGate.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup;

using System.Threading;
using HNMO.Integrity;

/// <summary>
/// Whether this program's game waits for the host's sign-in. It is decided once, when the program starts: from then on it
/// can only open, so a running game is never closed by the renewal. While it waits, the admin panel, the database, the
/// website and the Hub link work as always.
/// </summary>
internal static class HostLoginStartGate
{
    private static int _waiting;

    /// <summary>Gets a value indicating whether the game waits for the host's sign-in.</summary>
    internal static bool IsWaiting => Volatile.Read(ref _waiting) != 0;

    /// <summary>Decides at the program's start.</summary>
    /// <param name="status">The renewal's state.</param>
    internal static void DecideAtStart(HostLoginStatus status) => Volatile.Write(ref _waiting, status.IsStartLocked ? 1 : 0);

    /// <summary>Opens the gate when the start is no longer locked.</summary>
    /// <param name="status">The renewal's state now.</param>
    /// <returns><see langword="true"/> once, for the caller which then opens the game.</returns>
    internal static bool TryOpen(HostLoginStatus status) => !status.IsStartLocked && Interlocked.Exchange(ref _waiting, 0) != 0;

    /// <summary>Waits again after the game could not be opened, so it is tried again.</summary>
    internal static void Retry() => Volatile.Write(ref _waiting, 1);
}
