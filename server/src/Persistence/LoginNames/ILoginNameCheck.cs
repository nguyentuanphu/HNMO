// <copyright file="ILoginNameCheck.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.LoginNames;

using System.Threading;
using HNMO.Interfaces;

/// <summary>Tells whether an account can get another login name.</summary>
public interface ILoginNameCheck
{
    /// <summary>
    /// Looks into the databases and files of all seasons. Coins or items which are on their way are left out: they are
    /// done until the change is carried out, and it's checked again then.
    /// </summary>
    /// <param name="oldName">The present login name.</param>
    /// <param name="newName">The new login name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>One of <see cref="LoginRenameReason"/> with a technical detail, or <c>null</c>, if it can be changed.</returns>
    Task<(string Reason, string? Detail)?> CheckAsync(string oldName, string newName, CancellationToken cancellationToken);
}
