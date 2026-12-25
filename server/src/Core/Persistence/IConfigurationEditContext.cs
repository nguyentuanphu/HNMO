// <copyright file="IConfigurationEditContext.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

using System.Threading;

/// <summary>A context which can read and save the configuration in one step, so that nobody else changes it in between.</summary>
public interface IConfigurationEditContext
{
    /// <summary>Begins an edit, before anything is read. The next save ends it. If the context is disposed before, nothing is stored.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    ValueTask BeginConfigurationEditAsync(CancellationToken cancellationToken);
}
