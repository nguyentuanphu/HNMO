// <copyright file="GuidV7.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

/// <summary>
/// A generator for version 7 GUIDs, so that newer rows sort behind older ones in the indexes of the database. Layout:
/// The first 6 bytes are a unix timestamp in milliseconds, the most significant byte first.
/// The upper 4 bits of the 7th byte are the version number (7), the upper 2 bits of the 9th byte the variant.
/// The rest is random.
/// </summary>
public static class GuidV7
{
    /// <summary>
    /// Creates a new random guid.
    /// </summary>
    /// <returns>The new guid.</returns>
    public static Guid NewGuid() => NewGuid(DateTimeOffset.UtcNow);

    /// <summary>
    /// Creates a new random guid for the specified date.
    /// </summary>
    /// <param name="dateTimeOffset">The date time offset which is the prefix of the id.</param>
    /// <returns>The new guid.</returns>
    public static Guid NewGuid(DateTimeOffset dateTimeOffset) => Guid.CreateVersion7(dateTimeOffset);
}
