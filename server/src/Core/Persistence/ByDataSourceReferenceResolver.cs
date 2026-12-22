// <copyright file="ByDataSourceReferenceResolver.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

using System.Globalization;
using System.Text.Json.Serialization;
using HNMO.DataModel.Configuration;

/// <summary>Finds the objects of references in the configuration of the game.</summary>
/// <param name="dataSource">The source of the configuration.</param>
/// <remarks>
/// Unconfirmed: what is written. An object of the configuration is written as a reference to it. All others are written whole, with a
/// number, because nobody could find them by a reference later.
/// Every object which isn't in the configuration is an error when it's read (section 3.7), also as a fallback of <see cref="Json.MultipleSourceReferenceResolver"/>.
/// So it can't read an object which has its own identifier, for example an account.
/// </remarks>
public class ByDataSourceReferenceResolver(IDataSource<GameConfiguration> dataSource) : ReferenceResolver
{
    private uint _number;

    /// <inheritdoc />
    /// <remarks>It does nothing, because only the objects of the configuration are known.</remarks>
    public override void AddReference(string referenceId, object value)
    {
    }

    /// <inheritdoc />
    public override string GetReference(object value, out bool alreadyExists)
    {
        var id = value is IIdentifiable identifiable ? identifiable.Id : Guid.Empty;
        alreadyExists = id != Guid.Empty && dataSource.Get(id) is not null;
        return alreadyExists ? id.ToString() : (++this._number).ToString(CultureInfo.InvariantCulture);
    }

    /// <inheritdoc />
    /// <exception cref="KeyNotFoundException">The configuration doesn't have the object.</exception>
    public override object ResolveReference(string referenceId)
        => (Guid.TryParse(referenceId, out var id) && id != Guid.Empty ? dataSource.Get(id) : null)
           ?? throw new KeyNotFoundException($"The configuration has no object '{referenceId}'.");
}
