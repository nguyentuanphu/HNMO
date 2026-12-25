// <copyright file="IConfigurationUpdatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;

/// <summary>Changes the data of a database which was made by an older version.</summary>
[Guid("C4DB0C18-84DE-40DE-BD4C-22D884FB3790")]
[PlugInPoint("Updates of the data", "Changes the data of a database which was made by an older version.")]
public interface IConfigurationUpdatePlugIn : IStrategyPlugIn<Guid>
{
    /// <summary>Gets the key of the version of the game whose data is changed.</summary>
    string DataInitializationKey { get; }

    /// <summary>Gets the name.</summary>
    string Name { get; }

    /// <summary>Gets the description.</summary>
    string Description { get; }

    /// <summary>Gets a value indicating whether the server doesn't start without it.</summary>
    bool IsMandatory { get; }

    /// <summary>Gets the time when it was made, in UTC.</summary>
    DateTime CreatedAt { get; }

    /// <summary>Gets the time when it was changed the last time, in UTC. Without dependencies, older ones run first.</summary>
    DateTime UpdatedAt => this.CreatedAt;

    /// <summary>Gets a value indicating whether it also runs on a new database. Otherwise the first data has it already.</summary>
    bool RunsOnNewDatabase => false;

    /// <summary>Gets the version. A database with an older one gets it again.</summary>
    int Version => 1;

    /// <summary>Gets the updates which have to be there before.</summary>
    IEnumerable<UpdateDependency> DependsOn => [];

    /// <summary>Changes the data, and notes that it's installed. It doesn't save.</summary>
    /// <param name="context">The context.</param>
    /// <param name="gameConfiguration">The configuration of the game.</param>
    /// <returns>The task.</returns>
    ValueTask ApplyUpdateAsync(IContext context, GameConfiguration gameConfiguration);
}
