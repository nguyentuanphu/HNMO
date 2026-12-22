// <copyright file="ObjectJsonExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Json;

using System.IO;
using System.Text.Json.Serialization;
using System.Threading;

/// <summary>Short forms to write and read a single object.</summary>
/// <remarks>Unconfirmed: the parameters. The spec has only the names of the methods.</remarks>
public static class ObjectJsonExtensions
{
    /// <summary>Writes an object to a stream, with all properties of its own type.</summary>
    /// <param name="value">The object.</param>
    /// <param name="stream">The stream which gets the JSON as UTF-8.</param>
    /// <param name="referenceHandler">The handler which knows the objects which were written before.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    public static Task ToJsonAsync(this object value, Stream stream, ReferenceHandler? referenceHandler = null, CancellationToken cancellationToken = default)
        => new JsonObjectSerializer().SerializeAsync(value, stream, referenceHandler ?? new IdReferenceHandler(), cancellationToken);

    /// <summary>Reads an object from a stream.</summary>
    /// <typeparam name="T">The type of the object.</typeparam>
    /// <param name="stream">The stream with the JSON as UTF-8.</param>
    /// <param name="referenceHandler">The handler which knows the objects which were read before.</param>
    /// <returns>The object.</returns>
    public static T? FromJson<T>(this Stream stream, ReferenceHandler? referenceHandler = null)
        => new JsonObjectDeserializer().Deserialize<T>(stream, referenceHandler ?? new IdReferenceHandler());
}
