// <copyright file="ArchivedSessionInfo.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network.Analyzer.Archive;

/// <summary>A session in the archive.</summary>
/// <param name="DirectoryPath">The folder.</param>
/// <param name="Metadata">What is known about it.</param>
public record ArchivedSessionInfo(string DirectoryPath, ArchivedSessionMetadata Metadata)
{
    /// <summary>Gets a value indicating whether it hasn't ended.</summary>
    public bool IsRunning => this.Metadata.EndTimestamp is null;
}
