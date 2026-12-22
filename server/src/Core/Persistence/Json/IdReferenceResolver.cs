// <copyright file="IdReferenceResolver.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Json;

using System.Globalization;
using System.Text.Json.Serialization;

/// <summary>Knows stored objects by their identifier and other objects by a number.</summary>
/// <remarks>
/// Unconfirmed: if an identifier is added twice, the last object counts. And stored objects with the empty identifier are never known,
/// so that each of them is written whole. A second object with the identifier of another one is written as a reference to it, even if it
/// has another type or other values. Its own values are lost then.
/// </remarks>
public class IdReferenceResolver : ReferenceResolver
{
    private readonly Dictionary<string, object> _objects = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<object, string> _numbers = new(ReferenceEqualityComparer.Instance);

    /// <inheritdoc />
    public override void AddReference(string referenceId, object value)
    {
        if (!Guid.TryParse(referenceId, out var id) || id != Guid.Empty)
        {
            this._objects[referenceId] = value;
        }
    }

    /// <inheritdoc />
    public override string GetReference(object value, out bool alreadyExists)
    {
        if (value is IIdentifiable identifiable)
        {
            var id = identifiable.Id.ToString();
            alreadyExists = this._objects.ContainsKey(id);
            if (!alreadyExists)
            {
                this.AddReference(id, value);
            }

            return id;
        }

        alreadyExists = this._numbers.TryGetValue(value, out var number);
        if (number is null)
        {
            number = ((uint)this._numbers.Count + 1).ToString(CultureInfo.InvariantCulture);
            this._numbers.Add(value, number);
            this.AddReference(number, value);
        }

        return number;
    }

    /// <inheritdoc />
    /// <returns>The object, or <c>null</c> if it isn't known.</returns>
    public override object ResolveReference(string referenceId) => this._objects.GetValueOrDefault(referenceId)!;
}
