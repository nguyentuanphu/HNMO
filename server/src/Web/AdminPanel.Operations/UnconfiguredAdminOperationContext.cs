// <copyright file="UnconfiguredAdminOperationContext.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.Threading;

/// <summary>Fails closed when a host has not installed its identity adapter.</summary>
internal sealed class UnconfiguredAdminOperationContext : IAdminOperationContext
{
    /// <inheritdoc />
    public ValueTask<AdminActor> GetActorAsync(CancellationToken cancellationToken)
        => throw new AdminOperationException(AdminOperationException.L(
            "This host has no authenticated admin operation context.",
            "Host này chưa có ngữ cảnh thao tác quản trị đã xác thực."));
}
