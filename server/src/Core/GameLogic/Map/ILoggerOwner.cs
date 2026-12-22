// <copyright file="ILoggerOwner.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using Microsoft.Extensions.Logging;

/// <summary>
/// Something with its own log.
/// </summary>
public interface ILoggerOwner
{
    /// <summary>Gets the log.</summary>
    ILogger Logger { get; }
}
