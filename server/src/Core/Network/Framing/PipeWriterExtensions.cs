// <copyright file="PipeWriterExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network;

using System.IO.Pipelines;

/// <summary>
/// Helpers for <see cref="PipeWriter"/>.
/// </summary>
public static class PipeWriterExtension
{
    /// <summary>
    /// Advances <paramref name="writer"/> only when <paramref name="bytes"/> is greater than zero.
    /// </summary>
    /// <param name="writer">Target pipe writer.</param>
    /// <param name="bytes">Byte count to advance.</param>
    public static void AdvanceSafely(this PipeWriter writer, int bytes)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentOutOfRangeException.ThrowIfNegative(bytes);

        if (bytes > 0)
        {
            writer.Advance(bytes);
        }
    }
}
