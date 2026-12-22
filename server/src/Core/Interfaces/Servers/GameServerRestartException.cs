// <copyright file="GameServerRestartException.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>Game servers didn't start again.</summary>
/// <param name="failedServerIds">The identifiers of these servers.</param>
/// <param name="rolledBack">If set to <c>true</c>, the servers which had started were stopped again.</param>
public class GameServerRestartException(IReadOnlyList<byte> failedServerIds, bool rolledBack)
    : InvalidOperationException($"These game servers didn't start again: {string.Join(", ", failedServerIds)}.")
{
    /// <summary>Gets the identifiers of the servers which didn't start.</summary>
    public IReadOnlyList<byte> FailedServerIds { get; } = failedServerIds;

    /// <summary>Gets a value indicating whether the servers which had started were stopped again.</summary>
    public bool RolledBack { get; } = rolledBack;
}
