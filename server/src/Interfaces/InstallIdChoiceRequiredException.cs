// <copyright file="InstallIdChoiceRequiredException.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System;

/// <summary>A backup from another HNMO folder was to be restored without the host's <see cref="InstallIdChoice"/>.</summary>
public sealed class InstallIdChoiceRequiredException : InvalidOperationException
{
    /// <summary>Initializes a new instance of the <see cref="InstallIdChoiceRequiredException"/> class.</summary>
    public InstallIdChoiceRequiredException()
        : base("This backup comes from another HNMO folder: choose whether this folder takes the backup's install id or keeps its own.")
    {
    }
}
