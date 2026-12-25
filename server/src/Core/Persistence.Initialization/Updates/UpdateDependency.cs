// <copyright file="UpdateDependency.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

/// <summary>An update which has to be there before another one.</summary>
/// <param name="Key">The key of the update.</param>
/// <param name="MinVersion">The lowest version, or nothing if each one is enough.</param>
public readonly record struct UpdateDependency(Guid Key, int? MinVersion = null)
{
    /// <summary>Makes a dependency on any version of an update.</summary>
    /// <param name="key">The key of the update.</param>
    public static implicit operator UpdateDependency(Guid key) => new(key);

    /// <summary>Makes a dependency on an update.</summary>
    /// <param name="value">The key of the update and its lowest version.</param>
    public static implicit operator UpdateDependency((Guid Key, int MinVersion) value) => new(value.Key, value.MinVersion);
}
