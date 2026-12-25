// <copyright file="StoredReferenceHandler.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization;

using System.Globalization;
using System.Text.Json.Serialization;

/// <summary>Writes settings of plug-ins whose objects belong to a configuration which isn't saved yet. It writes only their identifiers.</summary>
/// <remarks>It writes the same as <see cref="ByDataSourceReferenceHandler"/>, which needs a saved configuration, and can't read.</remarks>
internal sealed class StoredReferenceHandler : ReferenceHandler
{
    /// <inheritdoc />
    public override ReferenceResolver CreateResolver() => new Resolver();

    private sealed class Resolver : ReferenceResolver
    {
        private uint _number;

        /// <inheritdoc />
        public override void AddReference(string referenceId, object value) => throw new NotSupportedException();

        /// <inheritdoc />
        public override string GetReference(object value, out bool alreadyExists)
        {
            var id = value is IIdentifiable identifiable ? identifiable.Id : Guid.Empty;
            alreadyExists = id != Guid.Empty;
            return alreadyExists ? id.ToString() : (++this._number).ToString(CultureInfo.InvariantCulture);
        }

        /// <inheritdoc />
        public override object ResolveReference(string referenceId) => throw new NotSupportedException();
    }
}
