// <copyright file="StampedMemoSlot.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.AttributeSystem;

using System.Threading;

/// <summary>
/// Encapsulates a packed 64-bit lazy float memoization slot guarded by a monotonic mutation epoch.
/// </summary>
internal struct StampedMemoSlot
{
    private const ulong WarmMarker = 1UL << 32;
    private const ulong PayloadBitsMask = 0xFFFF_FFFFUL;

    private ulong _packedState;
    private ulong _mutationEpoch;
    private bool _listenersDetached;

    /// <summary>
    /// Gets the current mutation epoch counter (caller must hold the owning lock).
    /// </summary>
    internal readonly ulong CurrentEpoch => this._mutationEpoch;

    /// <summary>
    /// Gets a value indicating whether upstream event subscriptions have been detached.
    /// </summary>
    internal readonly bool IsDetached => this._listenersDetached;

    /// <summary>
    /// Attempts an atomic fast-path read of a warm cached sample, preserving IEEE-754 bit patterns including signed zero and NaN.
    /// </summary>
    /// <param name="sample">Receives the decoded 32-bit float when warm.</param>
    /// <returns><c>true</c> if a warm sample is present; otherwise <c>false</c>.</returns>
    internal bool TryReadWarm(out float sample)
    {
        ulong encoded = Volatile.Read(ref this._packedState);
        if ((encoded & WarmMarker) != 0UL)
        {
            sample = BitConverter.Int32BitsToSingle((int)(encoded & PayloadBitsMask));
            return true;
        }

        sample = 0.0f;
        return false;
    }

    /// <summary>
    /// Advances the epoch and clears any warm value (caller must hold the owning lock).
    /// </summary>
    internal void InvalidateUnderGate()
    {
        this._mutationEpoch++;
        Volatile.Write(ref this._packedState, 0UL);
    }

    /// <summary>
    /// Commits an evaluated sample into the slot only if no invalidation occurred since <paramref name="observedEpoch"/> (caller must hold the owning lock).
    /// </summary>
    /// <param name="observedEpoch">The epoch observed prior to evaluation.</param>
    /// <param name="evaluatedSample">The newly computed 32-bit float result.</param>
    internal void StoreIfEpochMatches(ulong observedEpoch, float evaluatedSample)
    {
        if (this._mutationEpoch == observedEpoch)
        {
            ulong payload = (uint)BitConverter.SingleToInt32Bits(evaluatedSample);
            Volatile.Write(ref this._packedState, WarmMarker | payload);
        }
    }

    /// <summary>
    /// Marks the slot as detached once during disposal without clearing any warm sample (caller must hold the owning lock).
    /// </summary>
    /// <returns><c>true</c> on the first transition to detached; <c>false</c> if already detached.</returns>
    internal bool TryBeginDetachUnderGate()
    {
        if (this._listenersDetached)
        {
            return false;
        }

        this._listenersDetached = true;
        return true;
    }
}
