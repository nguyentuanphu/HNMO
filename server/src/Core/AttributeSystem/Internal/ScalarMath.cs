// <copyright file="ScalarMath.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.AttributeSystem;

/// <summary>
/// IEEE-754 single/double precision arithmetic helpers for hysteresis deadbands, upper bounds, and wide summation.
/// </summary>
internal static class ScalarMath
{
    /// <summary>
    /// Updates <paramref name="currentSlot"/> only when the single-precision distance strictly exceeds <paramref name="deadbandFloor"/>.
    /// </summary>
    /// <param name="currentSlot">Reference to the stored raw scalar.</param>
    /// <param name="proposedScalar">The candidate value being assigned.</param>
    /// <param name="deadbandFloor">The strict hysteresis threshold.</param>
    /// <returns><c>true</c> when the slot was updated; otherwise <c>false</c> (including when either operand is <c>NaN</c>).</returns>
    internal static bool TryUpdateBeyondDeadband(ref float currentSlot, float proposedScalar, float deadbandFloor)
    {
        float delta = MathF.Abs(currentSlot - proposedScalar);
        if (delta > deadbandFloor)
        {
            currentSlot = proposedScalar;
            return true;
        }

        return false;
    }

    /// <summary>
    /// Applies an optional upper bound via <see cref="Math.Min(float, float)"/> so <c>NaN</c> propagates through caps.
    /// </summary>
    /// <param name="sample">The un-clamped value.</param>
    /// <param name="ceiling">The optional upper cap.</param>
    /// <returns>The bounded value.</returns>
    internal static float ClampByMin(float sample, float? ceiling)
    {
        return ceiling is float limit ? Math.Min(limit, sample) : sample;
    }

    /// <summary>
    /// Applies an optional upper bound using strict <c>&gt;</c> comparison for system-level attribute queries.
    /// </summary>
    /// <param name="sample">The queried attribute value.</param>
    /// <param name="ceiling">The optional definition cap.</param>
    /// <returns>The capped value when <paramref name="sample"/> exceeds <paramref name="ceiling"/>; otherwise <paramref name="sample"/>.</returns>
    internal static float CapWhenGreater(float sample, float? ceiling)
    {
        return ceiling is float limit && sample > limit ? limit : sample;
    }

    /// <summary>
    /// Sums element values in 64-bit IEEE-754 double precision initialized to <c>+0.0</c> before narrowing to 32-bit float.
    /// </summary>
    /// <param name="elements">The input span to sum.</param>
    /// <returns>The narrowed 32-bit sum.</returns>
    internal static float SumAsDoubleThenNarrow(ReadOnlySpan<IElement> elements)
    {
        double accumulator = 0.0;
        for (int idx = 0; idx < elements.Length; idx++)
        {
            accumulator += elements[idx].Value;
        }

        return (float)accumulator;
    }
}
