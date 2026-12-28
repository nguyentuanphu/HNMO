// <copyright file="IAdminOperationContext.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.Threading;

/// <summary>Resolves the current <see cref="AdminActor"/> for an operation.</summary>
public interface IAdminOperationContext
{
    /// <summary>Gets the current actor.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The actor.</returns>
    ValueTask<AdminActor> GetActorAsync(CancellationToken cancellationToken);
}
