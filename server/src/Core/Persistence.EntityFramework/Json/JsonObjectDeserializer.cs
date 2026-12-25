// <copyright file="JsonObjectDeserializer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.Json;

using System.Text.Json;

/// <summary>Reads objects from the JSON which the database makes.</summary>
public class JsonObjectDeserializer : HNMO.Persistence.Json.JsonObjectDeserializer
{
    /// <inheritdoc />
    protected override void Configure(JsonSerializerOptions options)
    {
        options.Converters.Add(new BinaryAsHexJsonConverter());
        options.Converters.Add(new IntervalAsTimeSpanJsonConverter());
        options.Converters.Add(new UtcDateTimeJsonConverter());
    }
}
