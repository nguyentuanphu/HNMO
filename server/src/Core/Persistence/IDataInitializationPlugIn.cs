// <copyright file="IDataInitializationPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;

/// <summary>Writes the first data of one version of the game into an empty database. The key is the name of the version.</summary>
/// <remarks>Unconfirmed: the name and the description of the plug-in point.</remarks>
[Guid("A8124680-8562-456C-9952-567E5A40F6D0")]
[PlugInPoint("Data initialization", "Writes the first data into an empty database.")]
public interface IDataInitializationPlugIn : IStrategyPlugIn<string>
{
    /// <summary>Gets the name of the version for the host.</summary>
    string Caption { get; }

    /// <summary>Writes the data.</summary>
    /// <param name="numberOfGameServers">The number of game servers.</param>
    /// <param name="createTestAccounts">If set to <c>true</c>, accounts for tests are created, too.</param>
    /// <returns>The task.</returns>
    Task CreateInitialDataAsync(byte numberOfGameServers, bool createTestAccounts);
}
