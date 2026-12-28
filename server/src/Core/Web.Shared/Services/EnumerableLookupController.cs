// <copyright file="EnumerableLookupController.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Services;

using System.Collections;
using HNMO.Persistence;

/// <summary>Filters an in-memory sequence for lookup suggestions (§2.1.4).</summary>
public sealed class EnumerableLookupController(IEnumerable source) : ILookupController
{
    /// <inheritdoc />
    public Task<IEnumerable<T>> GetSuggestionsAsync<T>(string? text, IContext? persistenceContext)
        where T : class
    {
        var items = source.OfType<T>();
        if (!string.IsNullOrWhiteSpace(text))
        {
            var term = text.Trim();
            items = items.Where(i => i.GetName().Contains(term, StringComparison.OrdinalIgnoreCase));
        }

        return Task.FromResult<IEnumerable<T>>(items.Take(20).ToList());
    }
}
