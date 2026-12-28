// <copyright file="UnconfiguredAdminOperationContext.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.Threading;

/// <summary>Default <see cref="IAdminOperationContext"/> when no host context is configured.</summary>
internal sealed class UnconfiguredAdminOperationContext : IAdminOperationContext
{
    /// <inheritdoc />
    public ValueTask<AdminActor> GetActorAsync(CancellationToken cancellationToken)
        => throw new AdminOperationException("This host has no authenticated admin operation context.");
}
