// <copyright file="PersistenceJsonSerializerContext.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Json;

using System.Text.Json.Serialization;
using HNMO.AttributeSystem;

/// <summary>Describes the types inside of stored classes which aren't stored classes themselves.</summary>
[JsonSerializable(typeof(SimpleElement))]
internal partial class PersistenceJsonSerializerContext : JsonSerializerContext;
