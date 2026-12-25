// <copyright file="GameConfigurationJsonObjectLoader.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.Json;

/// <summary>Loads configurations.</summary>
public class GameConfigurationJsonObjectLoader()
    : JsonObjectLoader(new GameConfigurationJsonQueryBuilder(), new DatabaseJsonDeserializer());
