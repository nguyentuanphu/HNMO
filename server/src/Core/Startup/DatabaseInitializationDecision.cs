// <copyright file="DatabaseInitializationDecision.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup;

/// <summary>What has to be done with the database before the servers can start.</summary>
/// <param name="RecreateSchema">Whether the database is made anew. If there is one, it's deleted.</param>
/// <param name="ShouldInitializeData">Whether the first data is written.</param>
public readonly record struct DatabaseInitializationDecision(bool RecreateSchema, bool ShouldInitializeData)
{
    /// <summary>Decides what has to be done.</summary>
    /// <param name="databaseExists">Whether there is a database.</param>
    /// <param name="reinitRequested">Whether the host wants a new one.</param>
    /// <param name="isInstalled">Whether the first data is there.</param>
    /// <returns>The decision.</returns>
    public static DatabaseInitializationDecision Decide(bool databaseExists, bool reinitRequested, bool isInstalled)
        => !databaseExists || reinitRequested ? new(true, true) : new(false, !isInstalled);
}
