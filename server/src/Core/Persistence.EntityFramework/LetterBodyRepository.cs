// <copyright file="LetterBodyRepository.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System.Threading;
using HNMO.Persistence.EntityFramework.Json;
using HNMO.Persistence.EntityFramework.Model;
using Microsoft.EntityFrameworkCore;

/// <summary>Loads the contents of letters, also by the letter to which they belong.</summary>
/// <param name="provider">The provider of the repositories.</param>
/// <param name="loader">The loader.</param>
public class LetterBodyRepository(NonCachingRepositoryProvider provider, JsonObjectLoader loader) : GenericRepository<LetterBody>(provider, loader)
{
    /// <summary>Gets the content of a letter.</summary>
    /// <param name="headerId">The identifier of the header.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The content, if there is one.</returns>
    public async ValueTask<LetterBody?> GetBodyByHeaderIdAsync(Guid headerId, CancellationToken cancellationToken = default)
    {
        var current = this.CurrentContext;
        await using var own = current is null ? this.Provider.CreateContext() : null;
        var id = await (current?.Context ?? own!).Set<LetterBody>().Where(x => x.HeaderId == headerId).Select(x => (Guid?)x.Id).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        return id is null ? null : await this.GetByIdAsync(id.Value, cancellationToken).ConfigureAwait(false);
    }
}
