// <copyright file="BackupContentKind.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

/// <summary>Classifies backup archives for retention decisions.</summary>
public enum BackupContentKind
{
    /// <summary>The stream is not a valid archive or contains no known restorable entries.</summary>
    Empty = 0,

    /// <summary>The archive contains configuration or admin entries only, with no player account entries.</summary>
    ConfigOnly = 1,

    /// <summary>The archive contains player account entries (<c>Account_</c>).</summary>
    PlayerData = 2,
}
