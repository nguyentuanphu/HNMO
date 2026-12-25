// <copyright file="TestEnvironment.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.Tests;

using HNMO.Interfaces;

/// <summary>Sets environment variables until it's disposed. The other ones for the database are empty meanwhile.</summary>
internal sealed class TestEnvironment : IDisposable
{
    private static readonly string[] Names = ["DB_HOST", "DB_ADMIN_USER", "DB_ADMIN_PW", "HNMO_DB_MAX_CONNECTIONS", "HNMO_DB_PROGRAM_COUNT", "HNMO_DB_LOCK_TIMEOUT_MS"];

    private readonly List<(string Name, string? Value)> _previous = [.. Names.Select(x => (x, Environment.GetEnvironmentVariable(x)))];
    private readonly int? _detected = DatabaseConnectionLimits.DetectedServerConnections;

    /// <summary>Initializes a new instance of the <see cref="TestEnvironment"/> class.</summary>
    /// <param name="variables">The variables.</param>
    public TestEnvironment(params (string Name, string? Value)[] variables)
    {
        Array.ForEach(Names, x => Environment.SetEnvironmentVariable(x, null));
        Array.ForEach(variables, x => Environment.SetEnvironmentVariable(x.Name, x.Value));
        DatabaseConnectionLimits.DetectedServerConnections = null;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        this._previous.ForEach(x => Environment.SetEnvironmentVariable(x.Name, x.Value));
        DatabaseConnectionLimits.DetectedServerConnections = this._detected;
    }
}
