// <copyright file="PersistentObjectsLookupController.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Services;

using HNMO.Persistence;

/// <summary>Queries an <see cref="IContext"/> for persistent lookup suggestions (§2.1.4).</summary>
public sealed class PersistentObjectsLookupController : ILookupController
{
    /// <inheritdoc />
    public async Task<IEnumerable<T>> GetSuggestionsAsync<T>(string? text, IContext? persistenceContext)
        where T : class
    {
        if (persistenceContext is null)
        {
            return [];
        }

        var items = (await persistenceContext.GetAsync<T>().ConfigureAwait(false)).AsEnumerable();
        if (!string.IsNullOrWhiteSpace(text))
        {
            var term = text.Trim();
            items = items.Where(i => i.GetName().Contains(term, StringComparison.OrdinalIgnoreCase));
        }

        return items.Take(20).ToList();
    }
}
