// <copyright file="IConfigurationEditContext.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

using System.Threading;

/// <summary>A context which can save the configuration in several steps, of which all or none are stored.</summary>
/// <remarks>Unconfirmed: the parameter and the result. The spec has only the names.</remarks>
public interface IConfigurationEditContext
{
    /// <summary>Begins an edit. The later saves are only stored when it's committed.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The edit. If it's disposed before the commit, nothing of it is stored, and the context shouldn't be used anymore.</returns>
    ValueTask<IConfigurationEdit> BeginConfigurationEditAsync(CancellationToken cancellationToken = default);
}
