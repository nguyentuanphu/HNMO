// <copyright file="AccountJsonObjectLoader.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.Json;

/// <summary>Loads accounts and what belongs to them.</summary>
public class AccountJsonObjectLoader()
    : JsonObjectLoader(new JsonQueryBuilder(), new DatabaseJsonDeserializer());
