// <copyright file="ByDataSourceReferenceHandler.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

using System.Text.Json.Serialization;
using HNMO.DataModel.Configuration;

/// <summary>Finds the objects of references in the configuration of the game.</summary>
/// <param name="dataSource">The source of the configuration.</param>
public class ByDataSourceReferenceHandler(IDataSource<GameConfiguration> dataSource) : ReferenceHandler
{
    /// <inheritdoc />
    public override ReferenceResolver CreateResolver() => new ByDataSourceReferenceResolver(dataSource);
}
