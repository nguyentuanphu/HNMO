// <copyright file="IConfigurationEdit.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

using System.Threading;

/// <summary>Several saves of a configuration which belong together.</summary>
public interface IConfigurationEdit : IAsyncDisposable
{
    /// <summary>Stores everything which was saved since the begin.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    ValueTask CommitAsync(CancellationToken cancellationToken = default);
}
