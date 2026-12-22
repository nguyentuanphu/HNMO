// <copyright file="DataInitializationState.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

/// <summary>Says whether the first data is in the database.</summary>
/// <remarks>Unconfirmed: the order of the values.</remarks>
public enum DataInitializationState
{
    /// <summary>The database didn't answer.</summary>
    Unknown,

    /// <summary>There is no data yet.</summary>
    NotInitialized,

    /// <summary>The data is there.</summary>
    Initialized,
}
